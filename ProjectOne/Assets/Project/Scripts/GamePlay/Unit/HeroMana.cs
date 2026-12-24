using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.Skill;
using ProjectOne.Unit.Stats;

namespace ProjectOne.Unit
{
	// 마나와 특수공격 (지침 4.3 · 4.4 · 4.5). Hero 가 하나를 가지고, 장착 무기 행이 발동 조건 · 형태 · 수치를 정한다.
	//
	//   발동 — 조건(SpecialTrigger) · 확률 · 마나 · 쿨타임 네 칸으로 정한다
	//     Swing   적을 맞힌 휘두르기 (대검 · 태도)
	//     Crit    평타 치명 (단검)
	//     쿨타임이 끝났고 마나가 비용 이상일 때만 판정한다. 최대 마나가 비용보다 작으면 발동하지 않는다.
	//   형태(SpecialForm)
	//     Instant 발동한 순간 그 자리에서 나간다
	//     Replace 대체평타 — N초 동안 평타 자리가 다른 공격으로 바뀐다
	//
	// 즉시형에 대체평타 공격(EmpowerAttack)이 있으면 "다음 적중 추가 공격"으로 쓴다 (태도 가속, 지침 4.6) —
	// 발동할 때 1번분을 저장하고(쌓이지 않음), 다음 평타가 적중하면 그 휘두르기에 맞은 적에게 낸 뒤 발동 판정을 한다.
	//
	// 회복은 적중 시 마나(적을 맞힌 휘두르기 1번당, 대체평타 포함)와 마나 재생(초당) 스탯이고,
	// 둘 다 특성 지혜의 마나 회복 증폭을 곱한다. 대체평타 중에도 회복은 멈추지 않지만 발동 판정은 하지 않는다.
	//
	// 특수공격의 피해 · 범위 배율은 발동할 때 정해 다음 발동까지 유지한다 — 특수공격 스킬은 특수공격으로만 쓰이므로
	// 대체평타 동안의 공격과 늦게 터지는 장판도 그 발동의 배율을 받는다.
	//   장비 강화 (지침 8.2 형식 2 · 29)  "특수공격 발동 시" 장비 효과(SpecialBoost)가 이번 발동에 더한다
	//   룬 특수공격 묶음 · 넘쳐흐름 (지침 7.2)  장비 강화와 같은 칸에 더한다
	public sealed class HeroMana
	{
		// 기본 최대 마나 — 그 위는 최대 마나 스탯으로 늘린다 (지침 4.3)
		public const float BaseMax = 100f;

		// 룬 넘쳐흐름 — 넘친 마나 1당 다음 특수공격 피해 증가
		private const float OVERFLOW_PER_MANA = 0.01f;

		private readonly Hero _hero;
		private readonly HashSet<EDT.Skill> _specialSkills = new HashSet<EDT.Skill>();
		private readonly List<UnitBase> _victims = new List<UnitBase>(1);

		private Table_Equipment.Row _weapon;
		private float _current;
		private float _replaceRemaining;

		// 특수공격 쿨타임 — 대체평타는 끝난 뒤부터 센다
		private float _cooldownRemaining;

		// 저장된 "다음 적중 추가 공격" 1번분
		private bool _followUpReady;

		// 이번 휘두르기의 치명 발동 판정을 이미 했는가 — 여러 명이 치명으로 맞아도 한 번만 판정한다 (지침 4.4)
		private bool _critChecked;

		// 특수공격을 쓰지 않은 시간 (장비 쉰 시간 강화)
		private float _idleSeconds;

		// 마지막 특수공격이 끝난 뒤 지난 시간 — 대체평타가 이어지는 동안은 흐르지 않는다 (룬 연격)
		private float _chainSeconds = float.MaxValue;

		// 가득 찬 뒤 넘친 마나가 모은 다음 특수공격 피해 증가 (룬 넘쳐흐름)
		private float _overflow;

		// 이번 발동에 장비 효과가 더한 강화 — fire 가 발동 판정 직후 모은다
		private float _boostDamage;
		private float _boostArea;

		// 마지막 발동이 정한 특수공격 피해 · 범위 배율
		private float _specialDamageScale = 1f;
		private float _specialAreaScale = 1f;

		// 최대 마나 캐시 — 스탯 Version 이나 룬 값이 바뀌면 다시 계산한다
		private float _max = BaseMax;
		private int _maxVersion = -1;
		private float _maxRuneRate;
		private StatContainer _maxStats;

