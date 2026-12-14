using EDT;
using ProjectOne.Localizing;
using ProjectOne.Reward;

namespace ProjectOne.UI
{
	// 대박 보상 알림 문구 — "대박! 보호석 x2 획득". 화면 알림과 방치 모드가 같이 쓴다.
	public static class JackpotText
	{
		public static string Format(GrantedReward reward)
		{
			string name = getName(reward);
			if (reward.count > 1)
			{
				name += " x" + reward.count.ToString("N0");
			}

			return Loc.Format(Localization.Log_Jackpot, name);
		}

		private static string getName(GrantedReward reward)
		{
			if (reward.type == RewardType.Currency)
			{
				Table_Currency.Row currency = Table_Currency.Get(reward.currency);
				return (currency != null) ? Loc.Get(currency.Name) : string.Empty;
			}

			Table_Item.Row item = Table_Item.Get(reward.itemId);
			return (item != null) ? Loc.Get(item.Name) : string.Empty;
		}
	}
}
