using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 제작 모드의 방어구 · 장신구 목록 View — 성향 필터 · 티어 묶음 머리줄 · 장비 행 · 펼친 제작 칸.
	// 표시와 입력 전달만 하고, 무엇을 그릴지는 CraftPresenter(Gear) 가 정한다.
	public partial class CraftUI
	{
		private const string GEAR_MODE_CLASS = "craft--gear";

		// 장비 행 1개 — 칸 · 이름 + 성향 태그 · 효과 한 줄 · 상태 알약 · 보유 수.
		private sealed class GearRowView
		{
			public VisualElement root;
			public ItemCellView cell;
			public Label name;
			public Label tag;
			public Label effect;
			public Label pill;
			public Label owned;
			public int recipeId;
		}

		// 티어 묶음 머리줄 1개.
		private sealed class GearHeaderView
		{
			public VisualElement root;
			public Label title;
			public int tier;
		}

		public event Action<int> OnTendencySelected;
		public event Action<int> OnGearTierClicked;

		private readonly List<Button> _tendencyButtons = new List<Button>(7);
		private readonly List<GearRowView> _gearRows = new List<GearRowView>();
		private readonly List<GearHeaderView> _gearHeaders = new List<GearHeaderView>();
		private readonly List<ForgeMatView> _gearMatViews = new List<ForgeMatView>();

		private VisualElement _gearBar;
		private VisualElement _tendencyBar;
		private VisualElement _gearDetail;
		private Label _gearDetailStats;
		private Label _gearDetailEffect;
		private VisualElement _gearDetailMats;
		private Button _gearAction;
		private Label _gearActionRate;
		private Label _gearHint;

		private void bindGear(VisualElement root)
		{
			_gearBar = root.Q("gear-bar");
			_tendencyBar = root.Q("recipe-tendency");
			root.Q<Button>("gear-material-button").clicked += onMaterialListClicked;
			createGearDetail();
		}

		// ── Presenter 가 호출하는 표시 API ─────────────────────────────────

		// 방어구 · 장신구 탭이면 위 트리를 감추고 성향 필터 줄을 보인다.
		public void SetGearMode(bool gear, IReadOnlyList<Localization> tendencyLabels, int selected)
		{
			_screen.EnableInClassList(GEAR_MODE_CLASS, gear);
			setShown(_gearBar, gear);
			if (gear == false)
			{
				return;
			}

			for (int i = 0; i < tendencyLabels.Count; i++)
			{
				Button button = getOrCreateTendency(i);
				button.text = Loc.Get(tendencyLabels[i]);
				setShown(button, true);
			}

			for (int i = tendencyLabels.Count; i < _tendencyButtons.Count; i++)
			{
				setShown(_tendencyButtons[i], false);
			}

			selectTendency(selected);
		}

		// 목록 — 머리줄과 행을 entries 순서로 세우고, 고른 행 바로 아래에 제작 칸(detail 이 null 이 아니면)을 끼운다.
		public async UniTask RenderGearListAsync(IReadOnlyList<GearEntryData> entries, int selectedId, GearDetailData detail, ForgeStageData stage, CancellationToken ct)
		{
			_forgeTasks.Clear();
			for (int i = 0; i < _rows.Count; i++)
			{
				setShown(_rows[i].root, false);
			}

			int headerCount = 0;
			int rowCount = 0;
			bool detailPlaced = false;
			for (int i = 0; i < entries.Count; i++)
			{
				GearEntryData d = entries[i];
				if (d.isHeader == true)
				{
					GearHeaderView header = getOrCreateGearHeader(headerCount);
					headerCount++;
					header.tier = d.tier;
					header.title.text = (d.locked == true) ? Loc.Format(Localization.Common_Tier, d.tier) + " · " + Loc.Get(Localization.Common_LockedState) : Loc.Format(Localization.Common_Tier, d.tier);
					header.root.EnableInClassList("gear-tier--open", d.open);
					header.root.EnableInClassList("gear-tier--locked", d.locked);
					setShown(header.root, true);
					header.root.BringToFront();
					continue;
				}

				GearRowView row = getOrCreateGearRow(rowCount);
				rowCount++;
				row.recipeId = d.recipeId;
				row.name.text = d.name;
				row.tag.text = d.tag;
				setShown(row.tag, string.IsNullOrEmpty(d.tag) == false);
				row.effect.text = d.effect;
				row.owned.text = (d.owned > 0) ? Loc.Format(Localization.Common_OwnedCount, d.owned) : string.Empty;
				applyPill(row.pill, d.state);
				bool selected = d.recipeId == selectedId && detail != null;
				row.root.EnableInClassList("recipe-row--selected", selected);
				setShown(row.root, true);
				row.root.BringToFront();
				_forgeTasks.Add(bindItemCell(row.cell, d.resultItemId, d.grade, ct));

				if (selected == true)
				{
					_gearDetail.BringToFront();
					bindGearDetail(detail, stage, ct);
					detailPlaced = true;
				}
			}

			for (int i = headerCount; i < _gearHeaders.Count; i++)
			{
				setShown(_gearHeaders[i].root, false);
			}

			for (int i = rowCount; i < _gearRows.Count; i++)
			{
				setShown(_gearRows[i].root, false);
			}

			setShown(_gearDetail, detailPlaced);
			setShown(_recipeEmpty, entries.Count == 0);

			await UniTask.WhenAll(_forgeTasks).SuppressCancellationThrow();
		}

		// 방어구 · 장신구 목록 요소를 모두 감춘다 — 무기 · 재료 탭.
		private void hideGearList()
		{
			for (int i = 0; i < _gearHeaders.Count; i++)
			{
				setShown(_gearHeaders[i].root, false);
			}

			for (int i = 0; i < _gearRows.Count; i++)
			{
				setShown(_gearRows[i].root, false);
			}

			setShown(_gearDetail, false);
		}

		// ── 내부: 표시 ────────────────────────────────────────────────────

		// 제작 칸 — 스탯 · 효과 글, 재료 칸(트리 칸과 같은 모양), 제작 버튼 · 안내.
		private void bindGearDetail(GearDetailData detail, ForgeStageData stage, CancellationToken ct)
		{
			_gearDetailStats.text = detail.stats;
			_gearDetailEffect.text = detail.effect;
			setShown(_gearDetailEffect, string.IsNullOrEmpty(detail.effect) == false);

			int column = 0;
			for (int i = 0; i < stage.items.Count; i++)
			{
				ForgeMatView view = getOrCreateMat(_gearMatViews, _gearDetailMats, column);
				column++;
				bindMaterial(view, stage.items[i].itemId, stage.items[i].owned, stage.items[i].count, ct);
			}

			for (int i = 0; i < stage.currencies.Count; i++)
			{
				ForgeMatView view = getOrCreateMat(_gearMatViews, _gearDetailMats, column);
				column++;
				bindCurrency(view, stage.currencies[i].currency, stage.currencies[i].owned, stage.currencies[i].amount, ct);
			}

			hideFrom(_gearMatViews, column);

			_gearAction.SetEnabled(stage.canCraft);
			_gearActionRate.text = stage.rateText;
			_gearHint.text = stage.hint;
		}

		private void selectTendency(int selected)
		{
			for (int i = 0; i < _tendencyButtons.Count; i++)
			{
				Button button = _tendencyButtons[i];
				button.EnableInClassList(RECIPE_SUB_ON, i == selected);
				button.EnableInClassList(RECIPE_SUB_NOSEP, i == 0 || i == selected || i == selected + 1);
			}
		}

		// ── 내부: 풀 ──────────────────────────────────────────────────────

		private Button getOrCreateTendency(int index)
		{
			if (index < _tendencyButtons.Count)
			{
				return _tendencyButtons[index];
			}

			Button button = new Button();
			button.AddToClassList("recipe-sub");
			button.AddToClassList("gear-tendency");
			button.AddToClassList("sfx-click");
			button.userData = index;
			button.RegisterCallback<ClickEvent>(onTendencyClicked);
			_tendencyBar.Add(button);
			_tendencyButtons.Add(button);
			return button;
		}

		private GearHeaderView getOrCreateGearHeader(int index)
		{
			if (index < _gearHeaders.Count)
			{
				return _gearHeaders[index];
			}

			GearHeaderView header = new GearHeaderView();
			header.root = new VisualElement();
			header.root.AddToClassList("gear-tier");
			header.root.AddToClassList("sfx-click");
			header.root.userData = header;
			header.root.RegisterCallback<ClickEvent>(onGearTierClicked);
			_recipeList.contentContainer.Add(header.root);

			header.title = new Label();
			header.title.AddToClassList("gear-tier__title");
			header.title.pickingMode = PickingMode.Ignore;
			header.root.Add(header.title);

			VisualElement chevron = new VisualElement();
			chevron.AddToClassList("gear-tier__chevron");
			chevron.pickingMode = PickingMode.Ignore;
			header.root.Add(chevron);

			_gearHeaders.Add(header);
			return header;
		}

		private GearRowView getOrCreateGearRow(int index)
		{
			if (index < _gearRows.Count)
			{
				return _gearRows[index];
			}

			GearRowView row = new GearRowView();
			row.root = new VisualElement();
			row.root.AddToClassList("recipe-row");
			row.root.AddToClassList("gear-row");
			row.root.AddToClassList("sfx-click");
			row.root.userData = row;
			row.root.RegisterCallback<ClickEvent>(onGearRowClicked);
			_recipeList.contentContainer.Add(row.root);

			VisualElement box = new VisualElement();
			box.AddToClassList("forge-cell");
			box.pickingMode = PickingMode.Ignore;
			row.root.Add(box);
			row.cell = new ItemCellView(box, _gradeColors, _icons);
			row.cell.Root.pickingMode = PickingMode.Ignore;

			VisualElement texts = new VisualElement();
			texts.AddToClassList("recipe-row__texts");
			texts.pickingMode = PickingMode.Ignore;
			row.root.Add(texts);

			VisualElement head = new VisualElement();
			head.AddToClassList("gear-row__head");
			head.pickingMode = PickingMode.Ignore;
			texts.Add(head);
			row.name = new Label();
			row.name.AddToClassList("recipe-row__name");
			row.name.pickingMode = PickingMode.Ignore;
			head.Add(row.name);
			row.tag = new Label();
			row.tag.AddToClassList("gear-row__tag");
			row.tag.pickingMode = PickingMode.Ignore;
			head.Add(row.tag);

			row.effect = new Label();
			row.effect.AddToClassList("gear-row__effect");
			row.effect.pickingMode = PickingMode.Ignore;
			texts.Add(row.effect);

			VisualElement side = new VisualElement();
			side.AddToClassList("gear-row__side");
			side.pickingMode = PickingMode.Ignore;
			row.root.Add(side);
			row.pill = new Label();
			row.pill.AddToClassList("recipe-pill");
			row.pill.pickingMode = PickingMode.Ignore;
			side.Add(row.pill);
			row.owned = new Label();
			row.owned.AddToClassList("gear-row__owned");
			row.owned.pickingMode = PickingMode.Ignore;
			side.Add(row.owned);

			_gearRows.Add(row);
			return row;
		}

		private void createGearDetail()
		{
			_gearDetail = new VisualElement();
			_gearDetail.AddToClassList("gear-detail");
			_recipeList.contentContainer.Add(_gearDetail);
			setShown(_gearDetail, false);

			_gearDetailStats = new Label();
			_gearDetailStats.AddToClassList("gear-detail__stats");
			_gearDetail.Add(_gearDetailStats);

			_gearDetailEffect = new Label();
			_gearDetailEffect.AddToClassList("gear-detail__effect");
			_gearDetail.Add(_gearDetailEffect);

			_gearDetailMats = new VisualElement();
			_gearDetailMats.AddToClassList("forge-mats");
			_gearDetailMats.AddToClassList("forge-mats--narrow");
			_gearDetailMats.AddToClassList("gear-detail__mats");
			_gearDetail.Add(_gearDetailMats);

			VisualElement control = new VisualElement();
			control.AddToClassList("forge-control");
			_gearDetail.Add(control);

			_gearAction = new Button();
			_gearAction.AddToClassList("btn");
			_gearAction.AddToClassList("forge-action");
			_gearAction.AddToClassList("gear-detail__action");
			_gearAction.clicked += onForgeActionClicked;
			control.Add(_gearAction);

			Label title = new Label(Loc.Get(Localization.Craft_DoCraft));
			title.AddToClassList("forge-action__title");
			title.pickingMode = PickingMode.Ignore;
			_gearAction.Add(title);

			_gearActionRate = new Label();
			_gearActionRate.AddToClassList("forge-action__rate");
			_gearActionRate.pickingMode = PickingMode.Ignore;
			_gearAction.Add(_gearActionRate);

			_gearHint = new Label();
			_gearHint.AddToClassList("forge-hint");
			_gearDetail.Add(_gearHint);
		}

		// ── 내부: 입력 → 이벤트 ────────────────────────────────────────────

		private void onTendencyClicked(ClickEvent evt)
		{
			int index = (int)((VisualElement)evt.currentTarget).userData;
			selectTendency(index);
			_recipeList.scrollOffset = Vector2.zero;
			if (OnTendencySelected != null) { OnTendencySelected.Invoke(index); }
		}

		private void onGearTierClicked(ClickEvent evt)
		{
			GearHeaderView header = (GearHeaderView)((VisualElement)evt.currentTarget).userData;
			if (OnGearTierClicked != null) { OnGearTierClicked.Invoke(header.tier); }
		}

		private void onGearRowClicked(ClickEvent evt)
		{
			GearRowView row = (GearRowView)((VisualElement)evt.currentTarget).userData;
			if (OnRecipeSelected != null) { OnRecipeSelected.Invoke(row.recipeId); }
		}
	}
}
