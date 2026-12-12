using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.Combat;
using ProjectOne.Event;
using ProjectOne.Items;
using ProjectOne.Shared;
using ProjectOne.Skill;
using ProjectOne.Unit.Stats;
using ProjectOne.UserData;
using ProjectOne.Utils;

namespace ProjectOne.Unit
{
	// 각인 액티브가 켜져 있는 동안의 규칙과 1단 · 2단 노드 (재능 설계 5.3 · 5.4). Hero 가 하나를 가지고 매 틱 돌린다.
	//
	//   투신(Champion)   평타 타수마다 맞은 적 주변에 충격
	//   현자(Sage)       강화 중 장비 스킬 쿨타임이 2배 빨리 준다
	//   그림자(Shadow)   평타 타수마다 맞은 적 쪽으로 대시
	//   패왕(Overlord)   모으기 · 내려치기는 EngraveSmash 가 하고, 노드가 바꾸는 부분만 여기서 맡는다
	//
	// 액티브 자체(버프 · 폭발 · 쿨타임)는 스킬 테이블에 있다. 폭발 배율 · 강화 시간 · 쿨타임을 바꾸는 노드는 SkillResolver 가 반영한다.
	// 여기서 내는 공격은 발동 경로가 연쇄라 온히트 · 콤보 · 공용 스킬 모듈이 붙지 않는다.
	public sealed class HeroEngrave
	{
		private const string ConditionSource = "EngraveCondition";
		private const string VeilSource = "EngraveVeil";

		// 투신 — 충격 (가안)
		private const int FlurryPeriod = 3;
		private const float FlurryRadius = 2f;
		private const float FlurryRatio = 1.5f;

		// 그림자 — 대시 (가안)
		private const int DashPeriod = 3;
		private const float DashRatio = 2.5f;
		private const float DashLength = 3.5f;
		private const float DashWidth = 1.6f;
		private const string DashVfx = "PixelFx_eg-dash";

		// 현자 — 강화 중 장비 스킬 쿨타임이 더 흐르는 속도 (원래 속도에 더한다)
		private const float WeaponCooldownBonus = 1f;

		// 패왕 — 모으는 동안 적을 끌어오는 시간
		private const float PullDuration = 0.5f;

		// 시간차 공격 1건 — 잔류 마력 · 그림자 잔영 · 여진. length 가 0 이면 원형, 아니면 직선이다.
		private struct Pulse
		{
			public SkillEffect effect;
			public Vector2 center;
			public Vector2 dir;
			public float length;
			public float size;			// 원형 = 반경, 직선 = 폭
			public float scale;
			public float remaining;
			public float interval;
			public int count;
		}

		private static readonly EDT.Skill[] _allSkills =
		{
			EDT.Skill.Skill_Engrave_Champion,
			EDT.Skill.Skill_Engrave_Sage,
			EDT.Skill.Skill_Engrave_Shadow,
			EDT.Skill.Skill_Engrave_Overlord,
		};

		private readonly Hero _hero;
		private readonly List<Pulse> _pulses = new List<Pulse>(4);
		private readonly List<UnitBase> _targets = new List<UnitBase>(16);

		private TalentDto _dto;
		private EDT.Skill _skill = EDT.Skill.None;
		private EDT.Buff _stance = EDT.Buff.None;

		// 태세(강화)가 켜져 있는가. 켜질 때마다 아래 누적값을 비운다.
		private bool _active;
		private int _hitCount;
		private float _extended;
		private float _cooldownCut;

		// 다음 틱에 시작할 대시 — 피해 처리 도중에 바로 움직이지 않는다.
		private bool _dashRequested;
		private Vector2 _dashTarget;

		private float _veilRemaining;
		private StatModifier _windupModifier;

		// 고른 계열의 액티브 스킬. 각인 전이면 None.
		public EDT.Skill Skill
		{
			get { return _skill; }
		}

		// 대시 중 — 피해를 받지 않는다 (Hero.TakeDamage).
		public bool IsDashing { get; private set; }

		public HeroEngrave(Hero hero)
		{
			_hero = hero;
		}

