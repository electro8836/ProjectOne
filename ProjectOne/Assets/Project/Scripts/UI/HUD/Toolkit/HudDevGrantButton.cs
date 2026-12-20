using UnityEngine;
using UnityEngine.UIElements;
using ProjectOne.Items;
using ProjectOne.Network;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.UserData;

namespace ProjectOne.UI
{
	// [임시] 테스트용 치트 버튼 — 정식 전환 시 버튼·이 클래스·서버 DevGrantAllEquipment 를 함께 삭제.
	// 누르면 서버가 모든 장비를 최대 등급·최대 강화·최대 품질로 지급하고, 받은 UID 그대로 인벤토리에 넣는다.
	// 에디터·개발 빌드에서만 보인다.
	public sealed class HudDevGrantButton
	{
		private readonly Button _button;

		public HudDevGrantButton(VisualElement root)
		{
			_button = root.Q<Button>("dev-grant-equipment");
			if (Debug.isDebugBuild == false)
			{
				_button.style.display = DisplayStyle.None;
				return;
			}

			_button.clicked += onClicked;
		}

		public void Dispose()
		{
			_button.clicked -= onClicked;
		}

		private void onClicked()
		{
			NetworkManager.Instance.RequestDevGrantAllEquipment(onResponse);
		}

		private static void onResponse(bool success, DevGrantAllEquipmentResponse data, string error)
		{
			if (success == false || data == null || data.equipments == null)
			{
				Debug.LogWarning("[HudDevGrantButton] 장비 지급 실패: " + error);
				return;
			}

			for (int i = 0; i < data.equipments.Length; i++)
			{
				EquipmentInstanceDto dto = data.equipments[i];
				EquipmentInstance instance = RewardGranter.CreateServerEquipment(dto);
				if (instance == null)
				{
					continue;
				}

				instance.level = dto.level;
				instance.locked = dto.locked;
				Account.Instance.Inventory.AddEquipment(instance);
			}

			Debug.Log("[HudDevGrantButton] 풀강 장비 지급 — " + data.equipments.Length + "개");
		}
	}
}