		public HeroMana(Hero hero)
		{
			_hero = hero;
		}

		public float Current
		{
			get { return _current; }
		}

		public bool HasWeapon
		{
			get { return _weapon != null && _weapon.SpecialForm != SpecialForm.None; }
		}

		// 대체평타가 이어지는 중인가
		public bool IsReplacing
		{
			get { return _replaceRemaining > 0f; }
		}

		// 최대 마나 — (기본 100 + 최대 마나 스탯) × (1 + 룬 최대 마나)
		public float Max
		{
			get
			{
				// 스탯이 바뀐 때만 다시 읽는다 — 한 프레임에 Tick · 회복 · 표시에서 여러 번 불린다
				if (_hero.Stats == null)
				{
					return BaseMax;
				}

				float runeRate = _hero.Runes.Get(RuneEffectType.MaxMana);
				if (_maxStats != _hero.Stats || _maxVersion != _hero.Stats.Version || _maxRuneRate != runeRate)
				{
					_maxRuneRate = runeRate;
					_maxStats = _hero.Stats;
					_maxVersion = _hero.Stats.Version;
					_max = Mathf.Max(0f, (BaseMax + _hero.Stats.GetStat(Stat.Stat_MaxMana)) * (1f + runeRate));
				}

				return _max;
			}
		}

		// 체력바 아래 마나 바에 보일 비율
		public float DisplayRatio
		{
			get
			{
				float max = Max;
				return (max > 0f) ? _current / max : 0f;
			}
		}

		// 특수공격(대체평타 공격 포함)이 받는 피해 배율 — 마지막 발동이 정했다
		public float SpecialDamageScale
		{
			get { return _specialDamageScale; }
		}

		// 마지막 발동이 정한 특수공격 범위 배율 — 대체평타의 스윙 범위는 이 위에 곱한다
		public float SpecialAreaScale
		{
			get { return _specialAreaScale; }
		}

		// 무기를 바꿀 때 SkillAspect 가 부른다. 같은 무기를 다시 적용하면(강화 · 승급) 마나를 이어 간다.
		public void SetWeapon(Table_Equipment.Row weapon)
		{
			if (weapon == _weapon)
			{
				return;
			}

			_weapon = weapon;
			_current = 0f;
			_replaceRemaining = 0f;
			_cooldownRemaining = 0f;
			_followUpReady = false;
			_idleSeconds = 0f;
			_chainSeconds = float.MaxValue;
			_overflow = 0f;
			setSpecialScale(1f, 1f);

			_specialSkills.Clear();
			if (weapon != null)
			{
				addSpecial(weapon.SpecialSkill);
				addSpecial(weapon.EmpowerAttack);
			}
		}

		// 특수공격에서 나온 공격인가 — 피해 계산이 특수공격 피해를 붙인다.
		// 특수공격이 부여한 스킬과 대체평타 공격도 포함한다.
		public bool IsSpecialSkill(EDT.Skill id)
		{
			return id != EDT.Skill.None && _specialSkills.Contains(id);
		}

		// 평타 휘두르기로 셀 공격인가 — 즉시형 특수공격은 휘두르기가 아니다. 대체평타 공격은 평타 자리를 대신하므로 휘두르기다.
		public bool IsSwing(EDT.Skill id)
		{
			if (IsSpecialSkill(id) == false)
			{
				return true;
			}

			return _weapon != null && _weapon.SpecialForm == SpecialForm.Replace && id == _weapon.EmpowerAttack;
		}

		public void Tick(float dt)
		{
			if (_replaceRemaining > 0f)
			{
				_replaceRemaining -= dt;
				if (_replaceRemaining <= 0f)
				{
					_replaceRemaining = 0f;
				}
			}
			else
			{
				_chainSeconds += dt;
				_cooldownRemaining = Mathf.Max(0f, _cooldownRemaining - dt);
			}

			if (HasWeapon == true)
			{
				_idleSeconds += dt;

				// 최대 마나 장비를 벗어 최대가 줄었으면 넘친 마나를 자른다
				float max = Max;
				if (_current > max)
				{
					_current = max;
				}
				else if (_current < max || _hero.Runes.Get(RuneEffectType.Overflow) > 0f)
				{
					addMana(getStat(Stat.Stat_ManaRegen) * dt);
				}
			}
		}

		// 장비 효과의 마나 고정량 회복 — 마나 회복 증폭을 곱하지 않는다 (지침 8.2)
		public void Gain(float amount)
		{
			if (HasWeapon == false || amount <= 0f)
			{
				return;
			}

			setMana(_current + amount);
		}