		// 재능이 바뀔 때마다 TalentAspect 가 스킬을 등록한 뒤 부른다.
		public void Set(TalentDto dto)
		{
			_dto = dto;
			EDT.Skill next = findSkill(dto);
			if (next == _skill)
			{
				return;
			}

			// 계열이 바뀌었다 — 이전 계열의 태세와 남은 공격을 걷는다.
			if (_stance != EDT.Buff.None && _hero.BuffContainer != null)
			{
				_hero.BuffContainer.Remove(_stance);
			}

			_skill = next;
			_stance = findStance(next);
			_active = false;
			_dashRequested = false;
			_pulses.Clear();
			inheritCooldown();
		}

		public void Tick(float dt)
		{
			updateActive();

			if (_active == true && _skill == EDT.Skill.Skill_Engrave_Sage)
			{
				EDT.Skill weaponSkill = getWeaponSkill();
				if (weaponSkill != EDT.Skill.None)
				{
					_hero.SkillContainer.ReduceCooldown(weaponSkill, 0f, dt * WeaponCooldownBonus);
				}
			}

			if (_dashRequested == true)
			{
				tryDash();
			}

			tickVeil(dt);
			tickPulses(dt);
		}

		// 사망 — 걸어 둔 공격과 한시 효과를 버린다.
		public void OnDied()
		{
			_active = false;
			_dashRequested = false;
			_pulses.Clear();
			clearVeil();
		}

		// 현자 — 쓸 수 있는 장비 스킬이 없으면 장비 스킬 모듈 보너스 대신 스킬 피해를 준다.
		public float GetSkillDamageBonus()
		{
			if (_skill != EDT.Skill.Skill_Engrave_Sage || getWeaponSkill() != EDT.Skill.None)
			{
				return 0f;
			}

			Table_TalentNode.Row row = findRule(TalentRuleType.WeaponModuleBoost);
			return (row != null) ? row.RuleVal_3 : 0f;
		}

		// ── 알림 (SkillContainer) ─────────────────────────────────────

		// 평타 한 번이 적중했다. origin 은 가장 가까이 맞은 적의 위치다.
		public void OnNormalHit(Vector2 origin)
		{
			if (_active == false)
			{
				return;
			}

			_hitCount++;
			if (_skill == EDT.Skill.Skill_Engrave_Champion && _hitCount % FlurryPeriod == 0)
			{
				impact(origin);
			}
			else if (_skill == EDT.Skill.Skill_Engrave_Shadow && _hitCount % getDashPeriod() == 0)
			{
				_dashRequested = true;
				_dashTarget = origin;
			}
		}

		public void OnKill()
		{
			if (_active == false)
			{
				return;
			}

			// 끝없는 난타 — 처치마다 지속 시간이 늘어난다.
			Table_TalentNode.Row extend = findRule(TalentRuleType.FlurryExtend);
			if (extend != null)
			{
				float amount = Mathf.Min(extend.RuleVal_1, extend.RuleVal_2 - _extended);
				extendStance(amount);
			}

			// 마력 순환 — 처치마다 이 스킬의 쿨타임이 준다.
			Table_TalentNode.Row cycle = findRule(TalentRuleType.ReleaseCycle);
			if (cycle != null && _cooldownCut < cycle.RuleVal_2)
			{
				float amount = Mathf.Min(cycle.RuleVal_1, cycle.RuleVal_2 - _cooldownCut);
				_cooldownCut += amount;
				_hero.SkillContainer.ReduceCooldown(_skill, 0f, amount);
			}
		}

		// ── 대지 분쇄 (EngraveSmash) ──────────────────────────────────

		// 모으기 시작 — 끌어당기는 대지 · 흔들림 없는 힘
		public void BeginWindup()
		{
			Table_TalentNode.Row unshaken = findRule(TalentRuleType.SmashUnshaken);
			if (unshaken != null && _windupModifier == null)
			{
				_windupModifier = _hero.Stats.AddModifier(StatDetail.StatDetail_DamageReduction_Add, unshaken.RuleVal_1, ConditionSource);
			}

			Table_TalentNode.Row pull = findRule(TalentRuleType.SmashPull);
			if (pull != null)
			{
				pullEnemies(pull.RuleVal_1);
			}
		}

		public void EndWindup()
		{
			if (_windupModifier != null)
			{
				_hero.Stats.RemoveModifier(_windupModifier);
				_windupModifier = null;
			}
		}

