using System.Collections.Generic;
using ProjectOne.Network;
using ProjectOne.Shared;
using ProjectOne.Upgrade;
using ProjectOne.UserData;

namespace ProjectOne.RuneBooks
{
	// 룬 강화 묶음 전송 — 묶음·되돌림·환불 규칙은 GrowthBatcher 참고. 키는 Rune ID 다.
	public sealed class RuneLevelUpBatcher : GrowthBatcher<RuneLevelUpBatcher>
	{
		private readonly List<UpgradeCost> _costs = new List<UpgradeCost>(1);

		private RuneLevelUpBatcher()
		{
		}

		protected override string LogTag
		{
			get { return "RuneLevelUpBatcher"; }
		}

		// 강화 1회를 즉시 적용하고 묶음에 쌓는다. 적용했으면 true.
		public bool TryLevelUp(int id)
		{
			RuneBook book = Account.Instance.Runes;
			if (NetworkManager.Instance.IsLoggedIn == false || book.GetLevelUpBlock(id) != RuneLevelUpBlock.None)
			{
				return false;
			}

			OwnedRuneDto owned = book.Find(id);

			int amount;
			RuneRules.TryGetLevelUpCost(owned.level, out amount);

			_costs.Clear();
			UpgradeCost cost;
			cost.currency = RuneRules.LevelUpCurrency;
			cost.amount = amount;
			cost.owned = 0;
			_costs.Add(cost);

			Apply((long)id, owned.level, _costs);
			return true;
		}

		protected override void SetLevel(long key, int level)
		{
			Account.Instance.Runes.SetLevel((int)key, level);
		}

		protected override void Send(long key, int fromLevel, int count)
		{
			RuneLevelUpRequest request = new RuneLevelUpRequest();
			request.runeId = (int)key;
			request.fromLevel = fromLevel;
			request.count = count;
			NetworkManager.Instance.RequestRuneLevelUp(request, onResponse);
		}

		private void onResponse(bool success, RuneGrowthResponse data, string error)
		{
			int serverLevel = (data != null && data.rune != null) ? data.rune.level : -1;
			OnSendResult(success, serverLevel, (data != null) ? data.spent : null, error);
		}
	}
}
