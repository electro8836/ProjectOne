using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using EDT;
using ProjectOne.Shared;
using ProjectOne.Shop;
using UnityEngine;
using UnityEngine.UIElements;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 상점 화면의 View(MVP, UI Toolkit). 레이아웃은 UIToolkit/Screens/Shop/ShopScreen.uxml, 상품 칸은 ShopProductCell.
	// 네비게이션 바의 상점 탭이 UIPrefab_Shop 을 창 층에 연다.
	//
	// 탭은 ShopCategory 테이블이 정한다. 목록은 그룹 제목 아래에 그 그룹의 상품을 쌓는 구조를 반복한다 —
	// 낱개 상품 그룹은 3열 그리드에, 나머지는 한 건이 화면 폭을 통째로 쓴다.
	// 닫기는 네비게이션 바의 상점 탭을 다시 누른다(장비 화면과 같다).
	public class ShopUI : ToolkitScreen, IView
	{
		// 가치 말풍선 강조 — 이 간격마다 빛 띠가 지나가고 살짝 커졌다 돌아온다.
		private const long BUBBLE_INTERVAL_MS = 2600;
		private const long BUBBLE_PULSE_MS = 180;
		private const long BUBBLE_SHINE_MS = 900;

		// 기간 한정 — 남은 시간 배지를 고치고 판매 시작·종료를 확인하는 간격.
		private const long SALE_TICK_MS = 1000;

		[SerializeField] private ItemGradeColorTable _gradeColors;	// 등급 색상 SO
		[SerializeField] private EDT.Currency[] _headerCurrencies = { EDT.Currency.Gold, EDT.Currency.Dia, EDT.Currency.Ruby };	// 제목 줄 재화 캡슐(최대 3)

		public event Action<int> OnTabChanged;
		public event Action<int> OnBuyClicked;
		public event Action<int, int> OnSummonClicked;	// (goodsId, 소환 버튼 인덱스)
		public event Action OnSalePeriodChanged;	// 지금 탭의 상품이 판매를 시작하거나 끝냈다 — 목록을 다시 그린다

		private readonly ShopPresenter _presenter = new ShopPresenter();
		private readonly ToolkitIconLoader _icons = new ToolkitIconLoader();
		private readonly List<UniTask> _bindTasks = new List<UniTask>();

		// 종류별 칸 풀 — 탭을 바꿀 때 다시 만들지 않고 재사용한다.
		private sealed class CellPool
		{
			public readonly List<ShopProductCell> cells = new List<ShopProductCell>();
			public int cursor;
		}

		private readonly Dictionary<ShopCellKind, CellPool> _pools = new Dictionary<ShopCellKind, CellPool>();
		private readonly List<Label> _titles = new List<Label>();
		private readonly List<VisualElement> _grids = new List<VisualElement>();
		private readonly List<Table_ShopGoods.Row> _onSale = new List<Table_ShopGoods.Row>();
		private DateTime _nextSaleChangeUtc = DateTime.MaxValue;	// 지금 탭에서 다음으로 판매가 시작·종료되는 시각
		private int _titleCursor;
		private int _gridCursor;

		private VisualElement _tabBar;
		private readonly List<Button> _tabs = new List<Button>();
		private ScrollView _list;
		private HeaderCurrencyBar _currencyBar;

		// 지금 강조 중인 가치 말풍선 — 연출이 끝나면 클래스를 걷는다.
		private readonly List<VisualElement> _bubbles = new List<VisualElement>();

		protected override void OnBind(VisualElement root)
		{
			_tabBar = root.Q("tabs");
			_list = root.Q<ScrollView>("list");
			_list.AddManipulator(new ScrollDragManipulator(_list));
			_currencyBar = new HeaderCurrencyBar(root.Q("header-currencies"), _headerCurrencies, _icons, GetDestroyToken());
			root.schedule.Execute(onBubbleTick).Every(BUBBLE_INTERVAL_MS);
			root.schedule.Execute(onSaleTick).Every(SALE_TICK_MS);

			_presenter.Initialize(this);
		}

		protected override void OnDestroy()
		{
			if (IsBound == true)
			{
				_presenter.Dispose();
				_currencyBar.Dispose();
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

		public CancellationToken GetDestroyToken()
		{
			return this.GetCancellationTokenOnDestroy();
		}

		// ── Presenter → View ──────────────────────────────────────────────

		// 카테고리 수만큼 탭을 만든다.
		public void SetCategories(IReadOnlyList<Table_ShopCategory.Row> categories)
		{
			for (int i = 0; i < categories.Count; i++)
			{
				Button tab = getTab(i);
				tab.text = Loc.Get(categories[i].Name);
				tab.style.display = DisplayStyle.Flex;
			}

			for (int i = categories.Count; i < _tabs.Count; i++)
			{
				_tabs[i].style.display = DisplayStyle.None;
			}
		}

		// 탭만 선택(OnTabChanged 를 발행하지 않음).
		public void SelectTab(int index)
		{
			for (int i = 0; i < _tabs.Count; i++)
			{
				_tabs[i].EnableInClassList("tab--selected", i == index);
			}
		}

		public async UniTask RenderCategoryAsync(ShopCategory category, CancellationToken ct)
		{
			_bindTasks.Clear();
			resetCursors();

			VisualElement content = _list.contentContainer;
			int order = 0;
			DateTime now = DateTime.UtcNow;
			_nextSaleChangeUtc = DateTime.MaxValue;

			IReadOnlyList<Table_ShopGoodsGroup.Row> groups = ShopCatalog.GetGroups(category);
			for (int g = 0; g < groups.Count; g++)
			{
				// 판매 기간 밖의 상품은 목록에 넣지 않는다. 다 빠진 그룹은 제목도 그리지 않는다.
				List<Table_ShopGoods.Row> goods = _onSale;
				collectOnSale(ShopCatalog.GetGoods(groups[g].ID), now);
				if (goods.Count == 0)
				{
					continue;
				}

				Label title = acquireTitle();
				title.text = Loc.Get(groups[g].Name);
				place(title, content, order);
				order++;

				// 한 그룹의 상품은 표시 형태가 같다 — 첫 상품의 종류로 그룹 전체의 배치를 정한다.
				bool useGrid = toKind(goods[0].GoodsType) == ShopCellKind.Single;
				VisualElement grid = null;
				if (useGrid == true)
				{
					grid = acquireGrid();
					place(grid, content, order);
					order++;
				}

				int gridOrder = 0;
				for (int i = 0; i < goods.Count; i++)
				{
					ShopCellKind kind = toKind(goods[i].GoodsType);
					ShopProductCell cell = acquireCell(kind);
					cell.SetColor(getColorKey(category, kind, i));
					if (useGrid == true)
					{
						place(cell.Root, grid, gridOrder);
						gridOrder++;
					}
					else
					{
						place(cell.Root, content, order);
						order++;
					}

					_bindTasks.Add(cell.BindAsync(goods[i], ct));
				}
			}

			hideUnused();
			_list.scrollOffset = Vector2.zero;

			await UniTask.WhenAll(_bindTasks).SuppressCancellationThrow();
		}

		// 판매 중인 상품만 모으고, 다음 판매 시작·종료 시각을 기억한다.
		private void collectOnSale(IReadOnlyList<Table_ShopGoods.Row> goods, DateTime now)
		{
			_onSale.Clear();
			for (int i = 0; i < goods.Count; i++)
			{
				Table_ShopGoods.Row row = goods[i];
				if (ShopRules.TryGetSaleStart(row, out DateTime start) == true && start > now && start < _nextSaleChangeUtc)
				{
					_nextSaleChangeUtc = start;
				}

				if (ShopRules.TryGetSaleEnd(row, out DateTime end) == true && end > now && end < _nextSaleChangeUtc)
				{
					_nextSaleChangeUtc = end;
				}

				if (ShopRules.IsOnSale(row, now) == true)
				{
					_onSale.Add(row);
				}
			}
		}

		// 구매 직후 그 상품의 남은 횟수 표시만 갱신한다. 스킬 소환 칸은 소환권 보유량을 따르므로 소환권을 사도 같이 갱신한다.
		public void RefreshGoods(int goodsId)
		{
			Dictionary<ShopCellKind, CellPool>.Enumerator e = _pools.GetEnumerator();
			while (e.MoveNext() == true)
			{
				List<ShopProductCell> cells = e.Current.Value.cells;
				for (int i = 0; i < cells.Count; i++)
				{
					bool target = cells[i].GoodsId == goodsId || cells[i].Kind == ShopCellKind.Summon;
					if (target == true && cells[i].Root.resolvedStyle.display == DisplayStyle.Flex)
					{
						cells[i].RefreshPurchaseLimit();
					}
				}
			}
		}

		// ── 내부: 풀 ──────────────────────────────────────────────────────

		private static ShopCellKind toKind(GoodsType type)
		{
			switch (type)
			{
				case GoodsType.Box:
					return ShopCellKind.Box;

				case GoodsType.Package:
					return ShopCellKind.Package;

				case GoodsType.HeroPass:
					return ShopCellKind.Pass;

				case GoodsType.NoAd:
					return ShopCellKind.NoAd;

				case GoodsType.InventorySlot:
				case GoodsType.StashSlot:
					return ShopCellKind.Expand;

				case GoodsType.SkillSummon:
					return ShopCellKind.Summon;
			}

			return ShopCellKind.Single;
		}

		// 카드 바탕 색 — 패스는 금색, 패키지는 분홍·청록 번갈아, 상자는 등급 순(보라·파랑·회색).
		// 낱개는 분류 색(재화 칸은 ShopProductCell 이 재화 종류 색으로 덮어쓴다).
		private static string getColorKey(ShopCategory category, ShopCellKind kind, int indexInGroup)
		{
			switch (kind)
			{
				case ShopCellKind.Pass:
					return "gold";

				case ShopCellKind.Package:
					return (indexInGroup % 2 == 0) ? "pink" : "teal";

				case ShopCellKind.Box:
					return (indexInGroup == 0) ? "purple" : (indexInGroup == 1 ? "blue" : "gray");

				case ShopCellKind.NoAd:
				case ShopCellKind.Expand:
					return "gray";
			}

			switch (category)
			{
				case ShopCategory.Pet:
					return "green";

				case ShopCategory.Costume:
					return "pink";

				case ShopCategory.Currency:
					return "blue";
			}

			return "purple";
		}

		private Button getTab(int index)
		{
			if (index < _tabs.Count)
			{
				return _tabs[index];
			}

			Button tab = new Button();
			tab.AddToClassList("tab");
			tab.userData = index;
			tab.RegisterCallback<ClickEvent>(onTabClicked);
			_tabBar.Add(tab);
			_tabs.Add(tab);
			return tab;
		}

		private void resetCursors()
		{
			_titleCursor = 0;
			_gridCursor = 0;

			Dictionary<ShopCellKind, CellPool>.Enumerator e = _pools.GetEnumerator();
			while (e.MoveNext() == true)
			{
				e.Current.Value.cursor = 0;
			}
		}

		private Label acquireTitle()
		{
			if (_titleCursor < _titles.Count)
			{
				return _titles[_titleCursor++];
			}

			Label title = new Label();
			title.AddToClassList("shop-group-title");
			_titles.Add(title);
			_titleCursor++;
			return title;
		}

		private VisualElement acquireGrid()
		{
			if (_gridCursor < _grids.Count)
			{
				return _grids[_gridCursor++];
			}

			VisualElement grid = new VisualElement();
			grid.AddToClassList("shop-grid");
			_grids.Add(grid);
			_gridCursor++;
			return grid;
		}

		private ShopProductCell acquireCell(ShopCellKind kind)
		{
			CellPool pool;
			if (_pools.TryGetValue(kind, out pool) == false)
			{
				pool = new CellPool();
				_pools.Add(kind, pool);
			}

			if (pool.cursor < pool.cells.Count)
			{
				return pool.cells[pool.cursor++];
			}

			ShopProductCell cell = new ShopProductCell(kind, _gradeColors, _icons, GetDestroyToken());
			cell.OnBuyClicked += onCellBuyClicked;
			cell.OnSummonClicked += onCellSummonClicked;
			pool.cells.Add(cell);
			pool.cursor++;
			return cell;
		}

		// 세로 목록의 순서는 자식 순서가 정한다 — 재사용한 요소는 부모와 순서를 매번 다시 잡는다.
		private static void place(VisualElement element, VisualElement parent, int index)
		{
			if (element.parent != parent)
			{
				element.RemoveFromHierarchy();
			}

			if (index < parent.childCount)
			{
				parent.Insert(index, element);
			}
			else
			{
				parent.Add(element);
			}

			element.style.display = DisplayStyle.Flex;
		}

		private void hideUnused()
		{
			for (int i = _titleCursor; i < _titles.Count; i++)
			{
				_titles[i].style.display = DisplayStyle.None;
			}

			for (int i = _gridCursor; i < _grids.Count; i++)
			{
				_grids[i].style.display = DisplayStyle.None;
			}

			Dictionary<ShopCellKind, CellPool>.Enumerator e = _pools.GetEnumerator();
			while (e.MoveNext() == true)
			{
				CellPool pool = e.Current.Value;
				for (int i = pool.cursor; i < pool.cells.Count; i++)
				{
					pool.cells[i].SetShown(false);
				}
			}
		}

		// ── 내부: 입력 ────────────────────────────────────────────────────

		private void onTabClicked(ClickEvent evt)
		{
			Button tab = evt.currentTarget as Button;
			int index = (int)tab.userData;
			SelectTab(index);

			if (OnTabChanged != null)
			{
				OnTabChanged.Invoke(index);
			}
		}

		private void onCellBuyClicked(int goodsId)
		{
			if (OnBuyClicked != null)
			{
				OnBuyClicked.Invoke(goodsId);
			}
		}

		private void onCellSummonClicked(int goodsId, int buttonIndex)
		{
			if (OnSummonClicked != null)
			{
				OnSummonClicked.Invoke(goodsId, buttonIndex);
			}
		}

		// ── 내부: 기간 한정 ───────────────────────────────────────────────

		// 남은 시간 배지를 고치고, 판매가 시작·종료될 때가 되면 목록을 다시 그리게 한다.
		private void onSaleTick()
		{
			DateTime now = DateTime.UtcNow;
			if (now >= _nextSaleChangeUtc)
			{
				_nextSaleChangeUtc = DateTime.MaxValue;
				if (OnSalePeriodChanged != null)
				{
					OnSalePeriodChanged.Invoke();
				}

				return;
			}

			Dictionary<ShopCellKind, CellPool>.Enumerator e = _pools.GetEnumerator();
			while (e.MoveNext() == true)
			{
				CellPool pool = e.Current.Value;
				for (int i = 0; i < pool.cursor; i++)
				{
					pool.cells[i].RefreshSaleTimer(now);
				}
			}
		}

		// ── 내부: 가치 말풍선 강조 ────────────────────────────────────────

		// 보이는 말풍선마다 빛 띠를 흘리고 살짝 키운다 — 잠시 뒤 키운 것을 되돌리고, 빛 띠 위치를 되감는다.
		private void onBubbleTick()
		{
			_bubbles.Clear();

			CellPool pool;
			if (_pools.TryGetValue(ShopCellKind.Single, out pool) == false)
			{
				return;
			}

			for (int i = 0; i < pool.cursor; i++)
			{
				VisualElement bubble = pool.cells[i].Bonus;
				if (bubble == null)
				{
					continue;
				}

				bubble.AddToClassList("shop-bubble--shine");
				bubble.AddToClassList("shop-bubble--pulse");
				_bubbles.Add(bubble);
			}

			if (_bubbles.Count == 0)
			{
				return;
			}

			_list.schedule.Execute(onBubblePulseEnd).StartingIn(BUBBLE_PULSE_MS);
			_list.schedule.Execute(onBubbleShineEnd).StartingIn(BUBBLE_SHINE_MS);
		}

		private void onBubblePulseEnd()
		{
			for (int i = 0; i < _bubbles.Count; i++)
			{
				_bubbles[i].RemoveFromClassList("shop-bubble--pulse");
			}
		}

		private void onBubbleShineEnd()
		{
			for (int i = 0; i < _bubbles.Count; i++)
			{
				_bubbles[i].RemoveFromClassList("shop-bubble--shine");
			}
		}
	}
}
