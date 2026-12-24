using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.Map;
using ProjectOne.RuneBooks;
using ProjectOne.Shared;
using ProjectOne.Skill;

namespace ProjectOne.Unit
{
	// 장착 룬의 효과 합과 상태 (빌드 지침 7.2). Hero 가 하나를 가지고 매 틱 돌린다.
	//
	// 스탯 행은 스탯 모디파이어로 걸고(장비와 같은 자리에 더해진다), 나머지는 효과 종류별 합으로 들고 있는다.
	//   평타 모양 · 룬 스킬 수치   SkillResolver 가 직접 읽는다
	//   치명 묶음 · 피의 대가      DamageCalculator 가 읽는다
	//   특수공격 묶음 · 넘쳐흐름   HeroMana 가 읽는다 (최대 마나 · 마나 재생 · 적중 시 마나는 스탯 모디파이어다)
	//   생존 묶음                  여기서 처리한다 — 흡혈, 보호막, 결계석이 깨질 때 밀어냄
	public sealed class HeroRunes
	{
		// 흡혈 송곳니 — 1초 동안 회복할 수 있는 최대 체력 비율 (가안)
		private const float FangCapPerSecond = 0.03f;
		// 흡혈 송곳니 각성 — 넘친 회복이 쌓을 수 있는 보호막 상한(최대 체력 비율)과 유지 시간 (가안)
		private const float FangShieldCap = 0.1f;
		private const float FangShieldDuration = 5f;

		// 질주 — 돌진에 걸리는 시간(초)
		private const float RushDuration = 0.12f;
		// 점멸 — 대상까지 길이 막혔는지 살피는 간격
		private const float BlinkPathStep = 0.25f;

		private const EDT.Skill BarrierBurst = EDT.Skill.Skill_Rune_Barrier_Burst;

		private const int EffectCount = (int)RuneEffectType.Chalice + 1;

		private readonly Hero _hero;
		private readonly float[] _sums = new float[EffectCount];

		private float _fangHealed;
		private float _fangWindow;

		// 급소 사냥꾼 — 쌓인 치명 확률. 한 프레임의 적중이 모두 같은 값을 쓰도록 변화는 Tick 에서 반영한다
		private float _critStack;
		private bool _critGained;
		private bool _critLanded;

		private float _shield;
		private bool _barrierShield;	// 지금 보호막이 수호 결계석이 두른 것인가 — 깨질 때 밀어냄
		private float _shieldRemaining;
		private EDT.Buff _shieldBuff;

		public HeroRunes(Hero hero)
		{
			_hero = hero;
		}

		// 효과 종류별 합 — 장착한 룬이 없으면 0
		public float Get(RuneEffectType type)
		{
			return _sums[(int)type];
		}

		public float CritStack
		{
			get { return _critStack; }
		}

		public float CritRateScale
		{
			get { return Mathf.Max(0f, 1f + Get(RuneEffectType.CritRateScale)); }
		}

		public float CritDamageScale
		{
			get { return 1f + Get(RuneEffectType.CritDamageScale); }
		}

		public float LowHpGuard
		{
			get { return Get(RuneEffectType.LowHpGuard); }
		}

		// 슬롯이 바뀔 때마다 SkillAspect 가 부른다. 이전 스탯 모디파이어는 SkillAspect.RemoveFrom 이 이미 거뒀다.
		public void Set(RuneBook book)
		{
			System.Array.Clear(_sums, 0, EffectCount);
			for (int slot = 0; slot < RuneRules.SlotCount; slot++)
			{
				OwnedRuneDto owned = book.Find(book.GetSlot(slot));
				Table_Rune.Row row = (owned != null) ? RuneCatalog.Get(owned.runeId) : null;
				if (row == null)
				{
					continue;
				}

				float categoryScale = RuneCatalog.GetCategoryScale(book, row.Category);
				IReadOnlyList<Table_RuneEffect.Row> effects = RuneCatalog.GetEffects(owned.runeId);
				for (int i = 0; i < effects.Count; i++)
				{
					float value = RuneCatalog.GetValue(effects[i], owned.level, owned.star, categoryScale);
					if (value == 0f)
					{
						continue;
					}

					if (effects[i].EffectType == RuneEffectType.Stat)
					{
						_hero.Stats.AddModifier(effects[i].StatID, value, SkillAspect.Source);
						continue;
					}

					_sums[(int)effects[i].EffectType] += value;
				}
			}

			if (Get(RuneEffectType.CritStack) <= 0f)
			{
				_critStack = 0f;
			}
		}

