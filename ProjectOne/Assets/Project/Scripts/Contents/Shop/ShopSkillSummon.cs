using System;
using EDT;
using ProjectOne.Shared;
using ProjectOne.UserData;

namespace ProjectOne.Shop
{
	// 스킬 소환 버튼 3개(1회·10회·100회)의 횟수와 활성 상태 (상점 설계 6.2).
	//
	// 소환 카드의 버튼 표시와 Presenter 가 보내는 횟수가 같은 계산을 쓰도록 한 곳에 둔다.
	// 최종 판정은 서버(ShopBuy)가 같은 상한(ShopRules.SkillSummonBatchMax)으로 한다.
	public static class ShopSkillSummon
	{
		public const int ButtonCount = 3;

		// 버튼별 기본 횟수 — 보유량이 그 버튼의 구간에 들지 않을 때 표시한다.
		private static readonly int[] DefaultCounts = { 1, 10, ShopRules.SkillSummonBatchMax };

		// 보유 소환권으로 할 수 있는 소환 횟수(가격 1회분 기준).
		public static int GetOwnedCount(Table_ShopGoods.Row row)
		{
			EDT.Currency ticket;
			if (row == null || ShopRules.TryGetCurrencyPrice(row, out ticket) == false)
			{
				return 0;
			}

			return Account.Instance.Wallet.GetAmount(ticket) / row.Price;
		}

		// 버튼에 표시할 횟수 = 누르면 소환할 횟수.
		//   1회   항상 1
		//   10회  보유 2~10 이면 보유만큼, 그 밖에는 10
		//   100회 보유 11 이상이면 min(보유, 100), 그 밖에는 100
		public static int GetButtonCount(int buttonIndex, int owned)
		{
			if (buttonIndex == 1 && owned >= 2 && owned <= 10)
			{
				return owned;
			}

			if (buttonIndex == 2 && owned >= 11)
			{
				return Math.Min(owned, ShopRules.SkillSummonBatchMax);
			}

			return DefaultCounts[buttonIndex];
		}

		// 버튼 활성 — 1회 보유 1 이상, 10회 보유 2 이상, 100회 보유 11 이상.
		public static bool IsButtonEnabled(int buttonIndex, int owned)
		{
			switch (buttonIndex)
			{
				case 0:
					return owned >= 1;

				case 1:
					return owned >= 2;
			}

			return owned >= 11;
		}
	}
}
