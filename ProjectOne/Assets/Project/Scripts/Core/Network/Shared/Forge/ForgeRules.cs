using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 재료 비용 1건 — 스택 아이템과 수량.
	public struct ItemCost
	{
		public int itemId;
		public int count;
	}

	// 조합법 종류 — 테이블 컬럼이 아니라 행 내용으로 정한다.
	public enum ForgeRecipeKind
	{
		Invalid,
		Material,	// 재료 → 상위 재료 (항상 성공, 묶음 제작 가능)
		Base,		// 재료 + 재화 → 1티어 기초 장비
		Upgrade,	// 이전 티어 장비 + 재료 + 재화 → 다음 티어 장비 (같은 UID)
	}

	// 제작이 막힌 이유. UI 가 버튼 상태와 문구를 이걸로 정한다.
	public enum ForgeBlock
	{
		None,
		Invalid,			// 조합법이 없거나 잘못된 행
		NoSource,			// 티어 올리기인데 이전 장비가 지정되지 않음
		SourceMismatch,		// 지정한 장비가 조합법의 이전 장비와 다름
		NotEnoughItems,		// 재료 부족
		NotEnoughCurrency,	// 재화 부족 — 보유량 판정은 호출자가 한다
		InventoryFull,		// 기초 제작인데 인벤토리 빈칸이 없음
	}

	// 재련이 막힌 이유.
	public enum ReforgeBlock
	{
		None,
		Invalid,		// 장비가 아니거나, 그 장비의 제작법·그 티어의 재련 행이 없음
		MaxQuality,		// 이미 품질 최대
	}

	// 제작·재련 규칙 (제작시스템 설계 3·4장). 클라·서버 공용.
	//
	// 판정·비용은 결정적이라 양쪽이 같다. 확률(제작 성공·품질) 굴림은 서버만 한다.
	public static class ForgeRules
	{
		public const int RateMax = 1000;	// 확률 단위 ‰

		// 재료 조합 1회 요청의 최대 묶음 수
		public const int MaxMaterialCount = 100;

		// 티어 올리기 조합법을 이전 장비로 찾는 인덱스 (갈래가 있어 여러 개)
		private static Dictionary<int, List<Table_ForgeRecipe.Row>> _bySource;
		private static Dictionary<int, Table_ForgeReforge.Row> _reforgeByTier;

		// ── 티어 ─────────────────────────────────────────────────────────

		// 장비의 티어. 장비가 아니면 0, 값이 비었으면 1.
		public static int GetTier(int itemId)
		{
			Table_Equipment.Row row = Table_Equipment.Get(itemId);
			if (row == null)
			{
				return 0;
			}

			return (row.Tier > 0) ? row.Tier : 1;
		}

		// 제작 장비(2티어 이상)인가 — 드랍 장비는 1티어뿐이다. 보상으로 들어오면 잠근 채로 넣어 자동 분해하지 않는다.
		public static bool IsCraftEquipment(int itemId)
		{
			return GetTier(itemId) >= 2;
		}

		// ── 조합법 ────────────────────────────────────────────────────

		public static ForgeRecipeKind GetKind(Table_ForgeRecipe.Row recipe)
		{
			if (recipe == null || recipe.ResultItemID <= 0)
			{
				return ForgeRecipeKind.Invalid;
			}

			bool resultIsEquipment = Table_Equipment.Get(recipe.ResultItemID) != null;
			if (recipe.SourceItemID > 0)
			{
				return resultIsEquipment ? ForgeRecipeKind.Upgrade : ForgeRecipeKind.Invalid;
			}

			return resultIsEquipment ? ForgeRecipeKind.Base : ForgeRecipeKind.Material;
		}

		// 티어 올리기 조합법이 사슬 규칙을 지키는지 — 같은 부위·무기 종류, 티어 +1.
		public static bool IsValidUpgrade(Table_ForgeRecipe.Row recipe)
		{
			Table_Equipment.Row source = Table_Equipment.Get(recipe.SourceItemID);
			Table_Equipment.Row result = Table_Equipment.Get(recipe.ResultItemID);
			if (source == null || result == null)
			{
				return false;
			}

			if (source.EquipSlotType != result.EquipSlotType || source.WeaponType != result.WeaponType)
			{
				return false;
			}

			return GetTier(recipe.ResultItemID) == GetTier(recipe.SourceItemID) + 1;
		}

		// 이 장비에서 이어지는 티어 올리기 조합법(갈래)을 buffer 에 채운다.
		public static void GetUpgradeRecipes(int sourceItemId, List<Table_ForgeRecipe.Row> buffer)
		{
			buffer.Clear();
			ensureIndex();

			List<Table_ForgeRecipe.Row> list;
			if (_bySource.TryGetValue(sourceItemId, out list) == true)
			{
				for (int i = 0; i < list.Count; i++)
				{
					buffer.Add(list[i]);
				}
			}
		}

		// 이 결과를 만드는 조합법(첫 행). 트리에서 하위 재료의 조합법을 찾을 때 쓴다. 없으면 null.
		public static Table_ForgeRecipe.Row FindRecipeByResult(int resultItemId)
		{
			Dictionary<int, Table_ForgeRecipe.Row>.Enumerator e = Table_ForgeRecipe.All().GetEnumerator();
			Table_ForgeRecipe.Row found = null;
			while (e.MoveNext() == true)
			{
				Table_ForgeRecipe.Row row = e.Current.Value;
				if (row.ResultItemID == resultItemId && (found == null || row.ID < found.ID))
				{
					found = row;
				}
			}

			return found;
		}

		// count 회분 재료를 buffer 에 채운다.
		public static void GetItemCosts(Table_ForgeRecipe.Row recipe, int count, List<ItemCost> buffer)
		{
			buffer.Clear();
			addItemCost(buffer, recipe.Mat1_ID, recipe.Mat1_Count, count);
			addItemCost(buffer, recipe.Mat2_ID, recipe.Mat2_Count, count);
			addItemCost(buffer, recipe.Mat3_ID, recipe.Mat3_Count, count);
			addItemCost(buffer, recipe.Mat4_ID, recipe.Mat4_Count, count);
			addItemCost(buffer, recipe.Mat5_ID, recipe.Mat5_Count, count);
			addItemCost(buffer, recipe.Mat6_ID, recipe.Mat6_Count, count);
			addItemCost(buffer, recipe.Mat7_ID, recipe.Mat7_Count, count);
		}

		// count 회분 재화를 buffer 에 채운다.
		public static void GetCurrencyCosts(Table_ForgeRecipe.Row recipe, int count, List<CurrencyCost> buffer)
		{
			buffer.Clear();
			addCurrencyCost(buffer, recipe.Cur1_ID, recipe.Cur1_Count, count);
			addCurrencyCost(buffer, recipe.Cur2_ID, recipe.Cur2_Count, count);
		}

		// 성공 확률(‰). 실패가 쌓일 때마다 FailBonus 씩 오르고 1000 에서 멈춘다. 재료 조합·기초 제작은 항상 1000.
		public static int GetSuccessRate(Table_ForgeRecipe.Row recipe, int failCount)
		{
			if (GetKind(recipe) != ForgeRecipeKind.Upgrade)
			{
				return RateMax;
			}

			int rate = recipe.SuccessRate + failCount * recipe.FailBonus;
			if (rate > RateMax)
			{
				return RateMax;
			}

			return (rate < 0) ? 0 : rate;
		}

		// 성공 확률 굴림 — 서버 전용.
		public static bool RollSuccess(int rate, IRandomSource rng)
		{
			if (rate >= RateMax)
			{
				return true;
			}

			return rng.Range(0, RateMax) < rate;
		}

		// ── 재련 ──────────────────────────────────────────────────────
		//
		// 지금 티어 장비의 품질을 새로 굴린다 (제작시스템 설계 4장). 비용은 그 장비의 제작법(1티어는 기초 제작법) 재료·재화에
		// 티어별 CostRate(%) 를 곱해 올림한다. 보호석을 넣으면 지금보다 낮게 나와도 품질을 지키고,
		// 재련석을 넣으면 구간 가중치에 StoneBonus 가 붙는다.

		public static Table_ForgeReforge.Row GetReforgeRow(int tier)
		{
			if (_reforgeByTier == null)
			{
				_reforgeByTier = new Dictionary<int, Table_ForgeReforge.Row>();
				Dictionary<int, Table_ForgeReforge.Row>.Enumerator e = Table_ForgeReforge.All().GetEnumerator();
				while (e.MoveNext() == true)
				{
					_reforgeByTier[e.Current.Value.Tier] = e.Current.Value;
				}
			}

			Table_ForgeReforge.Row row;
			_reforgeByTier.TryGetValue(tier, out row);
			return row;
		}

		// 재련 비용의 기준이 되는 제작법 — 그 장비를 결과로 내는 기초 제작·티어 올리기 제작법. 없으면 null.
		public static Table_ForgeRecipe.Row GetReforgeRecipe(int itemId)
		{
			Table_ForgeRecipe.Row recipe = FindRecipeByResult(itemId);
			ForgeRecipeKind kind = GetKind(recipe);
			if (kind == ForgeRecipeKind.Base || kind == ForgeRecipeKind.Upgrade)
			{
				return recipe;
			}

			return null;
		}

		public static ReforgeBlock GetReforgeBlock(int itemId, int quality)
		{
			if (GetReforgeRecipe(itemId) == null || GetReforgeRow(GetTier(itemId)) == null)
			{
				return ReforgeBlock.Invalid;
			}

			if (quality >= EquipmentQuality.Max)
			{
				return ReforgeBlock.MaxQuality;
			}

			return ReforgeBlock.None;
		}

		// 기본 비용(보호석·재련석 제외)을 buffer 에 채운다.
		public static void GetReforgeCosts(int itemId, List<ItemCost> items, List<CurrencyCost> currencies)
		{
			items.Clear();
			currencies.Clear();

			Table_ForgeRecipe.Row recipe = GetReforgeRecipe(itemId);
			Table_ForgeReforge.Row row = GetReforgeRow(GetTier(itemId));
			if (recipe == null || row == null)
			{
				return;
			}

			addRateItem(items, recipe.Mat1_ID, recipe.Mat1_Count, row.CostRate);
			addRateItem(items, recipe.Mat2_ID, recipe.Mat2_Count, row.CostRate);
			addRateItem(items, recipe.Mat3_ID, recipe.Mat3_Count, row.CostRate);
			addRateItem(items, recipe.Mat4_ID, recipe.Mat4_Count, row.CostRate);
			addRateItem(items, recipe.Mat5_ID, recipe.Mat5_Count, row.CostRate);
			addRateItem(items, recipe.Mat6_ID, recipe.Mat6_Count, row.CostRate);
			addRateItem(items, recipe.Mat7_ID, recipe.Mat7_Count, row.CostRate);
			addRateCurrency(currencies, recipe.Cur1_ID, recipe.Cur1_Count, row.CostRate);
			addRateCurrency(currencies, recipe.Cur2_ID, recipe.Cur2_Count, row.CostRate);
		}

		// 그 티어의 보호석·재련석 1회분. 행이 없으면 둘 다 0개.
		public static void GetReforgeStones(int itemId, out ItemCost protect, out ItemCost stone)
		{
			protect = new ItemCost();
			stone = new ItemCost();

			Table_ForgeReforge.Row row = GetReforgeRow(GetTier(itemId));
			if (row == null)
			{
				return;
			}

			protect.itemId = row.ProtectItemID;
			protect.count = row.ProtectCount;
			stone.itemId = row.StoneItemID;
			stone.count = row.StoneCount;
		}

		// 기본 비용 + 넣기로 한 보호석·재련석을 한 목록으로 — 보유 검사·차감용.
		public static void GetReforgeItemCosts(int itemId, bool useProtect, bool useStone, List<ItemCost> items, List<CurrencyCost> currencies)
		{
			GetReforgeCosts(itemId, items, currencies);

			ItemCost protect;
			ItemCost stone;
			GetReforgeStones(itemId, out protect, out stone);
			if (useProtect == true)
			{
				mergeItem(items, protect.itemId, protect.count);
			}

			if (useStone == true)
			{
				mergeItem(items, stone.itemId, stone.count);
			}
		}

		// 새 품질을 굴린다 — 서버 전용. rolled 는 굴린 값, 반환값은 적용할 품질(보호석이면 낮게 나와도 지금 품질).
		public static int RollReforge(int quality, bool useProtect, bool useStone, IRandomSource rng, out int rolled)
		{
			EquipmentRoll.TryRollQuality(rng, 0, useStone, out rolled);
			if (useProtect == true && rolled < quality)
			{
				return quality;
			}

			return rolled;
		}

		// ── 분해 환급 ─────────────────────────────────────────────────
		//
		// 티어 올리기 제작비의 일부를 돌려준다 (제작시스템 설계 7장). 쓴 내역을 저장하지 않고 테이블로 계산한다.
		//   그 장비를 결과로 내는 티어 올리기 조합법을 이전 장비 쪽으로 거슬러 올라가며 재료·재화를 합하고,
		//   합계 × DecomposeRefundRate 를 버림한다. 1티어 기초 제작비·재련비·실패로 잃은 재료는 돌려주지 않는다.

		// 환급분을 items·currencies 에 더한다 (같은 ID 는 합친다). 비우지 않으므로 일괄 분해 합계에 바로 쓴다.
		public static void AddDecomposeRefund(int itemId, List<ItemCost> items, List<CurrencyCost> currencies)
		{
			List<ItemCost> chainItems = null;
			List<CurrencyCost> chainCurrencies = null;

			// 사슬 길이는 티어 단계를 넘지 않는다 — 잘못된 데이터로 순환해도 멈추도록 횟수를 묶는다.
			int current = itemId;
			int steps = GetTier(itemId);
			for (int i = 0; i < steps; i++)
			{
				Table_ForgeRecipe.Row recipe = FindRecipeByResult(current);
				if (recipe == null || GetKind(recipe) != ForgeRecipeKind.Upgrade)
				{
					break;
				}

				if (chainItems == null)
				{
					chainItems = new List<ItemCost>(4);
					chainCurrencies = new List<CurrencyCost>(2);
				}

				mergeItem(chainItems, recipe.Mat1_ID, recipe.Mat1_Count);
				mergeItem(chainItems, recipe.Mat2_ID, recipe.Mat2_Count);
				mergeItem(chainItems, recipe.Mat3_ID, recipe.Mat3_Count);
				mergeItem(chainItems, recipe.Mat4_ID, recipe.Mat4_Count);
				mergeItem(chainItems, recipe.Mat5_ID, recipe.Mat5_Count);
				mergeItem(chainItems, recipe.Mat6_ID, recipe.Mat6_Count);
				mergeItem(chainItems, recipe.Mat7_ID, recipe.Mat7_Count);
				mergeCurrency(chainCurrencies, recipe.Cur1_ID, recipe.Cur1_Count);
				mergeCurrency(chainCurrencies, recipe.Cur2_ID, recipe.Cur2_Count);

				current = recipe.SourceItemID;
			}

			if (chainItems == null)
			{
				return;
			}

			for (int i = 0; i < chainItems.Count; i++)
			{
				mergeItem(items, chainItems[i].itemId, (int)(chainItems[i].count * EquipmentGrowthRules.DecomposeRefundRate));
			}

			for (int i = 0; i < chainCurrencies.Count; i++)
			{
				mergeCurrency(currencies, chainCurrencies[i].currency, (int)(chainCurrencies[i].amount * EquipmentGrowthRules.DecomposeRefundRate));
			}
		}

		// ── 내부 ──────────────────────────────────────────────────────

		private static void mergeItem(List<ItemCost> buffer, int itemId, int count)
		{
			if (itemId <= 0 || count <= 0)
			{
				return;
			}

			for (int i = 0; i < buffer.Count; i++)
			{
				if (buffer[i].itemId == itemId)
				{
					ItemCost sum = buffer[i];
					sum.count += count;
					buffer[i] = sum;
					return;
				}
			}

			ItemCost cost;
			cost.itemId = itemId;
			cost.count = count;
			buffer.Add(cost);
		}

		private static void mergeCurrency(List<CurrencyCost> buffer, EDT.Currency currency, int amount)
		{
			if (currency == EDT.Currency.None || amount <= 0)
			{
				return;
			}

			for (int i = 0; i < buffer.Count; i++)
			{
				if (buffer[i].currency == currency)
				{
					CurrencyCost sum = buffer[i];
					sum.amount += amount;
					buffer[i] = sum;
					return;
				}
			}

			CurrencyCost cost;
			cost.currency = currency;
			cost.amount = amount;
			buffer.Add(cost);
		}

		// 비율(%)을 곱해 올림한다. 0 이 되지 않게 최소 1.
		private static int applyRate(int amount, int rate)
		{
			int value = (amount * rate + 99) / 100;
			return (value < 1) ? 1 : value;
		}

		private static void addRateItem(List<ItemCost> buffer, int itemId, int amount, int rate)
		{
			if (itemId <= 0 || amount <= 0)
			{
				return;
			}

			mergeItem(buffer, itemId, applyRate(amount, rate));
		}

		private static void addRateCurrency(List<CurrencyCost> buffer, EDT.Currency currency, int amount, int rate)
		{
			if (currency == EDT.Currency.None || amount <= 0)
			{
				return;
			}

			mergeCurrency(buffer, currency, applyRate(amount, rate));
		}

		private static void ensureIndex()
		{
			if (_bySource != null)
			{
				return;
			}

			_bySource = new Dictionary<int, List<Table_ForgeRecipe.Row>>();
			Dictionary<int, Table_ForgeRecipe.Row>.Enumerator e = Table_ForgeRecipe.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_ForgeRecipe.Row row = e.Current.Value;
				if (row.SourceItemID <= 0)
				{
					continue;
				}

				List<Table_ForgeRecipe.Row> list;
				if (_bySource.TryGetValue(row.SourceItemID, out list) == false)
				{
					list = new List<Table_ForgeRecipe.Row>(2);
					_bySource.Add(row.SourceItemID, list);
				}

				list.Add(row);
			}
		}

		private static void addItemCost(List<ItemCost> buffer, int itemId, int amount, int count)
		{
			if (itemId <= 0 || amount <= 0)
			{
				return;
			}

			ItemCost cost;
			cost.itemId = itemId;
			cost.count = amount * count;
			buffer.Add(cost);
		}

		private static void addCurrencyCost(List<CurrencyCost> buffer, EDT.Currency currency, int amount, int count)
		{
			if (currency == EDT.Currency.None || amount <= 0)
			{
				return;
			}

			CurrencyCost cost;
			cost.currency = currency;
			cost.amount = amount * count;
			buffer.Add(cost);
		}
	}
}
