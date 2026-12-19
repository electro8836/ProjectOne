using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.RuneBooks;
using ProjectOne.Shared;
using ProjectOne.Skill;

namespace ProjectOne.Unit
{
	// 룬 효과 중 테이블 스킬로 만들 수 없는 것 (빌드 지침 7.2). Hero 가 하나를 가지고 매 틱 돌린다.
	//
	//   흡혈 송곳니   적중 시 준 피해의 일부만큼 회복 — 1초마다 최대 체력의 FangCapPerSecond 까지
	//   거울 파편     반응 · 주기 룬이 발동하면 확률로 한 번 더 — SkillContainer 가 MirrorChance 를 본다
	//   보호막        수호 결계석의 Shield 효과 — 받는 피해를 체력보다 먼저 막는다
	//
	// 값은 모디파이어가 없는 강화도 행(RuneCatalog.GetHookValue)이고, 공명의 성배 계열 배율을 함께 받는다.
	//
	// 10성 각성 중 코드로 처리하는 것 (RuneCatalog.GetAwakenValue)
	//   흡혈 송곳니   체력이 가득이면 넘친 회복량만큼 보호막
	//   수호 결계석   보호막이 깨질 때 주변 충격
	//   끓는 심장     강화가 끝날 때 주변 대폭발
	//   피의 송곳     출혈이 최대 중첩이면 출혈 폭발
	//   피의 서약     깎은 체력 × 각성 값만큼 주변 피해
	//   거울 파편     확률에 각성 값을 더한다
	public sealed class HeroRunes
	{
		// 흡혈 송곳니 — 1초 동안 회복할 수 있는 최대 체력 비율 (가안)
		private const float FangCapPerSecond = 0.03f;
		// 흡혈 송곳니 각성 — 넘친 회복이 쌓을 수 있는 보호막 상한(최대 체력 비율)과 유지 시간 (가안)
		private const float FangShieldCap = 0.1f;
		private const float FangShieldDuration = 5f;

		private const EDT.Skill FangSkill = EDT.Skill.Skill_Rune_Fang;
		private const EDT.Skill MirrorSkill = EDT.Skill.Skill_Rune_Mirror;
		private const EDT.Skill BarrierSkill = EDT.Skill.Skill_Rune_Barrier;
		private const EDT.Skill HeartSkill = EDT.Skill.Skill_Rune_Heart;
		private const EDT.Skill BleedSkill = EDT.Skill.Skill_Rune_Bleed;
		private const EDT.Skill OathSkill = EDT.Skill.Skill_Rune_Oath;

		private const EDT.Skill BarrierBurst = EDT.Skill.Skill_Rune_Barrier_Burst;
		private const EDT.Skill HeartBurst = EDT.Skill.Skill_Rune_Heart_Burst;
		private const EDT.Skill BleedBurst = EDT.Skill.Skill_Rune_Bleed_Burst;
		private const EDT.Skill OathBurst = EDT.Skill.Skill_Rune_Oath_Burst;
		private const SkillEffect OathBurstEffect = SkillEffect.SE_Rune_Oath_Burst_Damage;

		// 비술 유물 — 다음 룬 발동 한 번의 피해 2배 (빌드 지침 8.5). 배율은 SkillContainer 가 그 발동의 예약 효과에 싣는다.
		private const EDT.Buff DoubleNextRuneBuff = EDT.Buff.BUFF_Eq_DiceRune;

		private readonly Hero _hero;

		private float _fangRate;
		private float _fangHealed;
		private float _fangWindow;
		private float _mirrorChance;

		// 각성
		private bool _fangOverflow;
		private bool _barrierBurst;
		private bool _heartBurst;
		private bool _bleedBurst;
		private float _oathScale;

		private float _shield;
		private bool _barrierShield;	// 지금 보호막이 수호 결계석이 두른 것인가 — 깨질 때 충격
		private float _shieldRemaining;
		private EDT.Buff _shieldBuff;

		// 반응 · 주기 룬이 한 번 더 발동할 확률 (거울 파편)
		public float MirrorChance
		{
			get { return _mirrorChance; }
		}

		public HeroRunes(Hero hero)
		{
			_hero = hero;
		}

		// 슬롯이 바뀔 때마다 SkillAspect 가 부른다.
		public void Set(RuneBook book)
		{
			_fangRate = 0f;
			_mirrorChance = 0f;
			_fangOverflow = false;
			_barrierBurst = false;
			_heartBurst = false;
			_bleedBurst = false;
			_oathScale = 0f;
			for (int slot = 0; slot < RuneRules.SlotCount; slot++)
			{
				OwnedRuneDto owned = book.Find(book.GetSlot(slot));
				Table_Rune.Row row = (owned != null) ? RuneCatalog.Get(owned.runeId) : null;
				if (row == null)
				{
					continue;
				}

				float awaken = RuneCatalog.GetAwakenValue(owned.runeId, owned.star);
				if (row.SkillID == FangSkill)
				{
					_fangRate = RuneCatalog.GetHookValue(owned.runeId, owned.level, owned.star, RuneCatalog.GetCategoryScale(book, row.Category));
					_fangOverflow = awaken > 0f;
				}
				else if (row.SkillID == MirrorSkill)
				{
					_mirrorChance = RuneCatalog.GetHookValue(owned.runeId, owned.level, owned.star) + awaken;
				}
				else if (row.SkillID == BarrierSkill)
				{
					_barrierBurst = awaken > 0f;
				}
				else if (row.SkillID == HeartSkill)
				{
					_heartBurst = awaken > 0f;
				}
				else if (row.SkillID == BleedSkill)
				{
					_bleedBurst = awaken > 0f;
				}
				else if (row.SkillID == OathSkill)
				{
					_oathScale = awaken;
				}
			}
		}

