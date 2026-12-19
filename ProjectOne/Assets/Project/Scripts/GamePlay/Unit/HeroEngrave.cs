using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.Shared;
using ProjectOne.Skill;

namespace ProjectOne.Unit
{
	// 각인 4종의 대표 효과 중 테이블 스킬로 만들 수 없는 것 (빌드 지침 5장). Hero 가 하나를 가지고 매 틱 돌린다.
	//
	//   투신(Champion)   투지 — 평타 적중마다 버프 1중첩. 연타 — 중첩당 확률로 평타 한 번 더
	//   현자(Sage)       지배 — 히어로 중심 원형 피해를 주기마다 준다 (룬 쿨타임 · 통찰은 룬 단계에서 연결)
	//   폭군(Tyrant)     브레이크 피해 증가. 위압 — 적중 시 확률로 패기(원형 피해 · 경직 · 브레이크 · 압도)
	//   패왕(Overlord)   패도 — 2배 피해 중 일부가 4배 (DamageCalculator 가 QuadRate 를 본다)
	//
	// 스탯만 바꾸는 노드(공속 상한 · 정예·보스 피해 · 극한 · 일격)는 TalentAspect 가 스탯으로 건다.
	// 여기서 내는 공격은 확률로 나간 공격이라 다시 확률 발동하지 않는다 (지침 3.1) — 패기는 온히트를 켜지 않는다.
	public sealed class HeroEngrave
	{
		// 위압 — 패기 기본 반경 · 정예·보스에게 주는 브레이크 양 · 경직 시간 · 경직 뒤 면역 (가안)
		private const float RoarRadius = 2.5f;
		private const float RoarBreak = 3f;
		private const float StunDuration = 1f;
		private const float StunImmunity = 1f;

		private readonly Hero _hero;
		private readonly List<UnitBase> _targets = new List<UnitBase>(16);

		// 일반 몬스터마다 다시 경직될 수 있는 시각
		private readonly Dictionary<UnitBase, float> _stunReadyAt = new Dictionary<UnitBase, float>();
		private readonly List<UnitBase> _expired = new List<UnitBase>(8);

		private Table_TalentNode.Row _fury;
		private Table_TalentNode.Row _furyMax;
		private Table_TalentNode.Row _flurry;
		private Table_TalentNode.Row _dominion;
		private Table_TalentNode.Row _roar;
		private Table_TalentNode.Row _roarBoost;
		private Table_TalentNode.Row _crush;

		private float _breakScale = 1f;
		private float _quadRate;
		private float _insightScale = 1f;
		private float _runeCooldownReduction;
		private float _dominionRemaining;

		// 연타가 낸 평타가 다시 연타를 굴리지 않게 막는다.
		private bool _inFlurry;

		// 브레이크 피해 배율 (폭군) — Monster.TakeDamage 가 곱한다.
		public float BreakScale
		{
			get { return _breakScale; }
		}

		// 2배 피해가 4배가 될 확률 (패왕 패도)
		public float QuadRate
		{
			get { return _quadRate; }
		}

		// 현자 통찰 — 룬 · 장비 효과의 확률 발동 배율 (발동 확률 스탯을 더한 뒤 곱한다)
		public float InsightScale
		{
			get { return _insightScale; }
		}

		// 현자 룬 쿨 감소 — 시작 노드와 2단계 노드 중 큰 값 (노드 설명의 값이 그 단계의 총량이다)
		public float RuneCooldownReduction
		{
			get { return _runeCooldownReduction; }
		}

		public HeroEngrave(Hero hero)
		{
			_hero = hero;
		}

