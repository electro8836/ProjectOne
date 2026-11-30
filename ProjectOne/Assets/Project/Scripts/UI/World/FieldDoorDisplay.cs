using UnityEngine;
using EDT;
using ProjectOne.Field;
using ProjectOne.Reward;
using ProjectOne.Utils;

namespace ProjectOne.UI
{
	// 문 보상 표시의 내용 (월드진행 설계 3.4) — 문 위 월드 UI(FieldDoorRewardView)와 화면 가장자리 마커(HudDoorMarkers)가 같이 쓴다.
	public static class FieldDoorDisplay
	{
		private const string EliteIcon = "btn_icon_skull";
		private const string EventIcon = "btn_icon_chest_1";
		private const string BossIcon = "btn_icon_crown_1";

		private static readonly Color EliteColor = new Color32(196, 58, 70, 255);
		private static readonly Color EventColor = new Color32(214, 160, 30, 255);
		private static readonly Color BossColor = new Color32(150, 18, 40, 255);

		// 보상 하나의 아이콘 주소 · 수량 문구 · 등급 (테 색). 비어 있으면 아이콘·문구가 빈 문자열이다.
		public static void ResolveReward(GrantedReward reward, out string icon, out string count, out ItemGradeType grade)
		{
			grade = ItemGradeType.Normal;
			icon = string.Empty;
			count = string.Empty;

			if (reward.type == RewardType.Currency)
			{
				Table_Currency.Row row = Table_Currency.Get(reward.currency);
				icon = (row != null) ? row.Icon : string.Empty;
				count = NumberFormat.ToShort(reward.count);
			}
			else if (reward.type != RewardType.None)
			{
				Table_Item.Row row = Table_Item.Get(reward.itemId);
				icon = (row != null) ? row.Icon : string.Empty;
				count = "x" + reward.count.ToString();
				if (reward.equipment != null)
				{
					grade = reward.equipment.grade;
				}
				else if (row != null)
				{
					grade = row.Grade;
				}
			}
		}

		// 방 종류 표시 — 일반방은 표시가 없다(false).
		public static bool ResolveBadge(FieldRoomType roomType, out string icon, out Color color)
		{
			if (roomType == FieldRoomType.Elite)
			{
				icon = EliteIcon;
				color = EliteColor;
				return true;
			}

			if (roomType == FieldRoomType.Event)
			{
				icon = EventIcon;
				color = EventColor;
				return true;
			}

			if (roomType == FieldRoomType.Boss)
			{
				icon = BossIcon;
				color = BossColor;
				return true;
			}

			icon = string.Empty;
			color = Color.white;
			return false;
		}
	}
}