		public void Tick(float dt)
		{
			if (_fangRate > 0f)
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
		}

		// 흡혈 송곳니 — 히어로가 적에게 피해를 줄 때마다 SkillEffectApplier 가 부른다.
		public void OnDamageDealt(int damage)
		{
			if (_fangRate <= 0f || damage <= 0 || _hero.Vitals == null || _hero.Stats == null)
			{
				return;
			}

			float maxHp = _hero.Stats.GetStat(Stat.Stat_MaxHp);
			float room = maxHp * FangCapPerSecond - _fangHealed;
			float heal = Mathf.Min(damage * _fangRate, room);
			if (heal <= 0f)
			{
				return;
			}

			_fangHealed += heal;
			float overflow = heal - (maxHp - _hero.Vitals.Hp);
			_hero.Vitals.ModifyHp(heal);

			// 각성 — 넘친 회복은 보호막으로 (상한까지). 결계석 보호막이 있으면 그 남은 시간(표시 버프와 같은)을 그대로 둔다.
			if (_fangOverflow == true && overflow > 0f)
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

		// 룬 공격 피해 배율 — 룬 피해량 스탯 (비술 장비, 빌드 지침 8.4)
		public float RuneDamageScale
		{
			get { return 1f + ((_hero.Stats != null) ? _hero.Stats.GetStat(Stat.Stat_RuneDamageBonus) : 0f); }
		}

		// 룬이 발동하기 직전 SkillContainer 가 부른다 — 다음 룬 2배를 이 발동에 쓴다. 썼으면 true.
		public bool OnRuneCast()
		{
			if (_hero.BuffContainer == null || _hero.BuffContainer.Has(DoubleNextRuneBuff) == false)
			{
				return false;
			}

			_hero.BuffContainer.Remove(DoubleNextRuneBuff);
			return true;
		}

		// 룬 공격이 적에게 피해를 준 뒤 SkillEffectApplier 가 부른다 — 장비 효과의 룬 적중 발동.
		public void OnRuneHit(UnitBase target, int damage)
		{
			if (_hero.SkillContainer != null)
			{
				_hero.SkillContainer.TriggerOnRuneHit(target, damage);
			}
		}

		// 끓는 심장 각성 — 강화형 특수기의 강화가 끝날 때 HeroStamina 가 부른다.
		public void OnEmpowerEnd()
		{
			if (_heartBurst == true && _hero.IsDead == false)
			{
				SkillExecutor.Execute(HeartBurst, _hero, 1f);
			}
		}

		// 피의 송곳 각성 — 히어로가 버프를 건 직후 SkillEffectApplier 가 부른다. 최대 중첩이면 출혈을 거두고 그 자리에서 터진다.
		public void OnBuffApplied(UnitBase target, EDT.Buff buff, int stackMax, EDT.Skill skillId)
		{
			if (_bleedBurst == false || skillId != BleedSkill || stackMax <= 1 || target == null || target.BuffContainer == null)
			{
				return;
			}

			if (target.BuffContainer.GetStack(buff) < stackMax)
			{
				return;
			}

			Vector2 origin = target.HitCenter;
			target.BuffContainer.Remove(buff);
			SkillExecutor.Execute(BleedBurst, _hero, 1f, true, origin);
		}

		// 피의 서약 각성 — 자해한 체력 × 각성 값만큼 주변 적에게 피해. damageScale 은 그 발동의 피해 배율(다음 룬 2배).
		public void OnSelfHurt(int amount, float damageScale)
		{
			if (_oathScale <= 0f || amount <= 0)
			{
				return;
			}

			Table_Skill.Row row = Table_Skill.Get(OathBurst);
			if (row == null)
			{
				return;
			}

			List<UnitBase> targets = TargetResolver.ScanByType(row.ScanType, row.ApplyTarget, row.ScanRange, row.ScanParam, _hero);
			if (targets.Count == 0)
			{
				return;
			}

			SkillExecutor.RunEffect(OathBurst, OathBurstEffect, _hero, targets, amount * _oathScale * damageScale);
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
				bool burst = _barrierShield == true && _barrierBurst == true;
				clearShield();

				// 수호 결계석 각성 — 깨질 때 주변 충격
				if (burst == true && _hero.IsDead == false)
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
