using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Localizing;
using ProjectOne.Notice;

namespace ProjectOne.UI
{
	// 공지창을 여는 값.
	public struct NoticePopupArgs
	{
		public bool refresh;		// 열 때 목록을 다시 읽는다 — 접속 때 방금 읽었으면 false
		public string focusId;		// 펼칠 공지. 비어 있으면 가장 최신 공지
	}

	// 공지창 (UIPrefab_NoticePopup, UI구조 설계 4.5). 레이아웃은 UIToolkit/Popups/Notice/NoticePopup.uxml.
	// 공지 탭은 위 목록 + 아래 본문, 이벤트 탭은 목록만 — 이벤트를 누르면 배너 팝업을 위에 띄운다.
	public sealed class NoticePopup : UIPopup<NoticePopupArgs, NoResult>
	{
		private const string SelectedClass = "notice-row--selected";
		private const string UnseenClass = "notice-row--unseen";
		private const string EventModeClass = "notice--event";
		private const string TabSelectedClass = "tab--selected";
		private const string BadgeOnClass = "notice-tab__badge--on";
		private static readonly TimeSpan KstOffset = TimeSpan.FromHours(9);

		private readonly List<VisualElement> _rows = new List<VisualElement>();

		private VisualElement _popup;
		private Button _tabNotice;
		private Button _tabEvent;
		private VisualElement _noticeBadge;
		private ScrollView _list;
		private Label _empty;
		private ScrollView _bodyScroll;
		private Label _bodyTitle;
		private Label _bodyDate;
		private Label _body;
		private Button _link;

		private bool _isEventTab;
		private bool _isLoading;
		private bool _loadFailed;
		private NoticeEntry _selected;

		protected override void OnBind(VisualElement root)
		{
			_popup = root.Q("popup");
			_tabNotice = root.Q<Button>("tab-notice");
			_tabEvent = root.Q<Button>("tab-event");
			_noticeBadge = root.Q("notice-badge");
			_list = root.Q<ScrollView>("list");
			_list.AddManipulator(new ScrollDragManipulator(_list));
			_empty = root.Q<Label>("empty");
			_bodyScroll = root.Q<ScrollView>("body-scroll");
			_bodyScroll.AddManipulator(new ScrollDragManipulator(_bodyScroll));
			_bodyTitle = root.Q<Label>("body-title");
			_bodyDate = root.Q<Label>("body-date");
			_body = root.Q<Label>("body");
			_link = root.Q<Button>("link");

			_bodyTitle.enableRichText = false;
			_body.enableRichText = false;

			_tabNotice.clicked += onNoticeTabClicked;
			_tabEvent.clicked += onEventTabClicked;
			_link.clicked += onLinkClicked;
			root.Q<Button>("close").clicked += onCloseClicked;
			root.Q("dim").RegisterCallback<ClickEvent>(onDimClicked);
		}

		protected override void OnShow(NoticePopupArgs args)
		{
			_isEventTab = false;
			_selected = findNotice(args.focusId);
			render();

			if (args.refresh == true)
			{
				refreshAsync(args.focusId, destroyCancellationToken).Forget();
			}
		}

		private async UniTaskVoid refreshAsync(string focusId, CancellationToken ct)
		{
			_isLoading = true;
			_loadFailed = false;
			render();

			(bool cancelled, bool success) = await NoticeBoard.RefreshAsync(ct).SuppressCancellationThrow();
			if (cancelled == true)
			{
				return;
			}

			_isLoading = false;
			_loadFailed = success == false;
			_selected = findNotice(_selected != null ? _selected.Id : focusId);
			render();
		}

		// ── 그리기 ────────────────────────────────────────────────────