		// 재능이 바뀔 때마다 TalentAspect 가 부른다. 계열이나 노드가 바뀌면 진행 중인 효과는 끝난다 (재능 설계 5장).
		public void Set(TalentDto dto)
		{
			_fury = TalentRules.FindRule(dto, TalentRuleType.Fury);
			_furyMax = TalentRules.FindRule(dto, TalentRuleType.FuryMax);
			_flurry = TalentRules.FindRule(dto, TalentRuleType.Flurry);
			_dominion = TalentRules.FindRule(dto, TalentRuleType.Dominion);
			_roar = TalentRules.FindRule(dto, TalentRuleType.Roar);
			_roarBoost = TalentRules.FindRule(dto, TalentRuleType.RoarBoost);
			_crush = TalentRules.FindRule(dto, TalentRuleType.Crush);

			Table_TalentNode.Row breakBonus = TalentRules.FindRule(dto, TalentRuleType.BreakBonus);
			_breakScale = 1f + ((breakBonus != null) ? breakBonus.RuleVal_1 : 0f);

			Table_TalentNode.Row quad = TalentRules.FindRule(dto, TalentRuleType.DoubleToQuad);
			_quadRate = (quad != null) ? quad.RuleVal_1 : 0f;

			Table_TalentNode.Row insight = TalentRules.FindRule(dto, TalentRuleType.Insight);
			_insightScale = (insight != null && insight.RuleVal_1 > 0f) ? insight.RuleVal_1 : 1f;
			_runeCooldownReduction = maxRuleValue(dto, TalentRuleType.RuneCooldown);

			_dominionRemaining = (_dominion != null) ? _dominion.RuleVal_2 : 0f;
			clearFury();
		}

		public void Tick(float dt)
		{
			tickDominion(dt);
		}

		// 각인 노드 중 이 규칙의 RuleVal_1 최댓값
		private static float maxRuleValue(TalentDto dto, TalentRuleType rule)
		{
			float max = 0f;
			int count = (dto != null && dto.engraveNodes != null) ? dto.engraveNodes.Count : 0;
			for (int i = 0; i < count; i++)
			{
				Table_TalentNode.Row row = Table_TalentNode.Get(dto.engraveNodes[i]);
				if (row != null && row.RuleType == rule && row.RuleVal_1 > max)
				{
					max = row.RuleVal_1;
				}
			}

			return max;
		}

		// 사망 — 쌓인 투지를 버린다.
		public void OnDied()
		{
			clearFury();
			_stunReadyAt.Clear();
		}

		// ── 알림 (SkillContainer · SkillEffectApplier) ────────────────

		// 평타 한 번(스윙)이 적중했다. 특수기도 평타로 취급하므로 투지는 쌓지만 연타는 나가지 않는다.
		// 연타가 낸 평타도 투지는 쌓되 연타를 다시 굴리지 않는다 (지침 3.1).
		public void OnNormalHit(EDT.Skill id)
		{
			if (_fury == null || _hero.BuffContainer == null)
			{
				return;
			}

			int max = (int)((_furyMax != null) ? _furyMax.RuleVal_1 : _fury.RuleVal_1);
			_hero.BuffContainer.Apply(EDT.Buff.BUFF_Engrave_Fury, _fury.RuleVal_2, max, _hero, EDT.Skill.None);

			if (_flurry == null || _inFlurry == true || _hero.Stamina.IsSpecialSkill(id) == true)
			{
				return;
			}

			int stacks = _hero.BuffContainer.GetStack(EDT.Buff.BUFF_Engrave_Fury);
			if (Random.value >= stacks * _flurry.RuleVal_1)
			{
				return;
			}

			_inFlurry = true;
			_targets.Clear();
			SkillEffectApplier.Apply(SkillEffect.SE_Engrave_Champion_Flurry, _hero, EDT.Skill.None, _targets, 0);
			_inFlurry = false;
		}

		// 히어로의 공격이 적에게 적중했다(온히트가 켜진 피해만). 위압을 굴린다.
		public void OnHit()
		{
			if (_roar == null || Random.value >= _roar.RuleVal_1)
			{
				return;
			}

			roar();
		}

		// ── 내부 ──────────────────────────────────────────────────────

		private void clearFury()
		{
			if (_hero.BuffContainer != null)
			{
				_hero.BuffContainer.Remove(EDT.Buff.BUFF_Engrave_Fury);
			}
		}