		public void Tick(float dt)
		{
			tickCritStack();

			if (Get(RuneEffectType.LifeSteal) > 0f)
			{
				_fangWindow += dt;
				if (_fangWindow >= 1f)
				{
					_fangWindow = 0f;
					_fangHealed = 0f;
				}
			}

			if (_shieldRemaining > 0f)
			{
				_shieldRemaining -= dt;
				if (_shieldRemaining <= 0f)
				{
					clearShield();
				}
			}
		}

		public void OnDied()
		{
			clearShield();
			_fangHealed = 0f;
			_fangWindow = 0f;
			_critStack = 0f;
			_critGained = false;
			_critLanded = false;
		}

		// ── 치명 묶음 ─────────────────────────────────────────────────

		// 평타가 적중했다 — 휘두르기 1번당 한 번 (SkillContainer.NotifyNormalAttackHit). 대체평타 공격은 특수공격이라 세지 않는다.
		public void OnSwingHit(EDT.Skill id)
		{
			if (_hero.Mana.IsSpecialSkill(id) == false)
			{
				_critGained = true;
			}
		}

		// 평타나 특수공격이 치명으로 맞았다 (SkillEffectApplier)
		public void OnWeaponCrit()
		{
			_critLanded = true;
		}

		private void tickCritStack()
		{
			if (_critLanded == true)
			{
				_critStack *= Mathf.Clamp01(Get(RuneEffectType.CritStackKeep));
			}
			else if (_critGained == true)
			{
				_critStack += Get(RuneEffectType.CritStack);
			}

			_critLanded = false;
			_critGained = false;
		}

		// ── 특수공격 묶음 ─────────────────────────────────────────────

		// 특수공격이 나가기 직전에 대상 쪽으로 움직인다 (HeroMana). 순간이동했으면 true.
		// 유저가 직접 움직이는 동안은 제자리에서 나간다. 둘 다 끼면 순간이동이 먼저고, 순간이동하지 못했을 때만 돌진한다.
		public bool MoveForSpecial(List<UnitBase> victims)
		{
			float blink = Get(RuneEffectType.Blink);
			float rush = Get(RuneEffectType.Rush);
			if ((blink <= 0f && rush <= 0f) || _hero.IsManualMoving == true || _hero.Mover == null)
			{
				return false;
			}

			UnitBase target = pickTarget(victims, Mathf.Max(blink, rush));
			if (target == null)
			{
				return false;
			}

			if (blink > 0f && tryBlink(target, blink) == true)
			{
				return true;
			}

			Vector2 toTarget = target.HitCenter - _hero.HitCenter;
			float room = toTarget.magnitude - target.Radius - _hero.Radius;
			if (rush > 0f && room > 0f)
			{
				_hero.Mover.Knockback(toTarget, Mathf.Min(rush, room), RushDuration);
			}

			return false;
		}

		// 특수공격을 일으킨 적. 이미 죽었으면 가까운 다른 적.
		private UnitBase pickTarget(List<UnitBase> victims, float range)
		{
			if (victims != null)
			{
				for (int i = 0; i < victims.Count; i++)
				{
					if (victims[i] != null && victims[i].IsDead == false)
					{
						return victims[i];
					}
				}
			}

			return TargetResolver.FindNearestEnemy(_hero, _hero.HitCenter, range, null);
		}

		// 대상 바로 뒤로 옮긴다. 너무 멀거나 벽 · 문에 막힌 자리면 옮기지 않는다.
		private bool tryBlink(UnitBase target, float range)
		{
			Vector2 from = _hero.HitCenter;
			Vector2 toTarget = target.HitCenter - from;
			float dist = toTarget.magnitude;
			if (dist - target.Radius > range)
			{
				return false;
			}

			Vector2 dir = (dist > 1e-3f) ? toTarget / dist : _hero.Mover.Facing;
			Vector2 dest = target.HitCenter + dir * (target.Radius + _hero.Radius);
			if (isPathClear(from, dest) == false)
			{
				return false;
			}

			Vector2 move = dest - from;
			_hero.transform.position += new Vector3(move.x, move.y, 0f);

			// 평타 동작 중에는 시선이 잠겨 있다 — 뒤로 넘어갔으므로 대상 쪽으로 다시 돌린다
			bool locked = _hero.Mover.IsFacingLocked;
			_hero.Mover.SetFacingLocked(false);
			_hero.Mover.SetFacing(-dir);
			_hero.Mover.SetFacingLocked(locked);
			return true;
		}

