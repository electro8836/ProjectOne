using EDT;
using UnityEngine;
using ProjectOne.Items;
using ProjectOne.UserData;

namespace ProjectOne.Unit
{
	// 용병 계급 스탯을 Hero 에 적용하는 Aspect (계급 설계 2.2).
	//
	// 현재 계급 행의 옵션 2개(공격력 % · 최대 체력 %)를 건다. 행이 계급까지의 누적 값을 가지므로 행 하나만 본다.
	// 보유하면 붙는 상시 효과라 펫과 같은 Collection 단계다.
	public sealed class MercenaryAspect : IHeroAspect
	{
		const string Source = "Mercenary";

		public HeroAspectStage Stage => HeroAspectStage.Collection;

		public string SourceKey => Source;

		public void ApplyTo(Hero hero)
		{
			if (hero == null || hero.Stats == null)
			{
				return;
			}

			Table_MercenaryRank.Row row = Account.Instance.Mercenary.Row;
			if (row == null)
			{
				return;
			}

			applyStatOption(hero, row.ID, row.Opt1_ID, row.Opt1_Val);
			applyStatOption(hero, row.ID, row.Opt2_ID, row.Opt2_Val);
		}

		public void RemoveFrom(Hero hero)
		{
			if (hero == null || hero.Stats == null)
			{
				return;
			}

			hero.Stats.RemoveAllFromSource(Source);
		}

		// 계급 옵션은 Stat 타입만 허용한다.
		private void applyStatOption(Hero hero, int rank, Option option, float value)
		{
			if (option == Option.None || value == 0f)
			{
				return;
			}

			OptionCatalog.Entry entry;
			if (OptionCatalog.TryGet(option, out entry) == false)
			{
				Debug.LogWarning($"[MercenaryAspect] 정의되지 않은 옵션 — rank:{rank} option:{option}");
				return;
			}

			if (entry.type != OptionTypes.Stat)
			{
				Debug.LogError($"[MercenaryAspect] 계급 효과는 Stat 옵션만 가능합니다: {option} (type={entry.type})");
				return;
			}

			hero.Stats.AddModifier(entry.statDetail, value, Source);
		}
	}
}
