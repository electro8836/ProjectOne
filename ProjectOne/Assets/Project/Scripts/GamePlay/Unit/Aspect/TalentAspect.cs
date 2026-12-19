using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.Items;
using ProjectOne.Shared;
using ProjectOne.Talents;
using ProjectOne.UserData;

namespace ProjectOne.Unit
{
	// 재능 노드를 Hero 에 적용하는 Aspect (재능 설계 7장).
	//
	//   스탯 노드 · 각인 시작 노드   TalentBook.AspectSource 로 스탯을 건다 — 전투력의 스탯 점수에 들어간다
	//   핵심 노드 · 각인 1 · 2 · 완성   스탯과 스킬을 SkillSource 로 건다. 전투력은 노드의 정액 점수로만 세므로 출처를 나눈다
	//   스킬로 만들 수 없는 규칙        HeroEngrave 가 맡는다
	public sealed class TalentAspect : IHeroAspect
	{
		// 핵심 · 각인 노드가 만든 스탯·스킬의 출처. Aspect 의 SourceKey 가 아니라 전투력 스탯 점수에서 빠진다.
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
			applyNodes(hero, dto.nodes);
			applyNodes(hero, dto.engraveNodes);
			hero.Engrave.Set(dto);
		}

		public void RemoveFrom(Hero hero)
		{
			if (hero == null || hero.Stats == null)
			{
				return;
			}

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

				bool statScore = row.NodeType == TalentNodeType.Stat || row.NodeType == TalentNodeType.EngraveStart;
				string source = (statScore == true) ? TalentBook.AspectSource : SkillSource;
				if (row.Opt_ID != Option.None)
				{
					applyStat(hero, row, source);
				}

				if (row.SkillID != EDT.Skill.None && hero.SkillContainer != null)
				{
					hero.SkillContainer.Register(row.SkillID, SkillSource);
				}
			}
		}

		private void applyStat(Hero hero, Table_TalentNode.Row row, string source)
		{
			OptionCatalog.Entry entry;
			if (OptionCatalog.TryGet(row.Opt_ID, out entry) == false || entry.type != OptionTypes.Stat)
			{
				Debug.LogError($"[TalentAspect] 재능 노드는 Stat 옵션만 가능합니다 — node:{row.ID} option:{row.Opt_ID}");
				return;
			}

			hero.Stats.AddModifier(entry.statDetail, row.Opt_Val, source);
		}
	}
}
