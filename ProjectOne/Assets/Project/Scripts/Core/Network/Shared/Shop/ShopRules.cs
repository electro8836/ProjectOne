using System;
using System.Collections.Generic;
using System.Globalization;
using EDT;

namespace ProjectOne.Shared
{
	// 상점 규칙 — 구매 횟수 한도·일일 리셋·가격 해석. 클라·서버 공용.
	//
	// 하루 경계는 ResetDay(KST 0시)다. 서버는 서버 시간으로, 클라는 DailyReset.GetResetDay() 로 today 를 넘긴다.
	public static class ShopRules
	{
		// 무제한 상품의 남은 횟수 표기값.
		public const int UNLIMITED = -1;

		// 상자를 한 번에 열 수 있는 최대 개수. 나온 장비를 전부 분해하는 오픈은 이 제한을 받지 않는다.
		public const int BoxOpenBatchMax = 25;

		// 스킬 소환을 한 번에 할 수 있는 최대 횟수 (상점 설계 6.2).
		public const int SkillSummonBatchMax = 100;

		// 판매 기간 시각 형식 — 한국 시간(UTC+9) 기준 (상점 설계 4.3).
		private const string SaleTimeFormat = "yyyy-MM-dd HH:mm";

		private static readonly TimeSpan KstOffset = TimeSpan.FromHours(9);

		// 판매 기간 안인가. 시작이 비었으면 처음부터, 종료가 비었으면 끝없이 판다.
		// 형식이 틀린 시각은 팔지 않는 쪽으로 본다 — 잘못 넣은 데이터로 의도치 않게 팔리지 않게.
		public static bool IsOnSale(Table_ShopGoods.Row row, DateTime utcNow)
		{
			if (row == null)
			{
				return false;
			}

			if (string.IsNullOrEmpty(row.SaleStart) == false)
			{
				if (tryParseSaleTime(row.SaleStart, out DateTime startUtc) == false || utcNow < startUtc)
				{
					return false;
				}
			}

			if (string.IsNullOrEmpty(row.SaleEnd) == false)
			{
				if (tryParseSaleTime(row.SaleEnd, out DateTime endUtc) == false || utcNow >= endUtc)
				{
					return false;
				}
			}

			return true;
		}

		// 판매 시작 시각(UTC). 비었거나 형식이 틀리면 false.
		public static bool TryGetSaleStart(Table_ShopGoods.Row row, out DateTime startUtc)
		{
			startUtc = DateTime.MinValue;
			return row != null && string.IsNullOrEmpty(row.SaleStart) == false && tryParseSaleTime(row.SaleStart, out startUtc) == true;
		}

		// 판매 종료 시각(UTC). 비었거나 형식이 틀리면 false.
		public static bool TryGetSaleEnd(Table_ShopGoods.Row row, out DateTime endUtc)
		{
			endUtc = DateTime.MaxValue;
			return row != null && string.IsNullOrEmpty(row.SaleEnd) == false && tryParseSaleTime(row.SaleEnd, out endUtc) == true;
		}

		private static bool tryParseSaleTime(string text, out DateTime utc)
		{
			if (DateTime.TryParseExact(text.Trim(), SaleTimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime kst) == false)
			{
				utc = DateTime.MinValue;
				return false;
			}

			utc = DateTime.SpecifyKind(kst - KstOffset, DateTimeKind.Utc);
			return true;
		}

		// 지금까지의 구매 횟수. 일일 리셋 상품이 날을 넘겼으면 0 으로 본다.
		public static int GetCount(ShopDto dto, Table_ShopGoods.Row row, int today)
		{
			ShopPurchaseDto entry = find(dto, row.ID);
			if (entry == null)
			{
				return 0;
			}

			if (row.UseDailyReset == true && entry.resetDay != today)
			{
				return 0;
			}

			return entry.count;
		}

		// 남은 구매 가능 횟수. 무제한 상품은 UNLIMITED 를 반환한다.
		public static int GetRemaining(ShopDto dto, Table_ShopGoods.Row row, int today)
		{
			if (row == null || row.MaxPurchaseCount <= 0)
			{
				return UNLIMITED;
			}

			int remaining = row.MaxPurchaseCount - GetCount(dto, row, today);
			return remaining > 0 ? remaining : 0;
		}

		// 1회 구매를 기록한다. 일일 리셋 상품이 날을 넘겼으면 0 부터 다시 센다.
		public static void Increase(ShopDto dto, Table_ShopGoods.Row row, int today)
		{
			ShopPurchaseDto entry = find(dto, row.ID);
			if (entry == null)
			{
				entry = new ShopPurchaseDto();
				entry.goodsId = row.ID;
				dto.purchases.Add(entry);
			}

			if (row.UseDailyReset == true && entry.resetDay != today)
			{
				entry.count = 0;
			}

			entry.resetDay = today;
			entry.count++;
		}

		// PriceType.Currency 의 PriceParam 은 재화 enum 이름이다.
		public static bool TryGetCurrencyPrice(Table_ShopGoods.Row row, out EDT.Currency currency)
		{
			currency = EDT.Currency.None;
			return row.PriceType == PriceType.Currency && row.Price > 0
				&& Enum.TryParse<EDT.Currency>(row.PriceParam, false, out currency) == true;
		}

		// PriceType.Item 의 PriceParam 은 아이템 ID 다.
		public static bool TryGetItemPrice(Table_ShopGoods.Row row, out int itemId)
		{
			itemId = 0;
			return row.PriceType == PriceType.Item && row.Price > 0
				&& int.TryParse(row.PriceParam, NumberStyles.Integer, CultureInfo.InvariantCulture, out itemId) == true;
		}

		// 수집품(펫·코스튬) 상품이면 그 아이템 ID 를 돌려준다 — 보유 중이면 살 수 없다.
		// 보상 그룹의 유효한 Item 행 중 첫 수집품을 본다. 공용 스킬은 중복 획득이 승급 재료라 막지 않는다.
		public static bool TryGetCollectible(Table_ShopGoods.Row row, out int itemId)
		{
			itemId = 0;
			if (row == null || row.RewardGroupID <= 0)
			{
				return false;
			}

			IReadOnlyList<RewardTable.RewardEntry> entries = RewardTable.GetGroup(row.RewardGroupID);
			for (int i = 0; i < entries.Count; i++)
			{
				RewardTable.RewardEntry entry = entries[i];
				if (entry.isValid == true && entry.row.RewardType == RewardType.Item && CollectionRules.IsCollection(entry.itemId) == true
					&& CollectionRules.IsSkill(entry.itemId) == false)
				{
					itemId = entry.itemId;
					return true;
				}
			}

			return false;
		}

		private static ShopPurchaseDto find(ShopDto dto, int goodsId)
		{
			if (dto == null)
			{
				return null;
			}

			for (int i = 0; i < dto.purchases.Count; i++)
			{
				ShopPurchaseDto entry = dto.purchases[i];
				if (entry != null && entry.goodsId == goodsId)
				{
					return entry;
				}
			}

			return null;
		}
	}
}
