using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.Skill;

namespace ProjectOne.Unit
{
	// 마나와 특수공격 (지침 4.3 · 4.4 · 4.5). Hero 가 하나를 가지고, 장착 무기 행이 발동 조건 · 형태 · 수치를 정한다.
	//
	//   발동 조건(SpecialTrigger)
	//     Full    마나가 가득 차면 다음 평타 적중 시 확정, 마나 전부 (대검)
	//     Swing   적을 맞힌 휘두르기마다 확률, 고정 마나 (태도)
	//     Crit    평타가 치명으로 맞으면 확률, 고정 마나 (단검)
	//   형태(SpecialForm)
	//     Instant 발동한 순간 그 자리에서 나간다
	//     Replace 대체평타 — N초 동안 평타 자리가 다른 공격으로 바뀐다
	//
	// 즉시형에 대체평타 공격(EmpowerAttack)이 있으면 "다음 적중 추가 공격"으로 쓴다 (태도 가속, 지침 4.6) —
	// 발동할 때 1번분을 저장하고(쌓이지 않음), 다음 평타가 적중하면 그 휘두르기에 맞은 적에게 낸 뒤 발동 판정을 한다.
	//
	// 회복은 스윙 회복(적을 맞힌 휘두르기 1번당 무기 고정량, 대체평타 포함)과 자연 회복(초당)이고,
	// 둘 다 마나 회복 스탯(%)을 곱한다. 대체평타 중에도 회복은 멈추지 않지만 발동 판정은 하지 않는다.
	public sealed class HeroMana
	{
		public const float Max = 100f;

		// 자연 회복 — 초당 `가안` (지침 4.2)
		private const float NaturalRegenPerSecond = 2f;

		private readonly Hero _hero;
		private readonly HashSet<EDT.Skill> _specialSkills = new HashSet<EDT.Skill>();
		private readonly List<UnitBase> _victims = new List<UnitBase>(1);

		private Table_Equipment.Row _weapon;
		private float _current;
		private float _replaceRemaining;

		// 저장된 "다음 적중 추가 공격" 1번분
		private bool _followUpReady;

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

		// 체력바 아래 마나 바에 보일 비율
		public float DisplayRatio
		{
			get { return _current / Max; }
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
			_followUpReady = false;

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

		public void Tick(float dt)
		{
			if (_replaceRemaining > 0f)
			{
				_replaceRemaining -= dt;
				if (_replaceRemaining <= 0f)
				{
					_replaceRemaining = 0f;
					_hero.Runes.OnEmpowerEnd();		// 룬 끓는 심장 각성
				}
			}

			if (HasWeapon == true && _current < Max)
			{
				addMana(NaturalRegenPerSecond * dt);
			}
		}

		public void OnDied()
		{
			_current = 0f;
			_replaceRemaining = 0f;
			_followUpReady = false;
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

			bool isReplaceAttack = _weapon.SpecialForm == SpecialForm.Replace && id != EDT.Skill.None && id == _weapon.EmpowerAttack;
			if (IsSpecialSkill(id) == true && isReplaceAttack == false)
			{
				return;
			}

			// 저장된 추가 공격 소모 → 그 휘두르기의 발동 판정 순서 (지침 4.6 가속)
			if (_followUpReady == true)
			{
				_followUpReady = false;
				SkillExecutor.Execute(_weapon.EmpowerAttack, _hero, 1f, true, origin, victims);
			}

			// 발동 판정 → 스윙 회복 순서. 대체평타 중 · 이동기를 미루는 중에는 판정하지 않는다 (지침 3.1 · 4.5).
			if (IsReplacing == false && isReplaceAttack == false && isHeldByMove() == false)
			{
				if (_weapon.SpecialTrigger == SpecialTrigger.Full)
				{
					if (_current >= Max)
					{
						fire(_current, origin, victims);
					}
				}
				else if (_weapon.SpecialTrigger == SpecialTrigger.Swing)
				{
					tryChance(origin, victims);
				}
			}

			addMana(_weapon.StaminaGain);
		}

		// 평타의 치명 — 맞은 적마다 (SkillEffectApplier). "치명 시" 발동만 반응한다.
		public void OnNormalCrit(EDT.Skill id, UnitBase victim)
		{
			if (HasWeapon == false || IsReplacing == true || IsSpecialSkill(id) == true || victim == null || isHeldByMove() == true)
			{
				return;
			}

			if (_weapon.SpecialTrigger != SpecialTrigger.Crit)
			{
				return;
			}

			_victims.Clear();
			_victims.Add(victim);
			tryChance(victim.HitCenter, _victims);
		}

		// 돌진 · 대시 특수공격은 유저가 조이스틱으로 움직이는 동안 쓰지 않는다 (지침 3.1).
		// 가득 차면 발동은 가득 찬 채로 기다렸다가 멈춘 뒤 다음 적중에 쓰고, 확률 발동은 판정을 건너뛴다.
		private bool isHeldByMove()
		{
			return _weapon.SpecialHoldOnMove == true && _hero.IsManualMoving == true;
		}

		// 마나 회복 스탯(%)을 곱해 더한다 — 스윙 회복 · 자연 회복 공통 (지침 4.3)
		private void addMana(float amount)
		{
			if (amount <= 0f)
			{
				return;
			}

			if (_hero.Stats != null)
			{
				amount *= 1f + _hero.Stats.GetStat(Stat.Stat_StaminaRegenBonus);
			}

			_current = Mathf.Min(Max, _current + amount);
		}

		// 확률 발동 — 판정하는 순간 마나가 비용보다 적으면 발동하지 않는다 (지침 4.4)
		private void tryChance(Vector2 origin, List<UnitBase> victims)
		{
			if (_current < _weapon.SpecialCost || Random.value >= _weapon.SpecialChance)
			{
				return;
			}

			fire(_weapon.SpecialCost, origin, victims);
		}

		private void fire(float cost, Vector2 origin, List<UnitBase> victims)
		{
			_current = Mathf.Max(0f, _current - cost);

			// 시전 전에 알려야 "특수공격이 발동하면" 버프가 이번 특수공격에 걸린다 (지침 4.5)
			if (_hero.SkillContainer != null)
			{
				_hero.SkillContainer.TriggerOnSpecial(origin);
			}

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