		// 내려친 뒤 — 무너진 대지 · 여진. victims 는 내려치기 범위에 있던 적이다.
		public void OnSmashLanded(Vector2 center, float radius, List<UnitBase> victims)
		{
			Table_TalentNode.Row weaken = findRule(TalentRuleType.SmashWeaken);
			if (weaken != null)
			{
				for (int i = 0; i < victims.Count; i++)
				{
					if (victims[i] != null && victims[i].IsDead == false && victims[i].BuffContainer != null)
					{
						victims[i].BuffContainer.Apply(EDT.Buff.BUFF_Engrave_Weaken, weaken.RuleVal_2, 1, _hero, _skill, weaken.RuleVal_1);
					}
				}
			}

			Table_TalentNode.Row aftershock = findRule(TalentRuleType.SmashAftershock);
			if (aftershock != null)
			{
				addCircle(SkillEffect.SE_Engrave_Overlord_Aftershock, center, radius, aftershock.RuleVal_1,
					aftershock.RuleVal_3, Mathf.RoundToInt(aftershock.RuleVal_2));
			}
		}

		// ── 대시 (EngraveDash) ────────────────────────────────────────

		public void SetDashing(bool value)
		{
			IsDashing = value;
		}

		// ── 내부 ──────────────────────────────────────────────────────

		private Table_TalentNode.Row findRule(TalentRuleType rule)
		{
			return TalentRules.FindRule(_dto, rule);
		}

		private static EDT.Skill getWeaponSkill()
		{
			EquipmentInstance weapon = Account.Instance.Loadout.GetEquipped(EquipSlotTypes.Weapon);
			return (weapon != null && weapon.Equipment != null) ? weapon.Equipment.EquipSkill : EDT.Skill.None;
		}

		private static EDT.Skill findSkill(TalentDto dto)
		{
			if (dto == null)
			{
				return EDT.Skill.None;
			}

			for (int i = 0; i < dto.engraveNodes.Count; i++)
			{
				Table_TalentNode.Row row = Table_TalentNode.Get(dto.engraveNodes[i]);
				if (row != null && row.NodeType == TalentNodeType.EngraveMain)
				{
					return row.SkillID;
				}
			}

			return EDT.Skill.None;
		}

		// 액티브가 자신에게 거는 강화 버프. 대지 분쇄는 강화가 없다.
		private static EDT.Buff findStance(EDT.Skill skill)
		{
			switch (skill)
			{
				case EDT.Skill.Skill_Engrave_Champion: return EDT.Buff.BUFF_Engrave_Champion;
				case EDT.Skill.Skill_Engrave_Sage: return EDT.Buff.BUFF_Engrave_Sage;
				case EDT.Skill.Skill_Engrave_Shadow: return EDT.Buff.BUFF_Engrave_Shadow;
				default: return EDT.Buff.None;
			}
		}

		// 계열을 바꿔도 남은 쿨타임은 이어진다 — 초기화가 무료라 그냥 두면 쿨타임을 지우는 수단이 된다.
		private void inheritCooldown()
		{
			SkillRuntime runtime = (_hero.SkillContainer != null) ? _hero.SkillContainer.GetRuntime(_skill) : null;
			if (runtime == null)
			{
				return;
			}

			float remaining = runtime.RemainingCooldown;
			for (int i = 0; i < _allSkills.Length; i++)
			{
				remaining = Mathf.Max(remaining, _hero.SkillContainer.GetRetainedCooldown(_allSkills[i]));
			}

			runtime.RestoreCooldown(remaining);
		}

		private void updateActive()
		{
			bool active = _stance != EDT.Buff.None && _hero.BuffContainer != null && _hero.BuffContainer.Has(_stance) == true;
			if (active == _active)
			{
				return;
			}

			_active = active;
			if (active == true)
			{
				_hitCount = 0;
				_extended = 0f;
				_cooldownCut = 0f;

				// 잔류 마력 — 폭발한 자리(시전 위치)에 남는다.
				Table_TalentNode.Row field = findRule(TalentRuleType.ReleaseField);
				if (field != null)
				{
					addCircle(SkillEffect.SE_Engrave_Sage_Field, _hero.HitCenter, getScanRange(), field.RuleVal_1,
						field.RuleVal_2, Mathf.RoundToInt(field.RuleVal_3 / field.RuleVal_2));
				}

				return;
			}

			// 마지막 일격 — 난타가 끝나는 순간 주변을 친다.
			Table_TalentNode.Row finish = findRule(TalentRuleType.FlurryFinish);
			if (finish != null)
			{
				strikeCircle(SkillEffect.SE_Engrave_Champion_Finish, _hero.HitCenter, finish.RuleVal_2, finish.RuleVal_1);
			}
		}