		// "특수공격 발동 시" 장비 효과가 이번 발동을 강화한다 (SkillEffectApplier — SpecialBoost).
		// 쉰 시간 강화는 쉰 초 × idlePerSecond 를 idleCap 까지 피해에 더한다.
		public void AddBoost(float damage, float area, float idlePerSecond, float idleCap)
		{
			_boostDamage += damage;
			_boostArea += area;
			if (idlePerSecond > 0f)
			{
				_boostDamage += Mathf.Min(_idleSeconds * idlePerSecond, idleCap);
			}
		}

		public void OnDied()
		{
			_current = 0f;
			_replaceRemaining = 0f;
			_cooldownRemaining = 0f;
			_followUpReady = false;
			_idleSeconds = 0f;
			_chainSeconds = float.MaxValue;
			_overflow = 0f;
		}

		// 평타 1회를 대신할 스킬 — SkillContainer.TryCast 가 평타를 쏘기 직전에 묻는다. 대체평타 중이 아니면 None.
		public EDT.Skill TakeNormalReplacement()
		{
			if (HasWeapon == false || IsReplacing == false || _weapon.SpecialForm != SpecialForm.Replace)
			{
				return EDT.Skill.None;
			}

			return _weapon.EmpowerAttack;
		}

		// 평타(대체평타 포함)가 실제로 적중했다 — 휘두르기 1번당 한 번 (SkillContainer.NotifyNormalAttackHit).
		public void OnNormalHit(EDT.Skill id, Vector2 origin, List<UnitBase> victims)
		{
			if (HasWeapon == false)
			{
				return;
			}

			_critChecked = false;
			bool isReplaceAttack = IsSpecialSkill(id) == true && IsSwing(id) == true;
			if (IsSwing(id) == false)
			{
				return;
			}

			// 저장된 추가 공격 소모 → 그 휘두르기의 발동 판정 순서 (지침 4.6 가속)
			if (_followUpReady == true)
			{
				_followUpReady = false;
				SkillExecutor.Execute(_weapon.EmpowerAttack, _hero, 1f, true, origin, victims);
			}

			// 발동 판정 → 마나 회복 순서. 대체평타 중 · 이동기를 미루는 중에는 판정하지 않는다 (지침 3.1 · 4.5).
			if (_weapon.SpecialTrigger == SpecialTrigger.Swing && IsReplacing == false && isReplaceAttack == false && isHeldByMove() == false)
			{
				tryFire(origin, victims);
			}

			addMana(getStat(Stat.Stat_ManaOnHit));
		}

		// 평타의 치명 — 맞은 적마다 불리지만 (SkillEffectApplier) 휘두르기 1번당 첫 치명만 판정한다.
		public void OnNormalCrit(EDT.Skill id, UnitBase victim)
		{
			if (HasWeapon == false || IsReplacing == true || IsSpecialSkill(id) == true || victim == null || isHeldByMove() == true)
			{
				return;
			}

			if (_weapon.SpecialTrigger != SpecialTrigger.Crit || _critChecked == true)
			{
				return;
			}

			_critChecked = true;

			_victims.Clear();
			_victims.Add(victim);
			tryFire(victim.HitCenter, _victims);
		}

		// 돌진 · 대시 특수공격은 유저가 조이스틱으로 움직이는 동안 쓰지 않는다 (지침 3.1).
		// 그동안의 적중은 발동 판정을 건너뛴다.
		private bool isHeldByMove()
		{
			return _weapon.SpecialHoldOnMove == true && _hero.IsManualMoving == true;
		}

		private float getStat(Stat stat)
		{
			return (_hero.Stats != null) ? _hero.Stats.GetStat(stat) : 0f;
		}

		// 특성 지혜의 마나 회복 증폭을 곱해 더한다 — 적중 시 마나 · 마나 재생 공통 (지침 6.3)
		private void addMana(float amount)
		{
			if (amount <= 0f)
			{
				return;
			}

			setMana(_current + amount * (1f + _hero.Traits.ManaRecoveryAmp));
		}

		// 최대치로 자른다. 넘친 양은 룬 넘쳐흐름이 모은다.
		private void setMana(float value)
		{
			float max = Max;
			if (value > max)
			{
				_overflow = Mathf.Min(_hero.Runes.Get(RuneEffectType.Overflow), _overflow + (value - max) * OVERFLOW_PER_MANA);
			}

			_current = Mathf.Min(max, value);
		}

