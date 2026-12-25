using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Localizing;
using ProjectOne.Reward;

namespace ProjectOne.UI
{
	// 결과창에서 고른 것.
	public enum ChallengeResultChoice
	{
		Canceled = 0,	// 고르지 않고 닫힘 — 타이틀 복귀 등
		Leave,
		Again,		// 같은 단계를 다시
		Next,		// 다음 단계
		Resend		// 서버에 닿지 못한 클리어 정산을 다시 보낸다
	}

	// 도전 콘텐츠 결과창 표시 데이터. 문구는 팩토리에 모은다(WorldBossResultData 와 같은 관례).
	public struct ChallengeResultData
	{
		public string title;
		public string info;
		public string desc;
		public IReadOnlyList<GrantedReward> rewards;
		public string againText;
		public ChallengeResultChoice againChoice;
		public bool hasNext;

		public static ChallengeResultData ForClear(int elapsedMs, bool newRecord, IReadOnlyList<GrantedReward> rewards, bool hasNext)
		{
			ChallengeResultData data = new ChallengeResultData();
			data.title = Loc.Get(Localization.Challenge_ResultClear);
			data.info = Loc.Format((newRecord == true) ? Localization.Challenge_ResultTimeRecord : Localization.Challenge_ResultTime, ChallengePopup.FormatTime(elapsedMs));
			data.rewards = rewards;
			data.againText = Loc.Get(Localization.Challenge_Again);
			data.againChoice = ChallengeResultChoice.Again;
			data.hasNext = hasNext;
			return data;
		}

		public static ChallengeResultData ForTimeout()
		{
			return forFail(Localization.Challenge_ReasonTimeout);
		}

		public static ChallengeResultData ForDefeat()
		{
			return forFail(Localization.Challenge_ReasonDeath);
		}

		// 클리어했지만 정산이 서버에 닿지 못했다 — [다시 시도] 로 같은 판을 다시 보낸다.
		public static ChallengeResultData ForSettleFailed()
		{
			ChallengeResultData data = new ChallengeResultData();
			data.title = Loc.Get(Localization.Challenge_ResultClear);
			data.desc = Loc.Get(Localization.Challenge_SettleFailed);
			data.againText = Loc.Get(Localization.Challenge_Resend);
			data.againChoice = ChallengeResultChoice.Resend;
			return data;
		}

		private static ChallengeResultData forFail(Localization reason)
		{
			ChallengeResultData data = new ChallengeResultData();
			data.title = Loc.Get(Localization.Challenge_ResultFail);
			data.info = Loc.Get(reason);
			data.desc = Loc.Get(Localization.Challenge_FailDesc);
			data.againText = Loc.Get(Localization.Challenge_Retry);
			data.againChoice = ChallengeResultChoice.Again;
			return data;
		}
	}

	// 도전 콘텐츠 결과창(UIPrefab_ChallengeResultPopup, 도전콘텐츠 설계 5장). 레이아웃은 UIToolkit/Popups/Challenge/ChallengeResultPopup.uxml.
	// 클리어: 걸린 시간 · 새 기록 · 보상 + [나가기] · [다시 하기] · [다음 단계] / 실패: 이유 + [나가기] · [다시 도전]
	public sealed class ChallengeResultPopup : UIPopup<ChallengeResultData, ChallengeResultChoice>
	{
		[SerializeField] private ItemGradeColorTable _gradeColors;	// 등급 색상 SO

		private readonly ToolkitIconLoader _icons = new ToolkitIconLoader();
		private Label _title;
		private Label _info;
		private Label _desc;
		private ScrollView _grid;
		private Button _again;
		private Button _next;
		private ChallengeResultChoice _againChoice;

		protected override void OnBind(VisualElement root)
		{
			_title = root.Q<Label>("title");
			_info = root.Q<Label>("info");
			_desc = root.Q<Label>("desc");
			_grid = root.Q<ScrollView>("grid");
			_grid.AddManipulator(new ScrollDragManipulator(_grid));
			root.Q<Button>("exit").clicked += onExitClicked;
			_again = root.Q<Button>("again");
			_again.clicked += onAgainClicked;
			_next = root.Q<Button>("next");
			_next.clicked += onNextClicked;
		}

		public override bool OnBackPressed()
		{
			return PressButton("exit");
		}

		protected override void OnDestroy()
		{
			_icons.ReleaseAll();
			base.OnDestroy();
		}

		protected override void OnShow(ChallengeResultData data)
		{
			_title.text = data.title;
			setText(_info, data.info);
			setText(_desc, data.desc);
			_again.text = data.againText;
			_againChoice = data.againChoice;
			_next.style.display = (data.hasNext == true) ? DisplayStyle.Flex : DisplayStyle.None;

			int count = (data.rewards != null) ? data.rewards.Count : 0;
			_grid.style.display = (count > 0) ? DisplayStyle.Flex : DisplayStyle.None;
			for (int i = 0; i < count; i++)
			{
				addCell(data.rewards[i], destroyCancellationToken);
			}
		}

		private static void setText(Label label, string text)
		{
			label.text = text;
			label.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
		}

		private void addCell(GrantedReward reward, CancellationToken ct)
		{
			ItemCellView cell = new ItemCellView(_grid.contentContainer, _gradeColors, _icons);
			if (reward.type == RewardType.Currency)
			{
				cell.BindCurrencyAsync(reward.currency, reward.count, ct).Forget();
				return;
			}

			cell.BindItemAsync(Table_Item.Get(reward.itemId), reward.count, ct).Forget();
			cell.SetCountText(reward.count.ToString());	// 보상은 1개도 수량을 적는다
		}

		private void onExitClicked()
		{
			Close(ChallengeResultChoice.Leave);
		}

		private void onAgainClicked()
		{
			Close(_againChoice);
		}

		private void onNextClicked()
		{
			Close(ChallengeResultChoice.Next);
		}
	}
}