		private void extendStance(float amount)
		{
			ProjectOne.Buff.BuffRuntime runtime = (amount > 0f) ? _hero.BuffContainer.GetRuntime(_stance) : null;
			if (runtime != null)
			{
				runtime.Extend(amount);
				_extended += amount;
			}
		}

		private float getScanRange()
		{
			ResolvedSkill resolved = _hero.Resolve(_skill);
			return (resolved != null && resolved.IsValid == true) ? resolved.Row.ScanRange : 0f;
		}

		// 투신 충격 — 무거운 난타(피해 배율) · 흡혈 난타(맞은 적마다 회복)
		private void impact(Vector2 center)
		{
			Table_TalentNode.Row heavy = findRule(TalentRuleType.FlurryHeavy);
			float scale = FlurryRatio * ((heavy != null) ? heavy.RuleVal_1 : 1f);
			int hits = strikeCircle(SkillEffect.SE_Engrave_Champion_Impact, center, FlurryRadius, scale);

			Table_TalentNode.Row heal = findRule(TalentRuleType.FlurryHeal);
			if (heal == null || hits == 0 || _hero.Vitals == null)
			{
				return;
			}

			float before = _hero.Vitals.Hp;
			_hero.Vitals.ModifyHp(DamageCalculator.CalculateHeal(_hero, Stat.Stat_MaxHp, heal.RuleVal_1 * hits, 0f));
			int healed = Mathf.RoundToInt(_hero.Vitals.Hp - before);
			if (healed > 0)
			{
				EventManager.Instance.Publish(new HealAppliedEvent(_hero, healed));
			}
		}

		private Table_TalentNode.Row findDashRule()
		{
			Table_TalentNode.Row row = findRule(TalentRuleType.DashQuick);
			return (row != null) ? row : findRule(TalentRuleType.DashDeep);
		}

		private int getDashPeriod()
		{
			Table_TalentNode.Row row = findDashRule();
			return (row != null) ? Mathf.RoundToInt(row.RuleVal_1) : DashPeriod;
		}

		// 요청된 대시를 시작한다. 행동이 막혀 있으면 풀릴 때까지 기다린다.
		// 조작 중이면 움직이지 않고 같은 길이만큼 제자리에서 벤다.
		private void tryDash()
		{
			if (_hero.IsSkillBlocked == true || _hero.SkillContainer.IsRunningBehavior == true)
			{
				return;
			}

			_dashRequested = false;

			Vector2 start = _hero.HitCenter;
			Vector2 dir = _dashTarget - start;
			if (dir.sqrMagnitude < 1e-4f)
			{
				dir = _hero.Mover.Facing;
			}

			dir.Normalize();
			slash(start, dir);

			if (_hero.IsManualMoving == false)
			{
				_hero.SkillContainer.BeginBehavior(_skill, new EngraveDash(dir, DashLength));
			}
		}

		private void slash(Vector2 start, Vector2 dir)
		{
			float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
			VFXManager.Instance.PlayOneShot(DashVfx, new Vector3(start.x, start.y, _hero.transform.position.z), Quaternion.Euler(0f, 0f, angle));

			Table_TalentNode.Row row = findDashRule();
			Pulse cut = default(Pulse);
			cut.effect = SkillEffect.SE_Engrave_Shadow_Slash;
			cut.center = start;
			cut.dir = dir;
			cut.length = DashLength;
			cut.size = DashWidth;
			cut.scale = (row != null) ? row.RuleVal_2 : DashRatio;
			strike(cut);

			// 그림자 잔영 — 같은 길이 조금 뒤 터진다.
			Table_TalentNode.Row echo = findRule(TalentRuleType.DashEcho);
			if (echo != null)
			{
				cut.effect = SkillEffect.SE_Engrave_Shadow_Echo;
				cut.scale = echo.RuleVal_1;
				cut.remaining = echo.RuleVal_2;
				cut.count = 1;
				_pulses.Add(cut);
			}

			// 어둠 걸음 — 잠깐 회피율과 발동 확률이 오른다.
			Table_TalentNode.Row veil = findRule(TalentRuleType.DashVeil);
			if (veil != null)
			{
				if (_veilRemaining <= 0f)
				{
					_hero.Stats.AddModifier(StatDetail.StatDetail_EvasionRate_Add, veil.RuleVal_1, VeilSource);
					_hero.Stats.AddModifier(StatDetail.StatDetail_TriggerChanceBonus_Add, veil.RuleVal_2, VeilSource);
				}

				_veilRemaining = veil.RuleVal_3;
			}
		}

