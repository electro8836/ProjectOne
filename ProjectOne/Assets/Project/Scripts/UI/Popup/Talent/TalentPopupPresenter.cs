using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using EDT;
using ProjectOne.Event;
using ProjectOne.Shared;
using ProjectOne.Talents;
using ProjectOne.UserData;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 재능 화면 Presenter — 노드 상태 · 포인트 · 정보 카드를 TalentBook 에서 읽어 그리고, 활성화 · 각인 · 초기화를 넘긴다.
	public sealed class TalentPopupPresenter : Presenter<TalentPopup>
	{
		private TalentBoard _board = TalentBoard.Common;
		private int _selectedCommon;
		private int _selectedEngrave;
		private int _shownPoint = -1;

		// 각인 판을 보이는 중이고 각인이 잠겼다 — 행동 버튼은 눌러서 해금 조건을 보게 켜 둔다.
		private bool _engraveLocked;

		protected override void OnInitialize()
		{
			view.OnBoardSelected += onBoardSelected;
			view.OnNodeSelected += onNodeSelected;
			view.OnActionRequested += onActionRequested;
			view.OnResetRequested += onResetRequested;
			EventManager.Instance.Subscribe<TalentChangedEvent>(onTalentChanged);
			EventManager.Instance.Subscribe<CharacterExpChangeEvent>(onCharacterExpChanged);
		}

		protected override void OnDispose()
		{
			EventManager.Instance.Unsubscribe<TalentChangedEvent>(onTalentChanged);
			EventManager.Instance.Unsubscribe<CharacterExpChangeEvent>(onCharacterExpChanged);
			if (view != null)
			{
				view.OnBoardSelected -= onBoardSelected;
				view.OnNodeSelected -= onNodeSelected;
				view.OnActionRequested -= onActionRequested;
				view.OnResetRequested -= onResetRequested;
			}
		}

		public void Show()
		{
			view.SelectBoard(_board);
			refresh();
		}

		// ── 그리기 ────────────────────────────────────────────────────

		private void refresh()
		{
			TalentBook book = Account.Instance.Talent;
			bool engrave = _board == TalentBoard.Engrave;

			Dictionary<int, Table_TalentNode.Row>.Enumerator e = Table_TalentNode.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_TalentNode.Row row = e.Current.Value;
				if (row.Board == _board)
				{
					view.SetNodeState(_board, row.ID, getShownState(row));
				}
			}

			_shownPoint = getPoint();
			view.SetPoint((engrave == true) ? Loc.Get(Localization.Talent_EngravePoint) : Loc.Get(Localization.Talent_RemainPoint), _shownPoint);
			_engraveLocked = view.RefreshEngraveLock(engrave);
			view.SetNotice((TalentBook.IsLocked == true) ? Loc.Get(Localization.Talent_LockedNotice) : string.Empty);

			bool hasNodes = (engrave == true) ? book.Line != EngraveLine.None : book.Dto.nodes.Count > 0;
			view.SetResetEnabled(hasNodes == true && TalentBook.IsLocked == false);
			refreshCard();
		}

		private int getPoint()
		{
			TalentBook book = Account.Instance.Talent;
			return (_board == TalentBoard.Engrave) ? book.RemainEngravePoint : book.RemainPoint;
		}

		// 계열을 고르기 전에는 네 첫 노드가 고를 수 있는 상태로 보인다.
		private static TalentNodeState getShownState(Table_TalentNode.Row row)
		{
			return (canSelectLine(row) == true) ? TalentNodeState.Available : Account.Instance.Talent.GetState(row.ID);
		}

		private static bool canSelectLine(Table_TalentNode.Row row)
		{
			return row.NodeType == TalentNodeType.EngraveStart && Account.Instance.Talent.Line == EngraveLine.None;
		}

		private void refreshCard()
		{
			int selected = getSelected();
			view.SetSelectedNode(_board, selected);

			Table_TalentNode.Row row = Table_TalentNode.Get(selected);
			if (row == null)
			{
				view.HideCard();
				return;
			}

			bool editable = TalentBook.IsLocked == false;
			TalentNodeState state = getShownState(row);
			string cost = Loc.Format(Localization.Talent_Cost, row.Cost);
			string action;
			bool enabled = false;
			if (state == TalentNodeState.Active)
			{
				cost = Loc.Get(Localization.Talent_Active);
				action = string.Empty;
			}
			else if (canSelectLine(row) == true)
			{
				cost = string.Empty;
				action = Loc.Get(Localization.Talent_DoEngrave);
				enabled = editable;
			}
			else if (state == TalentNodeState.Available)
			{
				action = Loc.Get(Localization.Common_Activate);
				enabled = editable;
			}
			else if (state == TalentNodeState.Excluded)
			{
				action = Loc.Get(Localization.Talent_Excluded);
			}
			else
			{
				action = (getPoint() < row.Cost) ? Loc.Get(Localization.Talent_NotEnoughPoint) : Loc.Get(Localization.Common_LockedState);
			}

			view.ShowCard(row, getSub(row), getDesc(row), cost);
			view.SetAction(action, enabled == true || _engraveLocked == true);
		}

		// 카드 이름 옆 — 재능은 보드, 각인은 계열과 단계(시작 · 1 · 2 · 완성).
		private static string getSub(Table_TalentNode.Row row)
		{
			if (row.Board == TalentBoard.Engrave)
			{
				return getLineName(row.Line) + " · " + getStepName(row);
			}

			switch (row.Direction)
			{
				case TalentDirection.Attack:
					return Loc.Get(Localization.Talent_Attack);
				case TalentDirection.Defense:
					return Loc.Get(Localization.Talent_Defense);
				case TalentDirection.Utility:
					return Loc.Get(Localization.Talent_Utility);
				default:
					return string.Empty;
			}
		}

		// 각인 한 줄 트리에서 몇 번째인가 — 시작에서 선행을 따라 센다.
		private static string getStepName(Table_TalentNode.Row row)
		{
			int step = 0;
			Table_TalentNode.Row cursor = row;
			while (cursor != null && cursor.PrevNodeIDs != null && cursor.PrevNodeIDs.Length > 0)
			{
				step++;
				cursor = Table_TalentNode.Get(cursor.PrevNodeIDs[0]);
			}

			switch (step)
			{
				case 0:
					return Loc.Get(Localization.Talent_EngraveStart);
				case 1:
					return Loc.Get(Localization.Talent_EngraveStep1);
				case 2:
					return Loc.Get(Localization.Talent_EngraveStep2);
				default:
					return Loc.Get(Localization.Talent_EngraveFinal);
			}
		}

		private static string getLineName(EngraveLine line)
		{
			switch (line)
			{
				case EngraveLine.Champion:
					return Loc.Get(Localization.Engrave_Champion);
				case EngraveLine.Sage:
					return Loc.Get(Localization.Engrave_Sage);
				case EngraveLine.Tyrant:
					return Loc.Get(Localization.Engrave_Tyrant);
				case EngraveLine.Overlord:
					return Loc.Get(Localization.Engrave_Overlord);
				default:
					return string.Empty;
			}
		}

		private static string getDesc(Table_TalentNode.Row row)
		{
			if (row.NodeType == TalentNodeType.Start)
			{
				return Loc.Get(Localization.Talent_StartDesc);
			}

			StatDetail detail;
			if (row.NodeType != TalentNodeType.Stat || StatOptionText.TryGetStatDetail(row.Opt_ID, out detail) == false)
			{
				return Loc.Get(row.Desc);
			}

			// 이동 속도는 비율이 아니라 속도값에 그대로 더해진다.
			if (detail == StatDetail.StatDetail_MoveSpeed_Add)
			{
				return Loc.Format(Localization.Talent_MoveSpeed, row.Opt_Val.ToString("0.##"));
			}

			return StatOptionText.FormatStat(detail, row.Opt_Val, true);
		}

		// ── 입력 ──────────────────────────────────────────────────────

		private int getSelected()
		{
			return (_board == TalentBoard.Engrave) ? _selectedEngrave : _selectedCommon;
		}

		private void onBoardSelected(TalentBoard board)
		{
			if (board == _board)
			{
				return;
			}

			_board = board;
			view.SelectBoard(board);
			refresh();
		}

		private void onNodeSelected(int nodeId)
		{
			if (_board == TalentBoard.Engrave)
			{
				_selectedEngrave = nodeId;
			}
			else
			{
				_selectedCommon = nodeId;
			}

			refreshCard();
		}

		// 성공하면 TalentChangedEvent 가 다시 그린다.
		private void onActionRequested()
		{
			if (_board == TalentBoard.Engrave && ContentLock.CheckOrNotify(UnlockContent.Engrave) == false)
			{
				return;
			}

			Table_TalentNode.Row row = Table_TalentNode.Get(getSelected());
			if (row == null)
			{
				return;
			}

			if (canSelectLine(row) == true)
			{
				Account.Instance.Talent.TrySelectLine(row.Line);
			}
			else
			{
				Account.Instance.Talent.TryActivate(row.ID);
			}
		}

		private void onResetRequested()
		{
			resetAsync(view.GetDestroyToken()).Forget();
		}

		private async UniTask resetAsync(CancellationToken ct)
		{
			bool engrave = _board == TalentBoard.Engrave;
			CommonPopupData data;
			data.title = (engrave == true) ? Loc.Get(Localization.Talent_ResetEngraveTitle) : Loc.Get(Localization.Talent_ResetTitle);
			data.desc = (engrave == true)
				? Loc.Get(Localization.Talent_ResetEngraveDesc)
				: Loc.Get(Localization.Talent_ResetDesc);
			data.button1Text = Loc.Get(Localization.Common_Cancel);
			data.button2Text = Loc.Get(Localization.Common_ResetAll);
			data.isDanger = true;

			(bool cancelled, CommonPopupResult result) = await UIManager.Instance.ShowCommonPopupAsync(data, ct).SuppressCancellationThrow();
			if (cancelled == true || result != CommonPopupResult.Button2)
			{
				return;
			}

			if (engrave == true)
			{
				Account.Instance.Talent.TryResetEngrave();
			}
			else
			{
				Account.Instance.Talent.TryResetCommon();
			}
		}

		private void onTalentChanged(TalentChangedEvent e)
		{
			refresh();
		}

		// 사냥 중 레벨이 올라 포인트가 늘었을 때만 다시 그린다.
		private void onCharacterExpChanged(CharacterExpChangeEvent e)
		{
			if (getPoint() != _shownPoint)
			{
				refresh();
			}
		}
	}
}
