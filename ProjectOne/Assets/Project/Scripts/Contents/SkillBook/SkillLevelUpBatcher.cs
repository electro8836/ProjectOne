using System.Collections.Generic;
using ProjectOne.Network;
using ProjectOne.Shared;
using ProjectOne.Upgrade;
using ProjectOne.UserData;

namespace ProjectOne.SkillBooks
{
	// 공용 스킬 레벨업 묶음 전송 — 묶음·되돌림·환불 규칙은 GrowthBatcher 참고. 키는 CommonSkill ID 다.
	public sealed class SkillLevelUpBatcher : GrowthBatcher<SkillLevelUpBatcher>
	{
		private readonly List<UpgradeCost> _costs = new List<UpgradeCost>(1);

		private SkillLevelUpBatcher()
		{
		}

		protected override string LogTag
		{
			get { return "SkillLevelUpBatcher"; }
		}

		// 레벨업 1회를 즉시 적용하고 묶음에 쌓는다. 적용했으면 true.
		public bool TryLevelUp(int id)
		{
			SkillBook book = Account.Instance.Skills;
			if (NetworkManager.Instance.IsLoggedIn == false || book.GetLevelUpBlock(id) != SkillLevelUpBlock.None)
			{
				return false;
			}

			OwnedSkillDto owned = book.Find(id);

			int amount;
			SkillRules.TryGetLevelUpCost(owned.level, out amount);

			_costs.Clear();
			UpgradeCost cost;
			cost.currency = SkillRules.LevelUpCurrency;
			cost.amount = amount;
			cost.owned = 0;
			_costs.Add(cost);

			Apply((long)id, owned.level, _costs);
			return true;
		}

		protected override void SetLevel(long key, int level)
		{
			Account.Instance.Skills.SetLevel((int)key, level);
		}

		protected override void Send(long key, int fromLevel, int count)
		{
			SkillLevelUpRequest request = new SkillLevelUpRequest();
			request.skillId = (int)key;
			request.fromLevel = fromLevel;
			request.count = count;
			NetworkManager.Instance.RequestSkillLevelUp(request, onResponse);
		}

		private void onResponse(bool success, SkillGrowthResponse data, string error)
		{
			int serverLevel = (data != null && data.skill != null) ? data.skill.level : -1;
			OnSendResult(success, serverLevel, (data != null) ? data.spent : null, error);
		}
	}
}
