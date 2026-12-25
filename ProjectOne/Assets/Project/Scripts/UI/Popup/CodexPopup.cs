using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;

namespace ProjectOne.UI
{
	// 도감 팝업(UIPrefab_CodexPopup, UI Toolkit). 레이아웃은 UIToolkit/Popups/Codex/CodexPopup.uxml.
	// [몬스터 | 장비] 탭, 묶음(월드 · 티어)마다 머리줄 + 칸 격자, 고른 칸 상세, [모두 받기].
	// 무엇을 그릴지는 Presenter 가 정하고, View 는 받은 대로 요소를 만든다.
	public class CodexPopup : ToolkitScreen, IView
	{
		public const int TabMonster = 0;
		public const int TabEquipment = 1;

		[SerializeField] private ItemGradeColorTable _gradeColors;	// 등급 색상 SO (장비 칸)

		private readonly CodexPopupPresenter _presenter = new CodexPopupPresenter();
		private readonly ToolkitIconLoader _icons = new ToolkitIconLoader();
		private readonly Button[] _tabs = new Button[2];
		private readonly List<VisualElement> _cells = new List<VisualElement>();
		private readonly List<UniTask> _bindTasks = new List<UniTask>();

		private ScrollView _list;
		private VisualElement _grid;			// 지금 칸을 넣는 격자 — AddGroup · AddSub 가 새로 연다
		private Label _detailName;
		private Label _detailSub;
		private Label _detailBody;
		private Button _claim;
		private UniTaskCompletionSource _tcs;

		public event Action<int> OnTabSelected;
		public event Action<int> OnCellSelected;
		public event Action OnClaimRequested;

		protected override void OnBind(VisualElement root)
		{
			_list = root.Q<ScrollView>("list");
			_list.AddManipulator(new ScrollDragManipulator(_list));
			_detailName = root.Q<Label>("detail-name");
			_detailSub = root.Q<Label>("detail-sub");
			_detailBody = root.Q<Label>("detail-body");
			_claim = root.Q<Button>("claim");
			_claim.clicked += onClaimClicked;

			for (int i = 0; i < _tabs.Length; i++)
			{
				Button tab = root.Q<Button>("tab-" + i);
				tab.userData = i;
				tab.RegisterCallback<ClickEvent>(onTabClicked);
				_tabs[i] = tab;
			}

			root.Q("dim").RegisterCallback<ClickEvent>(onDimClicked);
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
			await _presenter.ShowAsync(ct);

			_tcs = new UniTaskCompletionSource();
			await _tcs.Task.AttachExternalCancellation(ct).SuppressCancellationThrow();
		}

		public void Reveal()
		{
			PlayPopupOpen();
		}

		public void Close()
		{
			if (_tcs != null)
			{
				_tcs.TrySetResult();
			}
		}

		// ── 그리기 (Presenter 가 부른다) ─────────────────────────────────

		public void SelectTab(int index)
		{
			for (int i = 0; i < _tabs.Length; i++)
			{
				_tabs[i].EnableInClassList("tab--selected", i == index);
			}
		}

		// 목록을 비운다. keepScroll 이 아니면 맨 위로 돌린다(탭 전환).
		public void BeginRender(bool keepScroll)
		{
			_list.contentContainer.Clear();
			_cells.Clear();
			_bindTasks.Clear();
			_grid = null;

			if (keepScroll == false)
			{
				_list.scrollOffset = Vector2.zero;
			}
		}

		// 묶음 머리줄 + 완성 보너스 줄. stateClass 는 codex-group__state--ready / --claimed / 빈 문자열.
		public void AddGroup(string name, string count, string bonus, string state, string stateClass)
		{
			VisualElement group = addElement(_list.contentContainer, "codex-group");

			VisualElement head = addElement(group, "codex-group__head");
			addLabel(head, "codex-group__name", name);
			addLabel(head, "codex-group__count", count);

			VisualElement bonusRow = addElement(group, "codex-group__bonus-row");
			addLabel(bonusRow, "codex-group__bonus", bonus);
			Label stateLabel = addLabel(bonusRow, "codex-group__state", state);
			if (string.IsNullOrEmpty(stateClass) == false)
			{
				stateLabel.AddToClassList(stateClass);
			}

			_grid = addElement(group, "codex-grid");
		}