		private bool isPathClear(Vector2 from, Vector2 to)
		{
			if (MapManager.HasInstance == false)
			{
				return true;
			}

			int steps = Mathf.Max(1, Mathf.CeilToInt((to - from).magnitude / BlinkPathStep));
			for (int i = 1; i <= steps; i++)
			{
				Vector2 pos = Vector2.Lerp(from, to, (float)i / steps);
				if ((MapManager.Instance.ResolveWallCollision(pos, _hero.Radius) - pos).sqrMagnitude > 1e-6f)
				{
					return false;
				}
			}

			return true;
		}

		// ── 생존 묶음 ─────────────────────────────────────────────────

		// 흡혈 송곳니 — 히어로가 적에게 피해를 줄 때마다 SkillEffectApplier 가 부른다.
		public void OnDamageDealt(int damage)
		{
			float rate = Get(RuneEffectType.LifeSteal);
			if (rate <= 0f || damage <= 0 || _hero.Vitals == null || _hero.Stats == null)
			{
				return;
			}

			float maxHp = _hero.Stats.GetStat(Stat.Stat_MaxHp);
			float room = maxHp * FangCapPerSecond - _fangHealed;
			float heal = Mathf.Min(damage * rate, room);
			if (heal <= 0f)
			{
				return;
			}

			_fangHealed += heal;
			float overflow = heal - (maxHp - _hero.Vitals.Hp);
			_hero.Vitals.ModifyHp(heal);

			// 각성 — 넘친 회복은 보호막으로 (상한까지). 결계석 보호막이 있으면 그 남은 시간(표시 버프와 같은)을 그대로 둔다.
			if (Get(RuneEffectType.LifeStealShield) > 0f && overflow > 0f)
			{
				float cap = maxHp * FangShieldCap;
				if (_shield < cap)
				{
					_shield = Mathf.Min(_shield + overflow, cap);
					if (_shieldRemaining <= 0f)
					{
						_shieldRemaining = FangShieldDuration;
					}
				}
			}
		}

		// 보호막을 새로 두른다 — 남은 보호막은 버리고 새 값으로 바꾼다. 버프는 막는 동안 보이는 표시다.
		public void SetShield(float amount, float duration, EDT.Buff buff)
		{
			if (amount <= 0f || duration <= 0f)
			{
				return;
			}

			_shield = amount;
			_shieldRemaining = duration;
			_shieldBuff = buff;
			_barrierShield = true;
			if (buff != EDT.Buff.None && _hero.BuffContainer != null)
			{
				_hero.BuffContainer.Apply(buff, duration, 1, _hero, EDT.Skill.None);
			}
		}

		// 받는 피해를 보호막이 먼저 막는다 — 남은 피해를 돌려준다.
		public float AbsorbShield(float damage)
		{
			if (_shield <= 0f || damage <= 0f)
			{
				return damage;
			}

			float absorbed = Mathf.Min(_shield, damage);
			_shield -= absorbed;
			if (_shield <= 0f)
			{
				bool push = _barrierShield == true && Get(RuneEffectType.BarrierPush) > 0f;
				clearShield();

				// 수호 결계석 각성 — 깨질 때 주변 적을 밀어낸다
				if (push == true && _hero.IsDead == false)
				{
					SkillExecutor.Execute(BarrierBurst, _hero, 1f);
				}
			}

			return damage - absorbed;
		}

		private void clearShield()
		{
			_shield = 0f;
			_shieldRemaining = 0f;
			_barrierShield = false;
			if (_shieldBuff != EDT.Buff.None && _hero.BuffContainer != null)
			{
				_hero.BuffContainer.Remove(_shieldBuff);
			}

			_shieldBuff = EDT.Buff.None;
		}
	}
}
