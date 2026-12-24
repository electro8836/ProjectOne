using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.Items;
using ProjectOne.Shared;
using ProjectOne.Talents;
using ProjectOne.UserData;

namespace ProjectOne.Unit
{
	// 특성 점수와 단계 효과를 Hero 에 적용하는 Aspect (특성 설계).
	//
	//   특성 점수                 TalentBook.AspectSource 로 스탯을 건다 — 전투력의 스탯 점수에 들어간다
	//   특성 단계                 스탯을 StepSource 로 건다. 전투력은 정액 점수로만 세므로 출처를 나눈다
	//   스탯으로 만들 수 없는 규칙   HeroTraits 가 맡는다
	public sealed class TalentAspect : IHeroAspect
	{
		// 특성 단계가 만든 스탯의 출처. Aspect 의 SourceKey 가 아니라 전투력 스탯 점수에서 빠진다.
		private const string StepSource = "TalentStep";

		public HeroAspectStage Stage => HeroAspectStage.Skill;

		public string SourceKey => TalentBook.AspectSource;

		public void ApplyTo(Hero hero)
		{
			if (hero == null || hero.Stats == null)
			{
				return;
			}

			TalentDto dto = Account.Instance.Talent.Dto;
			applyTraits(hero, dto);
			applySteps(hero, dto);
			hero.Traits.Set(dto);
		}

		public void RemoveFrom(Hero hero)
		{
			if (hero == null || hero.Stats == null)
			{
				return;
			}

			hero.Stats.RemoveAllFromSource(TalentBook.AspectSource);
			hero.Stats.RemoveAllFromSource(StepSource);
		}

		private void applyTraits(Hero hero, TalentDto dto)
		{
			for (int i = 0; i < dto.traits.Count; i++)
			{
				Table_TalentTrait.Row row = Table_TalentTrait.Get(dto.traits[i].id);
				if (row != null)
				{
					applyStat(hero, row.Opt_ID, TalentRules.GetTraitValue(row, dto.traits[i].point), TalentBook.AspectSource);
				}
			}
		}

		private void applySteps(Hero hero, TalentDto dto)
		{
			Dictionary<int, Table_TalentStep.Row>.Enumerator e = Table_TalentStep.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_TalentStep.Row step = e.Current.Value;
				if (step.Opt_ID != Option.None && TalentRules.IsStepActive(dto, step) == true)
				{
					applyStat(hero, step.Opt_ID, step.Opt_Val, StepSource);
				}
			}
		}

		private void applyStat(Hero hero, Option option, float value, string source)
		{
			OptionCatalog.Entry entry;
			if (OptionCatalog.TryGet(option, out entry) == false || entry.type != OptionTypes.Stat)
			{
				Debug.LogError($"[TalentAspect] 특성은 Stat 옵션만 가능합니다 — option:{option}");
				return;
			}

			hero.Stats.AddModifier(entry.statDetail, value, source);
		}
	}
}
