using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.CodexBooks;
using ProjectOne.Items;
using ProjectOne.Shared;
using ProjectOne.UserData;

namespace ProjectOne.Unit
{
	// 도감 완성 보너스를 Hero 에 적용하는 Aspect (도감 설계 5.2).
	//
	// 받은 완성 보너스(CodexCompletion)의 옵션을 건다 — 완성만 하고 받지 않은 보너스는 들어가지 않는다.
	// 보유하면 붙는 상시 효과라 펫 · 용병 계급과 같은 Collection 단계다.
	public sealed class CodexAspect : IHeroAspect
	{
		private readonly List<Table_CodexCompletion.Row> _rows = new List<Table_CodexCompletion.Row>();

		public HeroAspectStage Stage => HeroAspectStage.Collection;

		public string SourceKey => CodexBook.AspectSource;

		public void ApplyTo(Hero hero)
		{
			if (hero == null || hero.Stats == null)
			{
				return;
			}

			_rows.Clear();
			CodexRules.CollectClaimedBonuses(Account.Instance.Codex.Dto, _rows);
			for (int i = 0; i < _rows.Count; i++)
			{
				applyStatOption(hero, _rows[i].ID, _rows[i].Opt1_ID, _rows[i].Opt1_Val);
				applyStatOption(hero, _rows[i].ID, _rows[i].Opt2_ID, _rows[i].Opt2_Val);
			}
		}

		public void RemoveFrom(Hero hero)
		{
			if (hero == null || hero.Stats == null)
			{
				return;
			}

			hero.Stats.RemoveAllFromSource(CodexBook.AspectSource);
		}

		// 완성 보너스는 Stat 옵션만 허용한다.
		private void applyStatOption(Hero hero, int completionId, Option option, float value)
		{
			if (option == Option.None || value == 0f)
			{
				return;
			}

			OptionCatalog.Entry entry;
			if (OptionCatalog.TryGet(option, out entry) == false)
			{
				Debug.LogWarning($"[CodexAspect] 정의되지 않은 옵션 — completion:{completionId} option:{option}");
				return;
			}

			if (entry.type != OptionTypes.Stat)
			{
				Debug.LogError($"[CodexAspect] 완성 보너스는 Stat 옵션만 가능합니다: {option} (type={entry.type})");
				return;
			}

			hero.Stats.AddModifier(entry.statDetail, value, CodexBook.AspectSource);
		}
	}
}
