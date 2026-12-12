using EDT;
using UnityEngine;
using ProjectOne.Combat;
using ProjectOne.Dungeon;
using ProjectOne.Shared;
using ProjectOne.Unit.Stats;

namespace ProjectOne.Unit
{
	// 재능 스킬 노드 중 테이블 스킬로 만들 수 없는 조건형 효과 (재능 설계 4.2). Hero 가 하나를 가지고 매 틱 돌린다.
	//
	//   기선 제압(FirstStrike)      체력이 높은 적에게 주는 피해 — 피해 계산이 GetTargetBonus 를 더한다
	//   버티기(LowHpGuard)          체력이 낮은 동안 피해 감소
	//   굳건함(HighHpDamage)        체력이 높은 동안 주는 피해
	//   멈추지 않는 발(MoveGuard)   이동하는 동안 피해 감소
	//   불사(DeathGuard)            죽을 피해를 체력 1로 버틴다
	//   자석 맥동(MagnetPulse)      일정 시간마다 전리품을 모두 끌어온다
	//
	// 값은 TalentAspect 가 넣는다. 조건이 바뀔 때만 스탯을 붙이고 뗀다.
	public sealed class HeroTalent
	{
		private const string ConditionSource = "TalentCondition";

		// 불사가 다시 준비되는 시각(실제 시간). 씬을 옮기거나 재능을 다시 찍어도 쿨타임이 되돌지 않게 히어로 밖에 둔다.
		private static float _deathGuardReadyAt;

		private readonly Hero _hero;

		private Table_TalentNode.Row _firstStrike;
		private Table_TalentNode.Row _lowHpGuard;
		private Table_TalentNode.Row _highHpDamage;
		private Table_TalentNode.Row _moveGuard;
		private Table_TalentNode.Row _deathGuard;
		private Table_TalentNode.Row _magnetPulse;

		// 지금 붙어 있는 조건부 스탯. 조건이 안 맞으면 null.
		private StatModifier _lowHpModifier;
		private StatModifier _highHpModifier;
		private StatModifier _moveModifier;

		private float _magnetRemaining;

		public HeroTalent(Hero hero)
		{
			_hero = hero;
		}

		public void Set(TalentDto dto)
		{
			_firstStrike = TalentRules.FindRule(dto, TalentRuleType.FirstStrike);
			_lowHpGuard = TalentRules.FindRule(dto, TalentRuleType.LowHpGuard);
			_highHpDamage = TalentRules.FindRule(dto, TalentRuleType.HighHpDamage);
			_moveGuard = TalentRules.FindRule(dto, TalentRuleType.MoveGuard);
			_deathGuard = TalentRules.FindRule(dto, TalentRuleType.DeathGuard);
			_magnetPulse = TalentRules.FindRule(dto, TalentRuleType.MagnetPulse);
			_magnetRemaining = (_magnetPulse != null) ? _magnetPulse.RuleVal_1 : 0f;
		}

		public void Clear()
		{
			Set(null);
			updateConditions();
		}

		public void Tick(float dt)
		{
			updateConditions();
			tickMagnet(dt);
		}

		// 이 대상에게 주는 피해 보너스 (기선 제압). 피해 보너스 레이어에 더한다.
		public float GetTargetBonus(UnitBase target)
		{
			if (_firstStrike == null || DamageCalculator.GetHpRatio(target) < _firstStrike.RuleVal_2)
			{
				return 0f;
			}

			return _firstStrike.RuleVal_1;
		}

		// 죽을 피해를 받았다 — 버틸 수 있으면 무적을 걸고 true.
		public bool TryGuardDeath()
		{
			if (_deathGuard == null || _hero.BuffContainer == null || isDeathGuardCooling() == true)
			{
				return false;
			}

			_deathGuardReadyAt = Time.realtimeSinceStartup + _deathGuard.RuleVal_2;
			_hero.BuffContainer.Apply(EDT.Buff.BUFF_Invincible, _deathGuard.RuleVal_1, 1, _hero, EDT.Skill.None);
			return true;
		}

		// ── 내부 ──────────────────────────────────────────────────────

		// 남은 시간이 쿨타임보다 길면 지난 실행(에디터 플레이)에서 남은 값이다 — 무시한다.
		private bool isDeathGuardCooling()
		{
			float remaining = _deathGuardReadyAt - Time.realtimeSinceStartup;
			return remaining > 0f && remaining <= _deathGuard.RuleVal_2;
		}

		private void updateConditions()
		{
			if (_hero.Stats == null)
			{
				return;
			}

			float hpRatio = (_lowHpGuard != null || _highHpDamage != null) ? DamageCalculator.GetHpRatio(_hero) : 0f;
			bool moving = _moveGuard != null && _hero.Mover != null && _hero.Mover.IsMoving == true;

			toggle(ref _lowHpModifier, _lowHpGuard, _lowHpGuard != null && hpRatio <= _lowHpGuard.RuleVal_2, StatDetail.StatDetail_DamageReduction_Add);
			toggle(ref _highHpModifier, _highHpDamage, _highHpDamage != null && hpRatio >= _highHpDamage.RuleVal_2, StatDetail.StatDetail_DamageBonus_Add);
			toggle(ref _moveModifier, _moveGuard, moving, StatDetail.StatDetail_DamageReduction_Add);
		}

		private void toggle(ref StatModifier modifier, Table_TalentNode.Row row, bool active, StatDetail detail)
		{
			if (active == (modifier != null))
			{
				return;
			}

			if (active == true)
			{
				modifier = _hero.Stats.AddModifier(detail, row.RuleVal_1, ConditionSource);
				return;
			}

			_hero.Stats.RemoveModifier(modifier);
			modifier = null;
		}

		private void tickMagnet(float dt)
		{
			if (_magnetPulse == null)
			{
				return;
			}

			_magnetRemaining -= dt;
			if (_magnetRemaining > 0f)
			{
				return;
			}

			_magnetRemaining = _magnetPulse.RuleVal_1;
			if (DropManager.HasInstance == true)
			{
				DropManager.Instance.PullAllRewardDrops(_hero);
			}
		}
	}
}
