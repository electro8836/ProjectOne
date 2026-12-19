using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using EDT;
using UnityEngine;
using UnityEngine.UIElements;
using ProjectOne.Resources;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 장착 칸 1개 렌더 데이터.
	public struct RuneSlotViewData
	{
		public string iconAddress;
		public ItemGradeType grade;
		public string label;		// "3★ Lv.12" — 빈 칸은 빈 문자열
		public bool isEmpty;
		public bool isSelected;		// 선택한 룬이 이 칸에 들어 있다
		public bool isTarget;		// 선택한 룬을 이 칸에 넣을 수 있다
		public bool isSealed;		// 용병 계급이 아직 열지 않은 칸 — label 에 여는 계급
	}

	// 룬 목록 1행 렌더 데이터.
	public struct RuneRowViewData
	{
		public string iconAddress;
		public ItemGradeType grade;
		public string name;
		public string categoryLabel;	// 룬 계열 — 무기 / 특수기 / 반응 / 주기 / 연계
		public string infoText;		// "희귀 · 3★ Lv.12 · 보유 3" — 등급색 리치텍스트
		public string stateText;	// "장착 중" / "미보유"
		public bool isOwned;
		public bool isEquipped;
		public bool isSelected;
		public bool isInapplicable;	// 장착했지만 지금 무기의 평타·특수기에 붙지 않는다 — 회색
	}

	// 레벨업·승급 버튼 한쪽의 비용 표시.
	public struct RuneCostViewData
	{
		public bool available;		// 버튼을 누를 수 있는가
		public bool notEnough;		// 재화·수량 부족 — 이때만 비용을 빨갛게
		public bool hasCost;		// 한계 도달이면 false — 아이콘을 감추고 한계 문구를 낸다
		public string limitText;
		public string iconAddress;
		public string amountText;
	}

	// 룬 상세 팝업 렌더 데이터.
	public struct RuneDetailViewData
	{
		public bool isOpen;
		public string iconAddress;
		public ItemGradeType grade;
		public string name;
		public string categoryLabel;	// 계열 · 대상
		public string gradeText;	// 등급색 리치텍스트
		public string levelText;	// "3★ · Lv.12 / 30"
		public string stateText;	// "장착 중 · 2번 칸 · 보유 3" 등
		public string description;
		public string growthText;	// 다음 강화도·다음 성급에서 달라지는 것
		public string hint;
		public bool isOwned;
		public bool isEquipped;
		public bool canEquip;		// 교체 가능 장소인가
		public RuneCostViewData levelUp;
		public RuneCostViewData promote;
	}

	// 룬 화면의 UI Toolkit View(MVP). 레이아웃은 UIToolkit/Rune/RuneScreen.uxml, 스타일은 같은 폴더의 USS.
	// 닫기는 네비게이션 바 탭을 다시 누른다(화면 안 닫기 버튼 없음).
	// 표시와 입력 전달만 하고, 무엇을 보여줄지·장착 판정은 RuneToolkitPresenter 가 정한다.
	public class RuneToolkitUI : ToolkitScreen, IView
	{
		private static readonly Color LackColor = new Color(1f, 0.35f, 0.35f);
		private static readonly Color EmptyBorder = new Color32(61, 69, 102, 255);

		[SerializeField] private VisualTreeAsset _runeRowTemplate;		// RuneRow.uxml
		[SerializeField] private ItemGradeColorTable _gradeColors;

		// ── 입력 이벤트 (Presenter 가 구독) ────────────────────────────────
		public event Action OnSortClicked;
		public event Action OnSummonClicked;		// 룬 상점(소환) 팝업 열기
		public event Action<int> OnRuneClicked;	// 룬 목록 행 인덱스
		public event Action<int> OnSlotClicked;		// 칸 인덱스 0~5
		public event Action OnEquipClicked;			// 장착 / 해제 공용 — 무엇을 할지는 Presenter 가 안다
		public event Action OnLevelUpClicked;
		public event Action OnPromoteClicked;
		public event Action OnPopupCloseClicked;	// X 버튼 또는 바깥 어두운 곳
		public event Action OnSlotHintCancelClicked;

		private readonly RuneToolkitPresenter _presenter = new RuneToolkitPresenter();
		private readonly ToolkitIconLoader _icons = new ToolkitIconLoader();
		private readonly List<UniTask> _iconTasks = new List<UniTask>();

		private sealed class RuneRowRefs
		{
			public VisualElement root;
			public VisualElement frame;
			public VisualElement icon;
			public Label name;
			public Label category;
			public Label info;
			public Label state;
		}

		private sealed class SlotRefs
		{
			public VisualElement root;
			public VisualElement frame;
			public VisualElement icon;
			public Label label;
		}

		private sealed class CostButton
		{
			public Button button;
			public VisualElement icon;
			public Label amount;
		}

		private readonly SlotRefs[] _slots = new SlotRefs[ProjectOne.Shared.RuneRules.SlotCount];

		private Button _sortButton;
		private ScrollView _skillList;
		private readonly List<RuneRowRefs> _runeRows = new List<RuneRowRefs>();

		private VisualElement _slotHint;

		private VisualElement _popup;
		private bool _isPopupShown;
		private VisualElement _popupFrame;
		private VisualElement _popupIcon;
		private Label _popupName;
		private Label _popupCategory;
		private Label _popupGrade;
		private Label _popupLevel;
		private Label _popupState;
		private Label _popupDesc;
		private Label _popupGrowth;
		private Label _popupHint;
		private VisualElement _popupButtons;
		private Button _equipButton;
		private CostButton _levelUp;
		private CostButton _promote;

		public ItemGradeColorTable GradeColors
		{
			get { return _gradeColors; }
		}

		protected override void OnBind(VisualElement root)
		{
			bindElements(root);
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

		public override UniTask OnOpenAsync(CancellationToken ct)
		{
			return _presenter.OnOpenAsync(ct);
		}

		public override UniTask OnCloseAsync()
		{
			return _presenter.OnCloseAsync();
		}

		// ── 요소 연결 ──────────────────────────────────────────────────────

		private void bindElements(VisualElement root)
		{
			for (int i = 0; i < _slots.Length; i++)
			{
				SlotRefs slot = new SlotRefs();
				slot.root = root.Q("slot-" + i);
				slot.frame = slot.root.Q(className: "slot__frame");
				slot.icon = slot.root.Q(className: "slot__icon");
				slot.label = slot.root.Q<Label>(className: "slot__label");
				slot.root.userData = i;
				slot.root.RegisterCallback<ClickEvent>(onSlotElementClicked);
				slot.root.AddToClassList("sfx-click");	// 클릭음 대상(UIManager)
				_slots[i] = slot;
			}

			_sortButton = root.Q<Button>("sort-button");
			_sortButton.clicked += onSortButtonClicked;
			root.Q<Button>("summon-button").clicked += onSummonButtonClicked;

			_skillList = root.Q<ScrollView>("skill-list");
			_skillList.AddManipulator(new ScrollDragManipulator(_skillList));

			_slotHint = root.Q("slot-hint");
			root.Q<Button>("slot-hint-cancel").clicked += onSlotHintCancelButtonClicked;

			_popup = root.Q("popup");
			_popupFrame = root.Q("popup-frame");
			_popupIcon = root.Q("popup-icon");
			_popupName = root.Q<Label>("popup-name");
			_popupCategory = root.Q<Label>("popup-category");
			_popupGrade = root.Q<Label>("popup-grade");
			_popupLevel = root.Q<Label>("popup-level");
			_popupState = root.Q<Label>("popup-state");
			_popupDesc = root.Q<Label>("popup-desc");
			_popupGrowth = root.Q<Label>("popup-growth");
			_popupHint = root.Q<Label>("popup-hint");
			_popupButtons = root.Q("popup-buttons");
			_equipButton = root.Q<Button>("equip-button");
			_levelUp = bindCostButton(root, "level-up");
			_promote = bindCostButton(root, "promote");

			_equipButton.clicked += onEquipButtonClicked;
			_levelUp.button.clicked += onLevelUpButtonClicked;
			_promote.button.clicked += onPromoteButtonClicked;
			root.Q<Button>("popup-close").clicked += onPopupCloseButtonClicked;
			root.Q("popup-dim").RegisterCallback<ClickEvent>(onPopupDimClicked);
		}

		private static CostButton bindCostButton(VisualElement root, string name)
		{
			CostButton cost = new CostButton();
			cost.button = root.Q<Button>(name);
			cost.icon = cost.button.Q(className: "s-cost__icon");
			cost.amount = cost.button.Q<Label>(className: "s-cost__amount");
			return cost;
		}

		// ── Presenter 가 호출하는 표시 API ─────────────────────────────────

		public CancellationToken GetDestroyToken()
		{
			return this.GetCancellationTokenOnDestroy();
		}

		public void SetSortLabel(string label)
		{
			_sortButton.text = label;
		}

		// 정렬을 바꾸면 목록을 맨 위부터 보인다.
		public void ScrollListToTop()
		{
			_skillList.scrollOffset = Vector2.zero;
		}

		// 칸·목록. 아이콘만 비동기라 나머지는 먼저 채운다.
		public async UniTask RenderAsync(IReadOnlyList<RuneSlotViewData> slots, IReadOnlyList<RuneRowViewData> skills, CancellationToken ct)
		{
			_iconTasks.Clear();

			for (int i = 0; i < _slots.Length && i < slots.Count; i++)
			{
				SlotRefs slot = _slots[i];
				RuneSlotViewData data = slots[i];

				slot.root.EnableInClassList("slot--empty", data.isEmpty);
				slot.root.EnableInClassList("slot--selected", data.isSelected);
				slot.root.EnableInClassList("slot--target", data.isTarget);
				slot.root.EnableInClassList("slot--sealed", data.isSealed);
				slot.label.text = data.label;
				setGradeBorder(slot.frame, data.isEmpty ? ItemGradeType.None : data.grade);
				_iconTasks.Add(_icons.SetAsync(slot.icon, data.iconAddress, ct));
			}

			for (int i = 0; i < skills.Count; i++)
			{
				RuneRowRefs row = getOrCreateRuneRow(i);
				RuneRowViewData data = skills[i];

				row.root.style.display = DisplayStyle.Flex;
				row.name.text = data.name;
				row.category.text = data.categoryLabel;
				row.info.text = data.infoText;
				row.state.text = data.stateText;

				row.root.EnableInClassList("skill-row--locked", data.isOwned == false);
				row.root.EnableInClassList("skill-row--equipped", data.isEquipped);
				row.root.EnableInClassList("skill-row--inapplicable", data.isInapplicable);
				row.root.EnableInClassList("skill-row--selected", data.isSelected);
				setGradeBorder(row.frame, data.isOwned ? data.grade : ItemGradeType.None);

				_iconTasks.Add(_icons.SetAsync(row.icon, data.iconAddress, ct));
			}

			for (int i = skills.Count; i < _runeRows.Count; i++)
			{
				_runeRows[i].root.style.display = DisplayStyle.None;
			}

			await UniTask.WhenAll(_iconTasks);
		}

		// 칸 고르기 안내(바꿀 칸을 누르세요 + 취소).
		public void SetSlotHintVisible(bool visible)
		{
			_slotHint.EnableInClassList("slot-hint--visible", visible);
		}

		// 룬 상세 팝업. 닫혀 있다가 열릴 때만 등장 애니메이션을 건다.
		public void RenderPopup(RuneDetailViewData data)
		{
			if (data.isOpen == false)
			{
				_isPopupShown = false;
				_popup.RemoveFromClassList("popup--open");
				_popup.style.display = DisplayStyle.None;
				return;
			}

			_popupName.text = data.name;
			_popupCategory.text = data.categoryLabel;
			_popupGrade.text = data.gradeText;
			_popupLevel.text = data.levelText;
			_popupState.text = data.stateText;
			_popupDesc.text = data.description;
			_popupGrowth.text = data.growthText;
			_popupGrowth.style.display = string.IsNullOrEmpty(data.growthText) ? DisplayStyle.None : DisplayStyle.Flex;
			_popupHint.text = data.hint;
			_popupHint.style.display = string.IsNullOrEmpty(data.hint) ? DisplayStyle.None : DisplayStyle.Flex;
			setGradeBorder(_popupFrame, data.grade);

			// 미보유는 버튼 줄을 통째로 감춘다 — 장착도 성장도 할 수 없다.
			_popupButtons.style.display = data.isOwned ? DisplayStyle.Flex : DisplayStyle.None;
			_equipButton.text = data.isEquipped ? Loc.Get(Localization.Common_Unequip) : Loc.Get(Localization.Common_Equip);
			_equipButton.EnableInClassList("s-action--unequip", data.isEquipped);
			_equipButton.SetEnabled(data.canEquip);
			applyCost(_levelUp, data.levelUp);
			applyCost(_promote, data.promote);

			_icons.SetAsync(_popupIcon, data.iconAddress, GetDestroyToken()).Forget();

			if (_isPopupShown == false)
			{
				_isPopupShown = true;
				// display 를 켠 같은 프레임에 클래스를 붙이면 전환이 생략된다 — 한 프레임 뒤에 붙인다.
				_popup.style.display = DisplayStyle.Flex;
				_popup.schedule.Execute(openPopupAnimated);
			}
		}

		private void openPopupAnimated()
		{
			// 그 사이에 닫혔으면 붙이지 않는다
			if (_isPopupShown == true)
			{
				_popup.AddToClassList("popup--open");
			}
		}

		// ── 내부 ──────────────────────────────────────────────────────────

		// 등급색 테두리. None 이면 기본 남색.
		private void setGradeBorder(VisualElement frame, ItemGradeType grade)
		{
			Color color = EmptyBorder;
			if (grade != ItemGradeType.None && _gradeColors != null)
			{
				color = _gradeColors.Get(grade).border;
			}

			frame.style.borderTopColor = color;
			frame.style.borderBottomColor = color;
			frame.style.borderLeftColor = color;
			frame.style.borderRightColor = color;
		}

		// 한계 도달이면 아이콘을 감추고 한계 문구, 아니면 비용(부족하면 빨갛게).
		private static void applyCost(CostButton target, RuneCostViewData cost)
		{
			target.button.SetEnabled(cost.available);
			target.icon.style.display = cost.hasCost ? DisplayStyle.Flex : DisplayStyle.None;

			if (cost.hasCost == false)
			{
				target.amount.text = cost.limitText;
				target.amount.style.color = StyleKeyword.Null;
				return;
			}

			target.amount.text = cost.amountText;
			target.amount.style.color = cost.notEnough ? new StyleColor(LackColor) : new StyleColor(StyleKeyword.Null);

			Sprite sprite = string.IsNullOrEmpty(cost.iconAddress) ? null : AtlasManager.Instance.Get(cost.iconAddress);
			if (sprite != null)
			{
				target.icon.style.backgroundImage = new StyleBackground(sprite);
			}
		}

		private RuneRowRefs getOrCreateRuneRow(int index)
		{
			if (index < _runeRows.Count)
			{
				return _runeRows[index];
			}

			// Instantiate 는 TemplateContainer 로 감싸 준다 — 껍데기 없이 행 요소만 목록에 붙인다.
			VisualElement root = _runeRowTemplate.Instantiate().Q(className: "skill-row");
			root.userData = index;
			root.RegisterCallback<ClickEvent>(onRuneRowClicked);
			root.AddToClassList("sfx-click");	// 클릭음 대상(UIManager)
			_skillList.Add(root);

			RuneRowRefs row = new RuneRowRefs();
			row.root = root;
			row.frame = root.Q("icon-frame");
			row.icon = root.Q("icon");
			row.name = root.Q<Label>("name");
			row.category = root.Q<Label>("category");
			row.info = root.Q<Label>("info");
			row.state = root.Q<Label>("state");
			_runeRows.Add(row);
			return row;
		}

		// ── 내부: 입력 → 이벤트 ────────────────────────────────────────────

		private void onSortButtonClicked()
		{
			if (OnSortClicked != null) { OnSortClicked.Invoke(); }
		}

		private void onSummonButtonClicked()
		{
			if (OnSummonClicked != null) { OnSummonClicked.Invoke(); }
		}

		private void onSlotElementClicked(ClickEvent evt)
		{
			VisualElement target = evt.currentTarget as VisualElement;
			if (target == null || OnSlotClicked == null)
			{
				return;
			}

			OnSlotClicked.Invoke((int)target.userData);
		}

		private void onRuneRowClicked(ClickEvent evt)
		{
			VisualElement target = evt.currentTarget as VisualElement;
			if (target == null || OnRuneClicked == null)
			{
				return;
			}

			OnRuneClicked.Invoke((int)target.userData);
		}

		private void onEquipButtonClicked()
		{
			if (OnEquipClicked != null) { OnEquipClicked.Invoke(); }
		}

		private void onLevelUpButtonClicked()
		{
			if (OnLevelUpClicked != null) { OnLevelUpClicked.Invoke(); }
		}

		private void onPromoteButtonClicked()
		{
			if (OnPromoteClicked != null) { OnPromoteClicked.Invoke(); }
		}

		// 룬 상세 → 칸 고르기 안내 순으로 닫고, 둘 다 없으면 창을 닫게 둔다.
		public override bool OnBackPressed()
		{
			if (_isPopupShown == true)
			{
				onPopupCloseButtonClicked();
				return true;
			}

			if (_slotHint.ClassListContains("slot-hint--visible") == true)
			{
				onSlotHintCancelButtonClicked();
				return true;
			}

			return base.OnBackPressed();
		}

		private void onPopupCloseButtonClicked()
		{
			if (OnPopupCloseClicked != null) { OnPopupCloseClicked.Invoke(); }
		}

		private void onPopupDimClicked(ClickEvent evt)
		{
			if (OnPopupCloseClicked != null) { OnPopupCloseClicked.Invoke(); }
		}

		private void onSlotHintCancelButtonClicked()
		{
			if (OnSlotHintCancelClicked != null) { OnSlotHintCancelClicked.Invoke(); }
		}
	}
}
