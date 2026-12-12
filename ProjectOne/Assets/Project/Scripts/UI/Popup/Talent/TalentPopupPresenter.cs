using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using EDT;
using ProjectOne.Event;
using ProjectOne.Shared;
using ProjectOne.Talents;
using ProjectOne.UserData;

namespace ProjectOne.UI
{
	// 재능 화면 Presenter — 노드 상태 · 포인트 · 정보 카드를 TalentBook 에서 읽어 그리고, 활성화 · 각인 · 초기화를 넘긴다.
	public sealed class TalentPopupPresenter : Presenter<TalentPopup>
	{
		private TalentBoard _board = TalentBoard.Common;
		private int _selectedCommon;
		private int _selectedEngrave;
		private int _shownPoint = -1;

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
			view.SetPoint((engrave == true) ? "각인 포인트" : "남은 포인트", _shownPoint);
			view.SetEngraveTabLocked(ContentLock.IsUnlocked(UnlockContent.Engrave) == false);
			view.SetNotice((TalentBook.IsLocked == true) ? "도전 중에는 재능을 바꿀 수 없습니다" : string.Empty);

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
			return row.NodeType == TalentNodeType.EngraveMain && Account.Instance.Talent.Line == EngraveLine.None;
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
			string cost = "필요 " + row.Cost;
			string action;
			bool enabled = false;
			if (state == TalentNodeState.Active)
			{
				cost = "활성";
				action = string.Empty;
			}
			else if (canSelectLine(row) == true)
			{
				cost = string.Empty;
				action = "각인하기";
				enabled = editable;
			}
			else if (state == TalentNodeState.Available)
			{
				action = "활성화";
				enabled = editable;
			}
			else if (state == TalentNodeState.Excluded)
			{
				action = "선택 불가";
			}
			else
			{
				action = (getPoint() < row.Cost) ? "포인트 부족" : "잠김";
			}

			view.ShowCard(row, getSub(row), getDesc(row), cost);
			view.SetAction(action, enabled);
		}

		// 카드 이름 옆 — 공용은 방향, 각인은 계열과 단.
		private static string getSub(Table_TalentNode.Row row)
		{
			if (row.Board == TalentBoard.Engrave)
			{
				string step = (row.NodeType == TalentNodeType.EngraveMain) ? "액티브" : ((row.ExclusiveGroup != 0) ? "1단" : "2단");
				return getLineName(row.Line) + " · " + step;
			}

			switch (row.Direction)
			{
				case TalentDirection.Destruction:
					return "파괴";
				case TalentDirection.Fortitude:
					return "강인";
				case TalentDirection.Gale:
					return "질풍";
				case TalentDirection.Harvest:
					return "수확";
				default:
					return string.Empty;
			}
		}

		private static string getLineName(EngraveLine line)
		{
			switch (line)
			{
				case EngraveLine.Champion:
					return "투신";
				case EngraveLine.Sage:
					return "현자";
				case EngraveLine.Shadow:
					return "그림자";
				case EngraveLine.Overlord:
					return "패왕";
				default:
					return string.Empty;
			}
		}

		private static string getDesc(Table_TalentNode.Row row)
		{
			if (row.NodeType == TalentNodeType.Start)
			{
				return "여기서 네 방향으로 뻗어 나간다.";
			}

			StatDetail detail;
			if (row.NodeType != TalentNodeType.Stat || StatOptionText.TryGetStatDetail(row.Opt_ID, out detail) == false)
			{
				return row.Desc;
			}

			// 이동 속도는 비율이 아니라 속도값에 그대로 더해진다.
			if (detail == StatDetail.StatDetail_MoveSpeed_Add)
			{
				return "이동 속도 +" + row.Opt_Val.ToString("0.##");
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
			if (board == _board || (board == TalentBoard.Engrave && ContentLock.CheckOrNotify(UnlockContent.Engrave) == false))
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
			data.title = (engrave == true) ? "각인 초기화" : "재능 초기화";
			data.desc = (engrave == true)
				? "각인을 모두 풀고 계열을 다시 고릅니다.\n비용은 들지 않습니다."
				: "공용 보드의 노드를 모두 풀고\n포인트를 전부 돌려받습니다.\n비용은 들지 않습니다.";
			data.button1Text = "취소";
			data.button2Text = "초기화";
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
