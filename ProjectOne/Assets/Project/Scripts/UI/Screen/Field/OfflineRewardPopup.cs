using UnityEngine.UIElements;
using EDT;
using ProjectOne.Localizing;
using ProjectOne.Shared;

namespace ProjectOne.UI
{
	// 오프라인 보상 팝업 (UIPrefab_OfflineRewardPopup, 오프라인보상 설계 5장). 레이아웃은 UIToolkit/Popups/Offline/OfflineRewardPopup.uxml.
	// OfflineRewardFlow 가 ShowPopupAsync 로 열고, [받기] 면 true, 닫으면 false 를 돌려받는다.
	//
	//   시간   : 누적 시간 / 최대 시간. 최대면 "가득 참" 칩과 금색
	//   사냥터 : 지역 · 방 이름
	//   보상   : 처치 · 경험치 · 골드 · 바인딩 보상 횟수(0 이면 줄을 숨긴다)
	public class OfflineRewardPopup : UIPopup<OfflineReward, bool>
	{
		private VisualElement _popup;
		private Label _time;
		private Label _place;
		private Label _kills;
		private Label _exp;
		private Label _gold;
		private VisualElement _boundRow;
		private Label _bound;

		protected override void OnBind(VisualElement root)
		{
			_popup = root.Q("popup");
			_time = root.Q<Label>("time");
			_place = root.Q<Label>("place");
			_kills = root.Q<Label>("kills");
			_exp = root.Q<Label>("exp");
			_gold = root.Q<Label>("gold");
			_boundRow = root.Q("bound-row");
			_bound = root.Q<Label>("bound");

			root.Q<Button>("claim").clicked += onClaimClicked;
			root.Q<Button>("close").clicked += onCloseClicked;
		}

		protected override void OnShow(OfflineReward reward)
		{
			_time.text = Loc.Format(Localization.Offline_Time, formatTime(reward.seconds), formatTime(OfflineRules.MaxSeconds));
			_popup.EnableInClassList("offline--full", reward.seconds >= OfflineRules.MaxSeconds);

			Table_FieldRoom.Row room = Table_FieldRoom.Get(reward.roomId);
			Table_Field.Row field = (room != null) ? Table_Field.Get(room.FieldID) : null;
			_place.text = (room != null && field != null) ? Loc.Format(Localization.Offline_Place, Loc.Get(field.Name), Loc.Get(room.Name)) : string.Empty;

			_kills.text = reward.kills.ToString("N0");
			_exp.text = reward.exp.ToString("N0");
			_gold.text = reward.gold.ToString("N0");

			_boundRow.style.display = (reward.boundCount > 0) ? DisplayStyle.Flex : DisplayStyle.None;
			_bound.text = Loc.Format(Localization.Offline_Count, reward.boundCount);
		}

		// 바깥 취소(씬 전환 · 타이틀 복귀)로 닫히면 받지 않는다 — 받지 않은 시간은 서버에 남는다.
		protected override bool CancelledResult
		{
			get { return false; }
		}

		private void onClaimClicked()
		{
			Close(true);
		}

		private void onCloseClicked()
		{
			Close(false);
		}

		// "5시간 12분" — 분 단위까지. 1시간 미만이면 분만, 분이 0 이면 시간만.
		private static string formatTime(int seconds)
		{
			int hour = seconds / 3600;
			int minute = (seconds % 3600) / 60;
			if (hour > 0 && minute == 0)
			{
				return Loc.Format(Localization.Time_Hour, hour);
			}

			if (hour > 0)
			{
				return Loc.Format(Localization.Time_HourMinute, hour, minute);
			}

			return Loc.Format(Localization.Time_Minute, minute);
		}
	}
}