		private void tickVeil(float dt)
		{
			if (_veilRemaining <= 0f)
			{
				return;
			}

			_veilRemaining -= dt;
			if (_veilRemaining <= 0f)
			{
				clearVeil();
			}
		}

		private void clearVeil()
		{
			_veilRemaining = 0f;
			_hero.Stats.RemoveAllFromSource(VeilSource);
		}

		// 반경 안의 적을 히어로 앞까지 끌어온다. 엘리트 · 보스는 끌려오지 않는다 (넉백과 같은 규칙).
		private void pullEnemies(float radius)
		{
			Vector2 center = _hero.HitCenter;
			List<UnitBase> found = TargetResolver.ScanByType(SkillScanTypes.Circle, SkillApplyTarget.Enemy, radius, 0f, _hero,
				useOverride: true, centerOverride: center, facingOverride: Vector2.right);
			for (int i = 0; i < found.Count; i++)
			{
				UnitBase target = found[i];
				if (target.Mover == null || target.IsCrowdControlImmune == true)
				{
					continue;
				}

				Vector2 toHero = center - target.HitCenter;
				float distance = toHero.magnitude - target.Radius - _hero.Radius;
				if (distance > 0.01f)
				{
					target.Mover.Knockback(toHero.normalized, distance, PullDuration);
				}
			}
		}

		private void addCircle(SkillEffect effect, Vector2 center, float radius, float scale, float interval, int count)
		{
			Pulse pulse = default(Pulse);
			pulse.effect = effect;
			pulse.center = center;
			pulse.size = radius;
			pulse.scale = scale;
			pulse.remaining = interval;
			pulse.interval = interval;
			pulse.count = count;
			_pulses.Add(pulse);
		}

		private void tickPulses(float dt)
		{
			for (int i = _pulses.Count - 1; i >= 0; i--)
			{
				Pulse pulse = _pulses[i];
				pulse.remaining -= dt;
				if (pulse.remaining > 0f)
				{
					_pulses[i] = pulse;
					continue;
				}

				pulse.count--;
				pulse.remaining += pulse.interval;
				if (pulse.count > 0)
				{
					_pulses[i] = pulse;
				}
				else
				{
					_pulses.RemoveAt(i);
				}

				strike(pulse);
			}
		}

		private int strikeCircle(SkillEffect effect, Vector2 center, float radius, float scale)
		{
			Pulse pulse = default(Pulse);
			pulse.effect = effect;
			pulse.center = center;
			pulse.size = radius;
			pulse.scale = scale;
			return strike(pulse);
		}

		// 범위 안의 적에게 효과를 건다. 범위에 든 적의 수를 돌려준다.
		private int strike(in Pulse pulse)
		{
			bool isLine = pulse.length > 0f;
			SkillScanTypes type = (isLine == true) ? SkillScanTypes.Line : SkillScanTypes.Circle;
			float range = (isLine == true) ? pulse.length : pulse.size;
			List<UnitBase> found = TargetResolver.ScanByType(type, SkillApplyTarget.Enemy, range, pulse.size, _hero,
				useOverride: true, centerOverride: pulse.center, facingOverride: (isLine == true) ? pulse.dir : Vector2.right);

			// 탐색 버퍼는 효과 적용 중에 덮어써진다.
			_targets.Clear();
			_targets.AddRange(found);
			int count = _targets.Count;

			// 원형은 중심에서 한 번, 직선은 맞은 적마다 연출을 낸다.
			SkillEffectApplier.Apply(pulse.effect, _hero, _skill, _targets, 0, hasCenter: isLine == false, center: pulse.center, damageScale: pulse.scale);
			return count;
		}
	}
}
