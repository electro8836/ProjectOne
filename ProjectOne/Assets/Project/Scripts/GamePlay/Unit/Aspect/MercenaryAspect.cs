using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.Items;
using ProjectOne.Shared;
using ProjectOne.UserData;

namespace ProjectOne.Unit
{
	// 작위 스탯을 Hero 에 적용하는 Aspect (작위 설계 2.2).
	//
	// 작위 행은 그 작위에서 새로 오르는 스탯만 가진다 — 시작 작위부터 지금 작위까지 더해 건다.
	// 보유하면 붙는 상시 효과라 펫과 같은 Collection 단계다.
	public sealed class MercenaryAspect : IHeroAspect
	{
		const string Source = "Mercenary";

		private readonly List<KeyValuePair<Option, float>> _bonuses = new List<KeyValuePair<Option, float>>();

		public HeroAspectStage Stage => HeroAspectStage.Collection;

		public string SourceKey => Source;

		public void ApplyTo(Hero hero)
		{
			if (hero == null || hero.Stats == null)
			{
				return;
			}

			int rank = Account.Instance.Mercenary.Rank;
			MercenaryRules.CollectBonuses(rank, _bonuses);
			for (int i = 0; i < _bonuses.Count; i++)
			{
				applyStatOption(hero, rank, _bonuses[i].Key, _bonuses[i].Value);
			}
		}

		public void RemoveFrom(Hero hero)
		{
			if (hero == null || hero.Stats == null)
			{
				return;
			}

			hero.Stats.RemoveAllFromSource(Source);
		}

		// 작위 옵션은 Stat 타입만 허용한다.
		private void applyStatOption(Hero hero, int rank, Option option, float value)
		{
			OptionCatalog.Entry entry;
			if (OptionCatalog.TryGet(option, out entry) == false)
			{
				Debug.LogWarning($"[MercenaryAspect] 정의되지 않은 옵션 — rank:{rank} option:{option}");
				return;
			}

			if (entry.type != OptionTypes.Stat)
			{
				Debug.LogError($"[MercenaryAspect] 작위 효과는 Stat 옵션만 가능합니다: {option} (type={entry.type})");
				return;
			}

			hero.Stats.AddModifier(entry.statDetail, value, Source);
		}
	}
}