		// 지역 · 월드보스 소제목 — 다음 칸부터 새 격자에 들어간다.
		public void AddSub(string text)
		{
			VisualElement group = (_grid != null) ? _grid.parent : _list.contentContainer;
			addLabel(group, "codex-sub", text);
			_grid = addElement(group, "codex-grid");
		}

		// 몬스터 칸 — 그림 대신 큰 표시 글자(미등록은 ?).
		public void AddMonsterCell(int id, string mark, string name, string count, bool registered, bool claimable)
		{
			VisualElement cell = addCell(id, registered, claimable);
			addLabel(cell, "codex-cell__mark", mark);
			addLabel(cell, "codex-cell__name", name);
			addLabel(cell, "codex-cell__count", count);
		}

		// 장비 칸 — 아이템 칸을 작게 넣는다. 미등록은 실루엣(USS). 아이콘은 EndRenderAsync 에서 기다린다.
		public void AddEquipmentCell(int id, Table_Item.Row row, string name, bool registered, bool claimable, CancellationToken ct)
		{
			VisualElement cell = addCell(id, registered, claimable);
			VisualElement holder = addElement(cell, "codex-cell__icon");
			ItemCellView item = new ItemCellView(holder, _gradeColors, _icons);
			item.Root.pickingMode = PickingMode.Ignore;
			_bindTasks.Add(item.BindItemAsync(row, 1, ct));
			addLabel(cell, "codex-cell__name", name);
		}

		public async UniTask EndRenderAsync()
		{
			await UniTask.WhenAll(_bindTasks).SuppressCancellationThrow();
			_bindTasks.Clear();
		}

		public void SetSelected(int id)
		{
			for (int i = 0; i < _cells.Count; i++)
			{
				_cells[i].EnableInClassList("codex-cell--selected", (int)_cells[i].userData == id);
			}
		}

		public void SetDetail(string name, string sub, string body)
		{
			_detailName.text = name;
			_detailSub.text = sub;
			_detailBody.text = body;
		}

		public void SetClaimEnabled(bool enabled)
		{
			_claim.SetEnabled(enabled);
		}

		// ── 내부 ─────────────────────────────────────────────────────────

		private VisualElement addCell(int id, bool registered, bool claimable)
		{
			VisualElement cell = addElement(_grid, "codex-cell");
			cell.pickingMode = PickingMode.Position;
			cell.userData = id;
			cell.EnableInClassList("codex-cell--locked", registered == false);
			cell.EnableInClassList("codex-cell--claimable", claimable);
			cell.AddToClassList("sfx-click");	// 클릭음 대상(UIManager)
			cell.RegisterCallback<ClickEvent>(onCellClicked);
			addElement(cell, "codex-cell__badge");
			_cells.Add(cell);
			return cell;
		}

		private static VisualElement addElement(VisualElement parent, string className)
		{
			VisualElement element = new VisualElement();
			element.AddToClassList(className);
			element.pickingMode = PickingMode.Ignore;
			parent.Add(element);
			return element;
		}

		private static Label addLabel(VisualElement parent, string className, string text)
		{
			Label label = new Label(text);
			label.AddToClassList(className);
			label.pickingMode = PickingMode.Ignore;
			parent.Add(label);
			return label;
		}

		private void onCellClicked(ClickEvent evt)
		{
			int id = (int)((VisualElement)evt.currentTarget).userData;
			if (OnCellSelected != null)
			{
				OnCellSelected.Invoke(id);
			}
		}

		private void onTabClicked(ClickEvent evt)
		{
			int index = (int)((VisualElement)evt.currentTarget).userData;
			if (OnTabSelected != null)
			{
				OnTabSelected.Invoke(index);
			}
		}

		private void onClaimClicked()
		{
			if (OnClaimRequested != null)
			{
				OnClaimRequested.Invoke();
			}
		}

		private void onDimClicked(ClickEvent evt)
		{
			Close();
		}
	}
}