		// 쿨타임이 끝났고 마나가 비용 이상이면 확률로 발동한다 (지침 4.4)
		private void tryFire(Vector2 origin, List<UnitBase> victims)
		{
			// 비용은 룬 큰 한 방이 늘린다 — 최대 마나보다 커지면 발동하지 않는다
			float cost = _weapon.SpecialCost * (1f + _hero.Runes.Get(RuneEffectType.SpecialCost));
			if (_cooldownRemaining > 0f || _current < cost || Random.value >= _weapon.SpecialChance)
			{
				return;
			}

			fire(cost, origin, victims);
		}

		private void fire(float cost, Vector2 origin, List<UnitBase> victims)
		{
			_current = Mathf.Max(0f, _current - cost);
			_cooldownRemaining = _weapon.SpecialCooldown;
			bool blinked = _hero.Runes.MoveForSpecial(victims);

			// 시전 전에 알려야 "특수공격이 발동하면" 버프와 강화가 이번 특수공격에 걸린다 (지침 4.5)
			_boostDamage = 0f;
			_boostArea = 0f;
			if (_hero.SkillContainer != null)
			{
				_hero.SkillContainer.TriggerOnSpecial(origin);
			}

			float damageScale = Mathf.Max(0f, 1f + _boostDamage + takeRuneDamage());
			float areaScale = 1f + _boostArea + _hero.Runes.Get(RuneEffectType.SpecialArea);
			if (blinked == true)
			{
				areaScale += _hero.Runes.Get(RuneEffectType.BlinkArea);
			}

			setSpecialScale(damageScale, areaScale);
			_idleSeconds = 0f;
			_chainSeconds = 0f;

			if (_weapon.SpecialForm == SpecialForm.Replace)
			{
				_replaceRemaining = _weapon.SpecialDuration;
				if (_weapon.SpecialSkill != EDT.Skill.None)
				{
					SkillExecutor.Execute(_weapon.SpecialSkill, _hero, 1f);
				}

				return;
			}

			SkillExecutor.Execute(_weapon.SpecialSkill, _hero, 1f, true, origin, victims);
			if (_weapon.EmpowerAttack != EDT.Skill.None)
			{
				_followUpReady = true;
			}
		}

		// 룬이 이번 특수공격에 더하는 피해 — 연격 · 넘쳐흐름. 모아 둔 넘친 마나는 여기서 쓴다.
		private float takeRuneDamage()
		{
			HeroRunes runes = _hero.Runes;
			float sum = (_chainSeconds <= runes.Get(RuneEffectType.ChainWindow)) ? runes.Get(RuneEffectType.ChainDamage) : runes.Get(RuneEffectType.ChainPenalty);
			sum += Mathf.Min(_overflow, runes.Get(RuneEffectType.Overflow));
			_overflow = 0f;
			return sum;
		}

		// 특수공격 스킬 전부의 범위를 리졸브 사본에 건다 — 바뀐 스킬만 다시 리졸브된다.
		private void setSpecialScale(float damageScale, float areaScale)
		{
			_specialDamageScale = damageScale;
			_specialAreaScale = areaScale;
			HashSet<EDT.Skill>.Enumerator e = _specialSkills.GetEnumerator();
			while (e.MoveNext() == true)
			{
				float swingBonus = (_hero.SkillContainer != null) ? _hero.SkillContainer.GetSwingAreaBonus(e.Current) : 1f;
				_hero.SkillResolver.SetAreaScale(e.Current, areaScale * swingBonus);
			}
		}

		// 특수공격과, 특수공격이 SkillGrant 로 부여하는 스킬을 모은다.
		private void addSpecial(EDT.Skill id)
		{
			if (id == EDT.Skill.None || _specialSkills.Add(id) == false)
			{
				return;
			}

			Table_Skill.Row row = Table_Skill.Get(id);
			if (row == null)
			{
				return;
			}

			addGranted(row.EffectID_01);
			addGranted(row.EffectID_02);
		}

		private void addGranted(SkillEffect effect)
		{
			if (effect == SkillEffect.None)
			{
				return;
			}

			Table_SkillEffect.Row row = Table_SkillEffect.Get(effect);
			if (row == null || row.EffectType != SkillEffectTypes.SkillGrant)
			{
				return;
			}

			SkillGrantParams p;
			if (SkillEffectParams.TryParseSkillGrant(row, out p) == true)
			{
				addSpecial(p.RefID);
			}
		}
	}
}
