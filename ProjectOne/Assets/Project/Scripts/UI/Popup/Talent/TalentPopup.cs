using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Network;
using ProjectOne.Shared;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 재능 화면(UIPrefab_TalentPopup, UI Toolkit). 레이아웃은 UIToolkit/Popups/Talent/TalentPopup.uxml.
	// 화면 전체가 보드이고 위에 [공용 보드 | 각인], 아래에 고른 노드 정보가 뜬다. 네비게이션 바까지 덮는다.
	// 닫을 때 바뀐 내용을 서버에 한 번 저장한다.
	public class TalentPopup : ToolkitScreen, IView
	{
		// 보드 좌표 한 칸의 크기(px)
		private const float CommonUnit = 82f;
		private const float EngraveUnit = 144f;

		private readonly TalentPopupPresenter _presenter = new TalentPopupPresenter();
		private readonly ToolkitIconLoader _icons = new ToolkitIconLoader();

		private TalentBoardView _commonBoard;
		private TalentBoardView _engraveBoard;
		private Button _commonTab;
		private Button _engraveTab;
		private Label _pointTitle;
		private Label _pointValue;
		private Label _notice;
		private Button _reset;
		private VisualElement _card;
		private VisualElement _cardFrame;
		private VisualElement _cardIcon;
		private Label _cardName;
		private Label _cardSub;
		private Label _cardDesc;
		private Label _cardCost;
		private Button _action;
		private PreviewLock _engraveLock;
		private UniTaskCompletionSource _tcs;

		public event Action<TalentBoard> OnBoardSelected;
		public event Action<int> OnNodeSelected;
		public event Action OnActionRequested;
		public event Action OnResetRequested;

		protected override void OnBind(VisualElement root)
		{
			_commonTab = root.Q<Button>("tab-common");
			_engraveTab = root.Q<Button>("tab-engrave");
			_pointTitle = root.Q<Label>("point-title");
			_pointValue = root.Q<Label>("point-value");
			_notice = root.Q<Label>("notice");
			_reset = root.Q<Button>("reset");
			_card = root.Q("card");
			_cardFrame = root.Q("card-frame");
			_cardIcon = root.Q("card-icon");
			_cardName = root.Q<Label>("card-name");
			_cardSub = root.Q<Label>("card-sub");
			_cardDesc = root.Q<Label>("card-desc");
			_cardCost = root.Q<Label>("card-cost");
			_action = root.Q<Button>("action");

			// 각인 해금 전에도 각인 판을 미리 본다 — 각인 판에서만 카드 위에 해금 조건 띠, 행동 버튼은 잠금 표시.
			_engraveLock = new PreviewLock(UnlockContent.Engrave, _card.parent, _card.parent.IndexOf(_card));
			_engraveLock.AddTarget(_action);

			root.Q("stars").generateVisualContent += TalentBoardView.DrawStars;

			CancellationToken ct = GetDestroyToken();
			_commonBoard = new TalentBoardView(root.Q("board-common"), TalentBoard.Common, CommonUnit, _icons, ct);
			_engraveBoard = new TalentBoardView(root.Q("board-engrave"), TalentBoard.Engrave, EngraveUnit, _icons, ct);
			_commonBoard.OnNodeTapped += onNodeTapped;
			_engraveBoard.OnNodeTapped += onNodeTapped;

			_commonTab.clicked += onCommonTabClicked;
			_engraveTab.clicked += onEngraveTabClicked;
			_reset.clicked += onResetClicked;
			_action.clicked += onActionClicked;
			root.Q<Button>("center").clicked += onCenterClicked;
			root.Q<Button>("close").clicked += Close;

			_presenter.Initialize(this);
		}

		protected override void OnDestroy()
		{
			if (IsBound == true)
			{
				_presenter.Dispose();
			}

			_icons.ReleaseAll();
			base.OnDestroy();
		}

		public CancellationToken GetDestroyToken()
		{
			return this.GetCancellationTokenOnDestroy();
		}

		public async UniTask ShowAsync(CancellationToken ct)
		{
			_presenter.Show();
			PlayPopupOpen();

			_tcs = new UniTaskCompletionSource();
			await _tcs.Task.AttachExternalCancellation(ct).SuppressCancellationThrow();

			NetworkManager.Instance.FlushTalentIfDirty();
		}

		public void Close()
		{
			if (_tcs != null)
			{
				_tcs.TrySetResult();
			}
		}

		// ── 그리기 (Presenter 가 부른다) ─────────────────────────────────

		public void SelectBoard(TalentBoard board)
		{
			bool common = board == TalentBoard.Common;
			_commonTab.EnableInClassList("talent-toggle__item--on", common);
			_engraveTab.EnableInClassList("talent-toggle__item--on", common == false);
			_commonBoard.SetVisible(common);
			_engraveBoard.SetVisible(common == false);
		}

		// 각인 판을 보이는 중이고 각인이 잠겼으면 잠금 표시를 걸고 true.
		public bool RefreshEngraveLock(bool engraveBoard)
		{
			_engraveLock.SetApplied(engraveBoard);
			return _engraveLock.Refresh() == true && engraveBoard == true;
		}

		public void SetPoint(string title, int point)
		{
			_pointTitle.text = title;
			_pointValue.text = point.ToString("N0");
		}

		// 빈 문자열이면 숨긴다.
		public void SetNotice(string text)
		{
			_notice.text = text;
			setShown(_notice, string.IsNullOrEmpty(text) == false);
		}

		public void SetResetEnabled(bool enabled)
		{
			_reset.SetEnabled(enabled);
		}

		public void SetNodeState(TalentBoard board, int nodeId, TalentNodeState state)
		{
			getBoard(board).SetState(nodeId, state);
		}

		public void SetSelectedNode(TalentBoard board, int nodeId)
		{
			getBoard(board).SetSelected(nodeId);
		}

		public void HideCard()
		{
			setShown(_card, false);
		}

		public void ShowCard(Table_TalentNode.Row row, string sub, string desc, string cost)
		{
			setShown(_card, true);
			_cardName.text = Loc.Get(row.Name);
			_cardSub.text = sub;
			_cardDesc.text = desc;
			_cardCost.text = cost;

			Color color = TalentBoardView.GetNodeColor(row);
			_cardFrame.style.borderLeftColor = color;
			_cardFrame.style.borderRightColor = color;
			_cardFrame.style.borderTopColor = color;
			_cardFrame.style.borderBottomColor = color;
			_icons.SetAsync(_cardIcon, row.Icon, GetDestroyToken()).Forget();
		}

		// 빈 문자열이면 버튼을 감춘다.
		public void SetAction(string text, bool enabled)
		{
			_action.text = text;
			setShown(_action, string.IsNullOrEmpty(text) == false);
			_action.EnableInClassList("btn--gold", enabled);
			_action.SetEnabled(enabled);
		}

		private static void setShown(VisualElement element, bool shown)
		{
			element.style.display = (shown == true) ? DisplayStyle.Flex : DisplayStyle.None;
		}

		private TalentBoardView getBoard(TalentBoard board)
		{
			return (board == TalentBoard.Common) ? _commonBoard : _engraveBoard;
		}

		// ── 입력 ──────────────────────────────────────────────────────

		private void onNodeTapped(int nodeId)
		{
			if (OnNodeSelected != null) { OnNodeSelected.Invoke(nodeId); }
		}

		private void onCommonTabClicked()
		{
			if (OnBoardSelected != null) { OnBoardSelected.Invoke(TalentBoard.Common); }
		}

		private void onEngraveTabClicked()
		{
			if (OnBoardSelected != null) { OnBoardSelected.Invoke(TalentBoard.Engrave); }
		}

		private void onCenterClicked()
		{
			_commonBoard.ResetView();
			_engraveBoard.ResetView();
		}

		private void onResetClicked()
		{
			if (OnResetRequested != null) { OnResetRequested.Invoke(); }
		}

		private void onActionClicked()
		{
			if (OnActionRequested != null) { OnActionRequested.Invoke(); }
		}
	}
}
