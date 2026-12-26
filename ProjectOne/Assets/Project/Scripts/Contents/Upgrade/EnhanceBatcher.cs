using System.Collections.Generic;
using ProjectOne.Items;
using ProjectOne.Network;
using ProjectOne.Shared;
using ProjectOne.UserData;

namespace ProjectOne.Upgrade
{
	// 장비 강화 묶음 전송 — 묶음·되돌림·환불 규칙은 GrowthBatcher 참고. 키는 장비 uid 다.
	public sealed class EnhanceBatcher : GrowthBatcher<EnhanceBatcher>
	{
		private readonly List<UpgradeCost> _costs = new List<UpgradeCost>(2);

		private EnhanceBatcher()
		{
		}

		protected override string LogTag
		{
			get { return "EnhanceBatcher"; }
		}

		// 강화 1회를 즉시 적용하고 묶음에 쌓는다. 적용했으면 true.
		public bool TryEnhance(EquipmentInstance instance)
		{
			if (NetworkManager.Instance.IsLoggedIn == false || EquipmentUpgrade.CanEnhance(instance) == false)
			{
				return false;
			}

			EquipmentUpgrade.GetEnhanceCost(instance, _costs);
			if (EquipmentUpgrade.IsAffordable(_costs) == false)
			{
				return false;
			}

			Apply(instance.uid, instance.level, _costs);
			return true;
		}

		protected override void SetLevel(long key, int level)
		{
			EquipmentInstance instance = Account.Instance.Inventory.GetEquipment(key);
			if (instance == null)
			{
				return;
			}

			instance.level = level;
			Account.Instance.Inventory.NotifyEquipmentChanged(instance.uid);
			Account.Instance.Loadout.ReapplyEquipped(instance.uid);
		}

		protected override void Send(GrowthStepsRequest request)
		{
			NetworkManager.Instance.RequestEquipmentEnhance(request, OnSendResult);
		}
	}
}
