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
	// 특성 화면 Presenter — 특성 줄 · 각인 노드 · 포인트 · 정보 카드를 TalentBook 에서 읽어 그리고, 점수 넣기 · 각인 · 초기화를 넘긴다.
	public sealed class TalentPopupPresenter : Presenter<TalentPopup>
	{
		// 각인 탭을 보고 있는가. 아니면 특성 탭이다.
		private bool _engrave;
		private int _selectedNode;
		private int _shownLevel = -1;
		private int _shownPoint = -1;

		// 각인 판을 보이는 중이고 각인이 잠겼다 — 행동 버튼은 눌러서 해금 조건을 보게 켜 둔다.
		private bool _engraveLocked;

		protected override void OnInitialize()
		{
			view.OnTabSelected += onTabSelected;
			view.OnTraitAddRequested += onTraitAddRequested;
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
				view.OnTabSelected -= onTabSelected;
				view.OnTraitAddRequested -= onTraitAddRequested;
				view.OnNodeSelected -= onNodeSelected;
				view.OnActionRequested -= onActionRequested;
				view.OnResetRequested -= onResetRequested;
			}
		}

		public void Show()
		{
			view.SelectTab(_engrave);
			refresh();
		}

		// ── 그리기 ────────────────────────────────────────────────────

		private void refresh()
		{
			TalentBook book = Account.Instance.Talent;
			_shownPoint = getPoint();
			_shownLevel = Account.Instance.Character.Level;
			if (_engrave == true)
			{
				refreshNodes();
				view.SetPoint(Loc.Get(Localization.Talent_EngravePoint), _shownPoint);
			}
			else
			{
				refreshTraits(book);
				view.SetPoint("Lv." + _shownLevel + "\n" + Loc.Get(Localization.Talent_RemainPoint), _shownPoint);
			}

			_engraveLocked = view.RefreshEngraveLock(_engrave);
			view.SetNotice((TalentBook.IsLocked == true) ? Loc.Get(Localization.Talent_LockedNotice) : string.Empty);

			bool hasPoint = (_engrave == true) ? book.Line != EngraveLine.None : book.Dto.traits.Count > 0;
			view.SetResetEnabled(hasPoint == true && TalentBook.IsLocked == false);
			refreshCard();
		}

		private void refreshNodes()
		{
			Dictionary<int, Table_TalentNode.Row>.Enumerator e = Table_TalentNode.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				view.SetNodeState(e.Current.Key, getShownState(e.Current.Value));
			}
		}

		private void refreshTraits(TalentBook book)
		{
			bool editable = TalentBook.IsLocked == false && _shownPoint > 0;
			IReadOnlyList<TalentTraitRow> rows = view.TraitRows;
			for (int i = 0; i < rows.Count; i++)
			{
				Table_TalentTrait.Row row = Table_TalentTrait.Get(rows[i].TraitId);
				int point = TalentRules.GetTraitPoint(book.Dto, row.ID);
				rows[i].Refresh(point, getTraitStat(row, point), editable == true && point < row.MaxPoint);
			}
		}

		private static string getTraitStat(Table_TalentTrait.Row row, int point)
		{
			StatDetail detail;
			if (StatOptionText.TryGetStatDetail(row.Opt_ID, out detail) == false)
			{
				return string.Empty;
			}

			return StatOptionText.FormatStat(detail, TalentRules.GetTraitValue(row, point), point == 0);
		}

		private int getPoint()
		{
			TalentBook book = Account.Instance.Talent;
			return (_engrave == true) ? book.RemainEngravePoint : book.RemainPoint;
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
			view.SetSelectedNode(_selectedNode);

			Table_TalentNode.Row row = (_engrave == true) ? Table_TalentNode.Get(_selectedNode) : null;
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

			view.ShowCard(row, getLineName(row.Line) + " · " + getStepName(row), Loc.Get(row.Desc), cost);
			view.SetAction(action, enabled == true || _engraveLocked == true);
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

		// ── 입력 ──────────────────────────────────────────────────────

		private void onTabSelected(bool engrave)
		{
			if (engrave == _engrave)
			{
				return;
			}

			_engrave = engrave;
			view.SelectTab(engrave);
			refresh();
		}

		private void onNodeSelected(int nodeId)
		{
			_selectedNode = nodeId;
			refreshCard();
		}

		private void onTraitAddRequested(int traitId)
		{
			Account.Instance.Talent.TryAddPoint(traitId);
		}

		// 성공하면 TalentChangedEvent 가 다시 그린다.
		private void onActionRequested()
		{
			if (ContentLock.CheckOrNotify(UnlockContent.Engrave) == false)
			{
				return;
			}

			Table_TalentNode.Row row = Table_TalentNode.Get(_selectedNode);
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
			bool engrave = _engrave;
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
				Account.Instance.Talent.TryResetTraits();
			}
		}

		private void onTalentChanged(TalentChangedEvent e)
		{
			refresh();
		}

		// 사냥 중 레벨이나 포인트가 바뀌었을 때만 다시 그린다.
		private void onCharacterExpChanged(CharacterExpChangeEvent e)
		{
			if (getPoint() != _shownPoint || Account.Instance.Character.Level != _shownLevel)
			{
				refresh();
			}
		}
	}
}