		private void render()
		{
			// 펼친 공지는 본 것으로 남긴다 — 알림 점보다 먼저.
			if (_isEventTab == false && _selected != null && NoticeBoard.IsSeen(_selected.Id) == false)
			{
				NoticeBoard.MarkSeen(_selected.Id);
			}

			_popup.EnableInClassList(EventModeClass, _isEventTab);
			_tabNotice.EnableInClassList(TabSelectedClass, _isEventTab == false);
			_tabEvent.EnableInClassList(TabSelectedClass, _isEventTab == true);
			_noticeBadge.EnableInClassList(BadgeOnClass, NoticeBoard.HasUnseen);

			IReadOnlyList<NoticeEntry> entries = _isEventTab ? NoticeBoard.Events : NoticeBoard.Notices;
			for (int i = 0; i < entries.Count; i++)
			{
				VisualElement row = getOrCreateRow(i);
				NoticeEntry entry = entries[i];
				row.userData = entry;
				row.style.display = DisplayStyle.Flex;
				row.Q<Label>().text = entry.Title;
				row.EnableInClassList(SelectedClass, _isEventTab == false && entry == _selected);
				row.EnableInClassList(UnseenClass, _isEventTab == false && NoticeBoard.IsSeen(entry.Id) == false);
			}

			for (int i = entries.Count; i < _rows.Count; i++)
			{
				_rows[i].style.display = DisplayStyle.None;
			}

			bool isEmpty = entries.Count == 0;
			_empty.style.display = isEmpty ? DisplayStyle.Flex : DisplayStyle.None;
			_empty.text = getEmptyText();

			renderDetail();
		}

		private string getEmptyText()
		{
			if (_isLoading == true)
			{
				return Loc.Get(Localization.Notice_Loading);
			}

			if (_loadFailed == true)
			{
				return Loc.Get(Localization.Notice_LoadFailed);
			}

			return Loc.Get(_isEventTab ? Localization.Notice_EmptyEvent : Localization.Notice_Empty);
		}

		private void renderDetail()
		{
			bool hasDetail = _isEventTab == false && _selected != null;
			_bodyTitle.text = hasDetail ? _selected.Title : string.Empty;
			_bodyDate.text = hasDetail ? (_selected.PostedUtc + KstOffset).ToString("yyyy.MM.dd") : string.Empty;
			_body.text = hasDetail ? _selected.Body : string.Empty;
			// 자리는 지킨다 — 링크 유무로 창 높이가 바뀌지 않게.
			_link.style.visibility = (hasDetail == true && _selected.HasLink == true) ? Visibility.Visible : Visibility.Hidden;
			_link.text = (hasDetail == true && string.IsNullOrEmpty(_selected.LinkButtonName) == false) ? _selected.LinkButtonName : Loc.Get(Localization.Notice_Link);
		}

		private VisualElement getOrCreateRow(int index)
		{
			if (index < _rows.Count)
			{
				return _rows[index];
			}

			VisualElement row = new VisualElement();
			row.AddToClassList("notice-row");

			Label title = new Label();
			title.enableRichText = false;
			title.pickingMode = PickingMode.Ignore;
			title.AddToClassList("notice-row__title");
			row.Add(title);

			VisualElement dot = new VisualElement();
			dot.pickingMode = PickingMode.Ignore;
			dot.AddToClassList("notice-row__dot");
			row.Add(dot);

			row.RegisterCallback<ClickEvent>(onRowClicked);
			_list.contentContainer.Add(row);
			_rows.Add(row);
			return row;
		}

		// 비어 있거나 목록에 없으면 가장 최신 공지.
		private static NoticeEntry findNotice(string id)
		{
			IReadOnlyList<NoticeEntry> notices = NoticeBoard.Notices;
			for (int i = 0; i < notices.Count; i++)
			{
				if (notices[i].Id == id)
				{
					return notices[i];
				}
			}

			return notices.Count > 0 ? notices[0] : null;
		}

		// ── 입력 ──────────────────────────────────────────────────────

		private void onRowClicked(ClickEvent evt)
		{
			VisualElement row = evt.currentTarget as VisualElement;
			NoticeEntry entry = (row != null) ? row.userData as NoticeEntry : null;
			if (entry == null)
			{
				return;
			}

			if (_isEventTab == true)
			{
				UIManager.Instance.ShowPopupAsync<EventBannerPopup, NoticeEntry, NoResult>(UIPopupId.EventBanner, entry, destroyCancellationToken).Forget();
				return;
			}

			_selected = entry;
			_bodyScroll.scrollOffset = Vector2.zero;
			render();
		}

		private void onNoticeTabClicked()
		{
			setTab(false);
		}

		private void onEventTabClicked()
		{
			setTab(true);
		}

		private void setTab(bool isEvent)
		{
			if (_isEventTab == isEvent)
			{
				return;
			}

			_isEventTab = isEvent;
			_list.scrollOffset = Vector2.zero;
			render();
		}

		private void onLinkClicked()
		{
			if (_selected != null && _selected.HasLink == true)
			{
				Application.OpenURL(_selected.LinkUrl);
			}
		}

		private void onCloseClicked()
		{
			Close(default);
		}

		private void onDimClicked(ClickEvent evt)
		{
			Close(default);
		}
	}
}
