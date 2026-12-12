using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.Items;
using ProjectOne.Shared;
using ProjectOne.Talents;
using ProjectOne.UserData;

namespace ProjectOne.Unit
{
	// 재능 노드를 Hero 에 적용하는 Aspect (재능 설계 9장).
	//
	//   수치 노드     TalentBook.AspectSource 로 스탯을 건다 — 전투력의 스탯 점수에 들어간다
	//   스킬 노드     스킬을 SkillSource 로 등록한다. 전투력은 노드의 정액 점수로만 세므로 출처를 나눈다
	//   조건형 노드   HeroTalent 가 맡는다
	//   각인 노드     첫 노드의 액티브를 등록하고, 나머지 규칙은 HeroEngrave · SkillResolver 가 맡는다
	public sealed class TalentAspect : IHeroAspect
	{
		// 스킬 노드가 만든 스탯·스킬의 출처. Aspect 의 SourceKey 가 아니라 전투력 스탯 점수에서 빠진다.
		private const string SkillSource = "TalentSkill";

		public HeroAspectStage Stage => HeroAspectStage.Skill;

		public string SourceKey => TalentBook.AspectSource;

		public void ApplyTo(Hero hero)
		{
			if (hero == null || hero.Stats == null)
			{
				return;
			}

			TalentDto dto = Account.Instance.Talent.Dto;

			// 각인 노드가 액티브와 공용 스킬 모듈의 수치를 바꾼다 — 스킬을 등록하기 전에 다시 모으게 한다.
			hero.SkillResolver.Invalidate();

			applyNodes(hero, dto.nodes);
			applyNodes(hero, dto.engraveNodes);

			// 멈추지 않는 발 — 공격 속도는 이동과 무관하게 늘 붙는다.
			Table_TalentNode.Row moveGuard = TalentRules.FindRule(dto, TalentRuleType.MoveGuard);
			if (moveGuard != null)
			{
				hero.Stats.AddModifier(StatDetail.StatDetail_AtkSpeed_Add, moveGuard.RuleVal_2, SkillSource);
			}

			hero.Talent.Set(dto);
			hero.Engrave.Set(dto);

			// 이미 등록된 평타·장비 스킬의 사거리·쿨타임도 다시 읽는다.
			if (hero.SkillContainer != null)
			{
				hero.SkillContainer.RefreshFromResolve();
			}
		}

		public void RemoveFrom(Hero hero)
		{
			if (hero == null || hero.Stats == null)
			{
				return;
			}

			hero.Talent.Clear();
			hero.Stats.RemoveAllFromSource(TalentBook.AspectSource);
			hero.Stats.RemoveAllFromSource(SkillSource);
			if (hero.SkillContainer != null)
			{
				hero.SkillContainer.RemoveAllFromSource(SkillSource);
			}
		}

		private void applyNodes(Hero hero, List<int> nodes)
		{
			for (int i = 0; i < nodes.Count; i++)
			{
				Table_TalentNode.Row row = Table_TalentNode.Get(nodes[i]);
				if (row == null)
				{
					continue;
				}

				if (row.NodeType == TalentNodeType.Stat)
				{
					applyStat(hero, row);
				}
				else if (row.SkillID != EDT.Skill.None && hero.SkillContainer != null)
				{
					hero.SkillContainer.Register(row.SkillID, SkillSource);
				}
			}
		}

		private void applyStat(Hero hero, Table_TalentNode.Row row)
		{
			OptionCatalog.Entry entry;
			if (OptionCatalog.TryGet(row.Opt_ID, out entry) == false || entry.type != OptionTypes.Stat)
			{
				Debug.LogError($"[TalentAspect] 수치 노드는 Stat 옵션만 가능합니다 — node:{row.ID} option:{row.Opt_ID}");
				return;
			}

			hero.Stats.AddModifier(entry.statDetail, row.Opt_Val, TalentBook.AspectSource);
		}
	}
}
