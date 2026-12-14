using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Cysharp.Threading.Tasks;
using EDT;
using ProjectOne.Currency;
using ProjectOne.Network;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.Shop;
using ProjectOne.UserData;
using UnityEngine;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 상점 화면 Presenter — 어떤 카테고리를 그릴지 정하고 구매 입력을 받는다.
	//
	// 모든 상품은 서버(ShopBuy)가 구매 한도 판정·가격 차감·추첨·지급을 하고 결과를 내려준다.
	// 히어로패스는 보상 대신 패스 활성화가 효과라 응답 처리만 따로 둔다.
	public sealed class ShopPresenter : Presenter<ShopUI>
	{
		private IReadOnlyList<Table_ShopCategory.Row> _categories;
		private int _categoryIndex;	// 지금 그린 탭

		private CancellationTokenSource _renderCts;	// 렌더 단위 취소 (아이콘 로드 경합 방지)

		// 응답을 기다리는 서버 구매 상품 — 0 이면 대기 중이 아니다. 응답 전 연타를 막는다.
		private int _pendingGoodsId;
		private int _pendingCount;	// 그 요청으로 산 개수 — 응답 후 가격·구매 횟수를 같은 수만큼 반영한다
		private bool _isDisposed;

		private const Localization INVENTORY_FULL_MESSAGE = Localization.Shop_InventoryFull;

		protected override void OnInitialize()
		{
			view.OnTabChanged += onTabChanged;
			view.OnBuyClicked += onBuyClicked;
			view.OnSummonClicked += onSummonClicked;
			view.OnSalePeriodChanged += onSalePeriodChanged;
		}

		protected override void OnDispose()
		{
			_isDisposed = true;

			if (_renderCts != null)
			{
				_renderCts.Cancel();
				_renderCts.Dispose();
				_renderCts = null;
			}

			view.OnTabChanged -= onTabChanged;
			view.OnBuyClicked -= onBuyClicked;
			view.OnSummonClicked -= onSummonClicked;
			view.OnSalePeriodChanged -= onSalePeriodChanged;
		}

		public override UniTask OnOpenAsync(CancellationToken ct)
		{
			_categories = ShopCatalog.GetCategories();
			view.SetCategories(_categories);

			if (_categories.Count == 0)
			{
				Debug.LogWarning("[Shop] 노출할 상점 카테고리가 없다 — ShopCategory 테이블을 확인한다.");
				return UniTask.CompletedTask;
			}

			view.SelectTab(0);
			render(0);

			return UniTask.CompletedTask;
		}

		// ── View 입력 핸들러 ──────────────────────────────────────────────

		private void onTabChanged(int index)
		{
			render(index);
		}

		// 판매가 시작·종료된 상품이 보이고 사라지도록 지금 탭을 다시 그린다.
		private void onSalePeriodChanged()
		{
			render(_categoryIndex);
		}

		private void onBuyClicked(int goodsId)
		{
			Table_ShopGoods.Row row = Table_ShopGoods.Get(goodsId);
			if (row == null)
			{
				return;
			}

			if (ShopPurchaseCounter.CanPurchase(row) == false)
			{
				Debug.Log($"[Shop] 구매 한도 도달 goodsId={row.ID} name={Loc.Get(row.Name)}");
				return;
			}

			// 화면을 다시 그리기 전에 판매가 끝났으면 목록만 고친다 — 서버도 기간 밖 구매를 거절한다.
			if (ShopRules.IsOnSale(row, System.DateTime.UtcNow) == false)
			{
				render(_categoryIndex);
				return;
			}

			if (row.GoodsType == GoodsType.Box)
			{
				requestBoxOpen(row);
				return;
			}

			if (needsConfirm(row) == true)
			{
				confirmPurchaseAsync(row, view.GetDestroyToken()).Forget();
				return;
			}

			buy(row);
		}

		private void buy(Table_ShopGoods.Row row)
		{
			if (row.GoodsType == GoodsType.HeroPass)
			{
				requestHeroPass(row);
				return;
			}

			requestPurchase(row, 1, false);
		}

		// ── 구매 확인 ─────────────────────────────────────────────────────

		// 현금과 유료 재화(다이아·루비)를 쓰는 상품만 묻는다.
		private static bool needsConfirm(Table_ShopGoods.Row row)
		{
			if (row.PriceType == PriceType.Cash)
			{
				return true;
			}

			EDT.Currency currency;
			return ShopRules.TryGetCurrencyPrice(row, out currency) == true && (currency == EDT.Currency.Dia || currency == EDT.Currency.Ruby);
		}

		// 살 수 없는 상품은 묻지 않는다. 묻는 사이 한도·판매 기간이 바뀔 수 있어 확인 뒤 다시 본다.
		private async UniTaskVoid confirmPurchaseAsync(Table_ShopGoods.Row row, CancellationToken ct)
		{
			if (_pendingGoodsId != 0 || hasEnoughPrice(row, 1) == false)
			{
				return;
			}

			CommonPopupData data;
			data.title = Loc.Get(Localization.Shop_ConfirmTitle);
			data.desc = Loc.Format(Localization.Shop_ConfirmDesc, formatGoodsName(row), formatPrice(row));
			data.button1Text = Loc.Get(Localization.Common_Cancel);
			data.button2Text = Loc.Get(Localization.Shop_ConfirmBuy);
			data.isDanger = false;

			CommonPopupResult result = await UIManager.Instance.ShowCommonPopupAsync(data, ct);
			if (result != CommonPopupResult.Button2 || _isDisposed == true)
			{
				return;
			}

			if (ShopPurchaseCounter.CanPurchase(row) == false || ShopRules.IsOnSale(row, System.DateTime.UtcNow) == false)
			{
				render(_categoryIndex);
				return;
			}

			buy(row);
		}

		// 현금으로 사는 재화는 이름에 수량이 없다("다이아") — 얼마나 받는지 붙여 보인다.
		private static string formatGoodsName(Table_ShopGoods.Row row)
		{
			string name = Loc.Get(row.Name);
			if (row.PriceType != PriceType.Cash || row.GoodsType != GoodsType.Currency)
			{
				return name;
			}

			List<RewardPreviewItem> preview = new List<RewardPreviewItem>();
			RewardPreview.Build(row.RewardGroupID, preview);
			return (preview.Count == 1) ? name + " " + preview[0].count.ToString("N0", CultureInfo.InvariantCulture) : name;
		}

		// 현금은 상품 칸과 같은 표기, 재화는 "다이아 300".
		private static string formatPrice(Table_ShopGoods.Row row)
		{
			string price = row.Price.ToString("N0", CultureInfo.InvariantCulture);

			EDT.Currency currency;
			if (ShopRules.TryGetCurrencyPrice(row, out currency) == true)
			{
				return Loc.Get(Table_Currency.Get(currency).Name) + " " + price;
			}

			return "₩" + price;
		}

		// ── 보물상자 ──────────────────────────────────────────────────────

		// 상자는 묶음으로 연다. 자동분해를 체크했으면 보유한 만큼 전부 열고 나온 장비는 서버가 전부 분해한다.
		// 체크하지 않았으면 장비가 인벤토리로 들어오므로 빈칸만큼만 연다.
		private void requestBoxOpen(Table_ShopGoods.Row row)
		{
			bool decomposeAll = ShopBoxOpen.IsDecomposeChecked(row.ID);
			if (decomposeAll == false && ShopBoxOpen.GetFreeInventorySlots() <= 0)
			{
				UIManager.Instance.ShowAlertMessage(Loc.Get(INVENTORY_FULL_MESSAGE));
				return;
			}

			int count = ShopBoxOpen.GetOpenCount(row, decomposeAll, false);
			if (count <= 0)
			{
				return;
			}

			requestPurchase(row, count, decomposeAll);
		}

		// ── 스킬 소환 ─────────────────────────────────────────────────────

		// 누른 버튼에 표시된 횟수만큼 소환한다. 추첨은 서버가 하고 결과는 보상 팝업으로 나온다.
		private void onSummonClicked(int goodsId, int buttonIndex)
		{
			Table_ShopGoods.Row row = Table_ShopGoods.Get(goodsId);
			if (row == null || row.GoodsType != GoodsType.SkillSummon)
			{
				return;
			}

			int owned = ShopSkillSummon.GetOwnedCount(row);
			if (ShopSkillSummon.IsButtonEnabled(buttonIndex, owned) == false)
			{
				return;
			}

			requestPurchase(row, ShopSkillSummon.GetButtonCount(buttonIndex, owned), false);
		}

		// ── 히어로패스 ────────────────────────────────────────────────────

		// 패스는 보상 그룹이 없다 — 구매 효과는 이번 시즌 패스 활성화다.
		// [임시] 서버가 결제 검증 없이 활성화한다(결제 단계에서 영수증 검증으로 교체).
		private void requestHeroPass(Table_ShopGoods.Row row)
		{
			if (_pendingGoodsId != 0 || NetworkManager.Instance.IsLoggedIn == false || Account.Instance.HeroPass.IsPurchased == true)
			{
				return;
			}

			ShopBuyRequest request = new ShopBuyRequest();
			request.goodsId = row.ID;
			_pendingGoodsId = row.ID;
			NetworkManager.Instance.RequestShopBuy(request, onHeroPassBought);
		}

		private void onHeroPassBought(bool success, ShopBuyResponse data, string error)
		{
			Table_ShopGoods.Row row = Table_ShopGoods.Get(_pendingGoodsId);
			_pendingGoodsId = 0;

			if (success == false || row == null)
			{
				Debug.LogWarning($"[Shop] 히어로패스 구매 실패: {error}");
				return;
			}

			Account.Instance.HeroPass.SetPurchased();

			if (_isDisposed == true)
			{
				return;
			}

			view.RefreshGoods(row.ID);
		}

		// ── 일반 상품(보물상자·스킬 소환·패키지·재화 등) ───────────────────

		private void requestPurchase(Table_ShopGoods.Row row, int count, bool decomposeAll)
		{
			if (_pendingGoodsId != 0)
			{
				return;
			}

			if (NetworkManager.Instance.IsLoggedIn == false)
			{
				Debug.LogWarning($"[Shop] 상품 구매는 서버 로그인 상태에서만 할 수 있다 goodsId={row.ID}");
				return;
			}

			if (hasEnoughPrice(row, count) == false)
			{
				return;
			}

			ShopBuyRequest request = new ShopBuyRequest();
			request.goodsId = row.ID;
			request.count = count;
			request.decomposeAll = decomposeAll;
			_pendingGoodsId = row.ID;
			_pendingCount = count;
			NetworkManager.Instance.RequestShopBuy(request, onPurchased);
		}

		// 계정 반영은 창이 닫혔어도 한다 — 서버에는 이미 저장됐다. 화면 갱신·결과 팝업만 창이 살아 있을 때 한다.
		private void onPurchased(bool success, ShopBuyResponse data, string error)
		{
			Table_ShopGoods.Row row = Table_ShopGoods.Get(_pendingGoodsId);
			int count = _pendingCount;
			_pendingGoodsId = 0;
			_pendingCount = 0;

			if (success == false || data == null || row == null)
			{
				Debug.LogWarning($"[Shop] 상품 구매 실패: {error}");
				return;
			}

			spendPrice(row, count);

			List<GrantedReward> granted = new List<GrantedReward>();
			RewardGranter.FromServer(data.rewards, data.equipments, granted);
			RewardGranter.ApplyAll(granted, false);

			for (int i = 0; i < count; i++)
			{
				ShopPurchaseCounter.Increase(row);
			}

			// 칸 확장 상품은 보상 대신 최대 칸 수가 늘어난다.
			if (row.GoodsType == GoodsType.InventorySlot)
			{
				Account.Instance.Inventory.AddInventoryCapacity(row.GoodsValue);
			}
			else if (row.GoodsType == GoodsType.StashSlot)
			{
				Account.Instance.Inventory.AddStashCapacity(row.GoodsValue);
			}

			if (_isDisposed == true)
			{
				return;
			}

			view.RefreshGoods(row.ID);

			if (granted.Count > 0)
			{
				UIManager.Instance.ShowRewardPopupAsync(granted, view.GetDestroyToken()).Forget();
			}
		}

		// 요청 전 사전 검사 — 최종 판정은 서버가 한다. 무료·광고·현금 상품은 로컬에서 볼 것이 없다.
		private static bool hasEnoughPrice(Table_ShopGoods.Row row, int count)
		{
			int price = row.Price * count;

			int itemId;
			if (ShopRules.TryGetItemPrice(row, out itemId) == true)
			{
				int owned = Account.Instance.Inventory.GetCount(itemId);
				if (owned < price)
				{
					Debug.LogWarning($"[Shop] 아이템 부족 goodsId={row.ID} item={itemId} 필요={price} 보유={owned}");
					return false;
				}

				return true;
			}

			EDT.Currency currency;
			if (ShopRules.TryGetCurrencyPrice(row, out currency) == true)
			{
				int owned = CurrencyManager.Instance.GetAmount(currency);
				if (owned < price)
				{
					Debug.LogWarning($"[Shop] 재화 부족 goodsId={row.ID} currency={currency} 필요={price} 보유={owned}");
					return false;
				}

				return true;
			}

			if (row.PriceType == PriceType.Item || row.PriceType == PriceType.Currency || row.PriceType == PriceType.None)
			{
				Debug.LogError($"[Shop] 가격 정보가 잘못됐다 goodsId={row.ID} priceType={row.PriceType} priceParam={row.PriceParam} price={row.Price}");
				return false;
			}

			return true;
		}

		// 서버가 차감을 확정한 가격을 로컬에도 증감으로 반영한다.
		private static void spendPrice(Table_ShopGoods.Row row, int count)
		{
			int price = row.Price * count;

			int itemId;
			if (ShopRules.TryGetItemPrice(row, out itemId) == true)
			{
				Account.Instance.Inventory.TrySpend(itemId, price);
				return;
			}

			EDT.Currency currency;
			if (ShopRules.TryGetCurrencyPrice(row, out currency) == true)
			{
				CurrencyManager.Instance.TrySpend(currency, price);
			}
		}

		// 창을 닫는다. 마지막 창이면 WindowClosedEvent 가 발행되어 네비게이션 바의 탭 선택도 함께 풀린다.
		// ── 렌더 ──────────────────────────────────────────────────────────

		// 아이콘 로드가 await 라 탭을 빠르게 연타하면 렌더가 겹친다 — 직전 렌더는 취소한다.
		private void render(int categoryIndex)
		{
			if (_categories == null || categoryIndex < 0 || categoryIndex >= _categories.Count)
			{
				return;
			}

			if (_renderCts != null)
			{
				_renderCts.Cancel();
				_renderCts.Dispose();
			}

			_categoryIndex = categoryIndex;
			_renderCts = CancellationTokenSource.CreateLinkedTokenSource(view.GetDestroyToken());
			view.RenderCategoryAsync(_categories[categoryIndex].ID, _renderCts.Token).Forget();
		}
	}
}