		// 지배 — 주기마다 히어로 중심 원형 피해. 틱은 평타가 아니라 스태미나를 채우지 않는다.
		private void tickDominion(float dt)
		{
			if (_dominion == null)
			{
				return;
			}

			_dominionRemaining -= dt;
			if (_dominionRemaining > 0f)
			{
				return;
			}

			_dominionRemaining += _dominion.RuleVal_2;
			if (_dominionRemaining <= 0f)
			{
				_dominionRemaining = _dominion.RuleVal_2;
			}

			strikeCircle(SkillEffect.SE_Engrave_Sage_Dominion, _dominion.RuleVal_3, _dominion.RuleVal_1);
		}

		// 위압 — 패기를 터뜨린다. 일반 몬스터는 확률로 경직, 정예 · 보스는 브레이크, 압도는 맞은 적 모두에게.
		private void roar()
		{
			float rangeBonus = (_roarBoost != null) ? _roarBoost.RuleVal_1 : 0f;
			float stunChance = (_roarBoost != null) ? _roarBoost.RuleVal_2 : _roar.RuleVal_3;
			int count = strikeCircle(SkillEffect.SE_Engrave_Tyrant_Roar, RoarRadius * (1f + rangeBonus), _roar.RuleVal_2);
			if (count == 0)
			{
				return;
			}

			float now = Time.time;
			for (int i = 0; i < _targets.Count; i++)
			{
				UnitBase target = _targets[i];
				if (target == null || target.IsDead == true || target.BuffContainer == null)
				{
					continue;
				}

				if (_crush != null)
				{
					target.BuffContainer.Apply(EDT.Buff.BUFF_Engrave_Crush, _crush.RuleVal_2, 1, _hero, EDT.Skill.None, _crush.RuleVal_1);
				}

				if (target.MonsterType == MonsterType.Elite || target.MonsterType == MonsterType.Boss)
				{
					Monster monster = target as Monster;
					if (monster != null && monster.Break != null)
					{
						monster.Break.ApplyBreakDamage(RoarBreak * _breakScale);
					}

					continue;
				}

				float readyAt;
				if (_stunReadyAt.TryGetValue(target, out readyAt) == true && now < readyAt)
				{
					continue;
				}

				if (Random.value < stunChance)
				{
					target.BuffContainer.Apply(EDT.Buff.BUFF_Stun, StunDuration, 1, _hero, EDT.Skill.None);
					_stunReadyAt[target] = now + StunDuration + StunImmunity;
				}
			}

			pruneStunTimes(now);
		}

		// 면역이 끝난 기록을 지운다 — 풀로 돌아간 몬스터가 다시 나와도 기록이 남지 않게 한다.
		private void pruneStunTimes(float now)
		{
			_expired.Clear();
			Dictionary<UnitBase, float>.Enumerator e = _stunReadyAt.GetEnumerator();
			while (e.MoveNext() == true)
			{
				if (e.Current.Value <= now)
				{
					_expired.Add(e.Current.Key);
				}
			}

			for (int i = 0; i < _expired.Count; i++)
			{
				_stunReadyAt.Remove(_expired[i]);
			}
		}

		// 히어로 중심 원형 안의 적에게 효과를 건다. 맞은 적은 _targets 에 남는다. 범위에 든 적의 수를 돌려준다.
		private int strikeCircle(SkillEffect effect, float radius, float scale)
		{
			Vector2 center = _hero.HitCenter;
			List<UnitBase> found = TargetResolver.ScanByType(SkillScanTypes.Circle, SkillApplyTarget.Enemy, radius, radius, _hero,
				useOverride: true, centerOverride: center, facingOverride: Vector2.right);

			// 탐색 버퍼는 효과 적용 중에 덮어써진다.
			_targets.Clear();
			_targets.AddRange(found);
			if (_targets.Count == 0)
			{
				return 0;
			}

			SkillEffectApplier.Apply(effect, _hero, EDT.Skill.None, _targets, 0, hasCenter: true, center: center, damageScale: scale);
			return _targets.Count;
		}
	}
}
