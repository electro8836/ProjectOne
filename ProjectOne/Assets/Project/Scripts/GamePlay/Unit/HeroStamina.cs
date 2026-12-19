using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.Skill;

namespace ProjectOne.Unit
{
	// 스태미나와 특수기 (지침 4.1 · 4.2). Hero 가 하나를 가지고, 장착 무기 행이 형태와 수치를 정한다.
	//
	//   일격형(Strike)   가득 차면 다음 평타 한 번을 특수기가 대신한다
	//   강화형(Empower)  가득 차면 N초 동안 강화 — 시작할 때 특수기를 한 번 쓰고, 강화 평타가 있으면 그동안 평타를 대신한다
	//   소모형(Consume)  치명타 · 평타 적중 때 확률로 스태미나 일부를 써서 특수기를 쓴다
	//
	// 회복은 평타가 실제로 적중했을 때 스윙당 한 번, 무기 고정량에 스태미나 회복 스탯(%)을 곱해 더한다.
	// 특수기 자신의 적중과 강화 중에는 차지 않는다.
	public sealed class HeroStamina
	{
		public const float Max = 100f;

		private readonly Hero _hero;
		private readonly HashSet<EDT.Skill> _specialSkills = new HashSet<EDT.Skill>();
		private readonly List<UnitBase> _victims = new List<UnitBase>(1);

		private Table_Equipment.Row _weapon;
		private float _current;
		private float _empowerRemaining;

		// 가득 찼지만 이동 중이라 미뤄 둔 일격형 특수기가 있는가
		private bool _strikeReady;

		public HeroStamina(Hero hero)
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

		public bool IsEmpowered
		{
			get { return _empowerRemaining > 0f; }
		}

		// 바에 보일 비율 — 강화 중에는 남은 시간이다 (지침 4.2).
		public float DisplayRatio
		{
			get
			{
				if (IsEmpowered == true)
				{
					return (_weapon.SpecialDuration > 0f) ? _empowerRemaining / _weapon.SpecialDuration : 0f;
				}

				return _current / Max;
			}
		}

		// 무기를 바꿀 때 SkillAspect 가 부른다. 같은 무기를 다시 적용하면(강화 · 승급) 게이지를 이어 간다.
		public void SetWeapon(Table_Equipment.Row weapon)
		{
			if (weapon == _weapon)
			{
				return;
			}

			_weapon = weapon;
			_current = 0f;
			_empowerRemaining = 0f;
			_strikeReady = false;

			_specialSkills.Clear();
			if (weapon != null)
			{
				addSpecial(weapon.SpecialSkill);
				addSpecial(weapon.EmpowerAttack);
			}
		}

		// 특수기에서 나온 공격인가 — 피해 계산이 특수기 피해를 붙이고, 회복에서 뺀다.
		// 특수기가 부여한 스킬(백화 3연베기 등)도 포함한다.
		public bool IsSpecialSkill(EDT.Skill id)
		{
			return id != EDT.Skill.None && _specialSkills.Contains(id);
		}

		public void Tick(float dt)
		{
			if (_empowerRemaining > 0f)
			{
				_empowerRemaining -= dt;
				if (_empowerRemaining <= 0f)
				{
					_empowerRemaining = 0f;
					_hero.Runes.OnEmpowerEnd();		// 룬 끓는 심장 각성
				}
			}
		}

		public void OnDied()
		{
			_current = 0f;
			_empowerRemaining = 0f;
			_strikeReady = false;
		}

		// 평타 1회를 대신할 스킬 — SkillContainer.TryCast 가 평타를 쏘기 직전에 묻는다. 없으면 None.
		public EDT.Skill TakeNormalReplacement()
		{
			if (HasWeapon == false)
			{
				return EDT.Skill.None;
			}

			if (_weapon.SpecialForm == SpecialForm.Empower)
			{
				return IsEmpowered == true ? _weapon.EmpowerAttack : EDT.Skill.None;
			}

			if (_weapon.SpecialForm != SpecialForm.Strike || _strikeReady == false)
			{
				return EDT.Skill.None;
			}

			// 돌진 · 대시는 유저가 조이스틱으로 움직이는 동안 미룬다 (지침 3.1)
			if (_weapon.SpecialHoldOnMove == true && _hero.IsManualMoving == true)
			{
				return EDT.Skill.None;
			}

			_strikeReady = false;
			_current = 0f;
			notifySpecial(_hero.HitCenter);
			return _weapon.SpecialSkill;
		}

		// 평타가 실제로 적중했다 — 스윙당 한 번 (SkillContainer.NotifyNormalAttackHit).
		public void OnNormalHit(EDT.Skill id, Vector2 origin, List<UnitBase> victims)
		{
			if (HasWeapon == false || IsSpecialSkill(id) == true)
			{
				return;
			}

			if (_weapon.SpecialForm == SpecialForm.Consume && _weapon.SpecialTrigger == SpecialTrigger.Swing)
			{
				tryConsume(origin, victims);
			}

			gain();
		}

		// 평타의 치명타 — 맞은 적마다 (SkillEffectApplier). 소모형 "치명타 시" 만 반응한다.
		public void OnNormalCrit(EDT.Skill id, UnitBase victim)
		{
			if (HasWeapon == false || IsSpecialSkill(id) == true || victim == null)
			{
				return;
			}

			if (_weapon.SpecialForm != SpecialForm.Consume || _weapon.SpecialTrigger != SpecialTrigger.Crit)
			{
				return;
			}

			_victims.Clear();
			_victims.Add(victim);
			tryConsume(victim.HitCenter, _victims);
		}

		private void gain()
		{
			if (IsEmpowered == true || _strikeReady == true)
			{
				return;
			}

			float amount = _weapon.StaminaGain;
			if (_hero.Stats != null)
			{
				amount *= 1f + _hero.Stats.GetStat(Stat.Stat_StaminaRegenBonus);
			}

			_current = Mathf.Min(Max, _current + amount);
			if (_current < Max)
			{
				return;
			}

			switch (_weapon.SpecialForm)
			{
				case SpecialForm.Strike:
					_strikeReady = true;
					break;
				case SpecialForm.Empower:
					startEmpower();
					break;
			}
		}

		private void startEmpower()
		{
			_current = 0f;
			_empowerRemaining = _weapon.SpecialDuration;
			if (_weapon.SpecialSkill != EDT.Skill.None)
			{
				SkillExecutor.Execute(_weapon.SpecialSkill, _hero, 1f);
			}

			notifySpecial(_hero.HitCenter);
		}

		// 특수기 발동을 장비 효과(OnSpecial)에 알린다 — 일격형은 평타를 대신하기 직전, 강화형은 강화 시작, 소모형은 시전 직전.
		// 시전 전에 알려야 "다음 특수기" 강화·충전 버프가 이번 특수기에 걸린다.
		private void notifySpecial(Vector2 origin)
		{
			if (_hero.SkillContainer != null)
			{
				_hero.SkillContainer.TriggerOnSpecial(origin);
			}
		}

		private void tryConsume(Vector2 origin, List<UnitBase> victims)
		{
			if (_current < _weapon.SpecialCost || Random.value >= _weapon.SpecialChance)
			{
				return;
			}

			_current -= _weapon.SpecialCost;
			notifySpecial(origin);
			SkillExecutor.Execute(_weapon.SpecialSkill, _hero, 1f, true, origin, victims);
		}

		// 특수기와, 특수기가 SkillGrant 로 부여하는 스킬을 모은다.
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
