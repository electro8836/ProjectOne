using System.Collections.Generic;
using System.IO;
using BackEnd;
using LitJson;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ProjectOne.Shared;

namespace BackendFunction
{
	// 펑션 응답 직렬화 공용 헬퍼 — 모든 핸들러가 공유.
	public static class FuncResult
	{
		// 에러 응답. StringToStream 으로 원문 그대로 반환(JsonToStream 은 문자열을 한 번 더 직렬화해 이중 인코딩됨).
		public static Stream Error(string err)
		{
			JObject error = new JObject();
			error.Add("status", "fail");
			error.Add("error", err);
			return Backend.StringToStream(error.ToString());
		}

		// 성공/일반 객체 응답. 클라는 GetReturnValueByUnmarshall() 로 이 JSON 문자열을 그대로 받는다.
		public static Stream Json(object payload)
		{
			return Backend.StringToStream(JsonConvert.SerializeObject(payload));
		}
	}

	// 인벤토리 DTO 공용 조작 — 소모 아이템 차감(지식의 서·상자 열쇠 등).
	public static class InventoryUtil
	{
		// 보유 수량이 충분하면 차감하고 true. 0 이 되면 항목을 지운다.
		public static bool TrySpendItem(InventoryDto inventory, int itemId, int count)
		{
			for (int i = 0; i < inventory.items.Count; i++)
			{
				OwnedItemDto item = inventory.items[i];
				if (item != null && item.itemId == itemId)
				{
					if (item.count < count)
					{
						return false;
					}

					item.count -= count;
					if (item.count <= 0)
					{
						inventory.items.RemoveAt(i);
					}

					return true;
				}
			}

			return false;
		}

		// 스택 아이템을 더한다 — 분해 환급 재료.
		public static void AddItems(InventoryDto inventory, List<ItemCost> items)
		{
			for (int i = 0; i < items.Count; i++)
			{
				addItem(inventory, items[i].itemId, items[i].count);
			}
		}

		// 응답용 DTO 배열로 바꾼다.
		public static OwnedItemDto[] ToItemDto(List<ItemCost> items)
		{
			OwnedItemDto[] result = new OwnedItemDto[items.Count];
			for (int i = 0; i < items.Count; i++)
			{
				OwnedItemDto item = new OwnedItemDto();
				item.itemId = items[i].itemId;
				item.count = items[i].count;
				result[i] = item;
			}

			return result;
		}

		private static void addItem(InventoryDto inventory, int itemId, int count)
		{
			for (int i = 0; i < inventory.items.Count; i++)
			{
				OwnedItemDto item = inventory.items[i];
				if (item != null && item.itemId == itemId)
				{
					item.count += count;
					return;
				}
			}

			OwnedItemDto added = new OwnedItemDto();
			added.itemId = itemId;
			added.count = count;
			inventory.items.Add(added);
		}
	}

	// 재화 DTO 공용 조작 — 성장 비용 차감.
	public static class CurrencyUtil
	{
		// 보유량 — 가진 적 없는 재화면 0.
		public static int GetAmount(CurrencyDto currency, EDT.Currency type)
		{
			CurrencyAmountDto owned = find(currency, (int)type);
			return (owned != null) ? owned.amount : 0;
		}

		// 전부 충분할 때만 차감하고 true — 부분 차감이 남지 않도록 검사를 먼저 끝낸다.
		// 같은 재화가 두 번 나올 수 있어(ReqMainCurrency 와 ReqCurrency_1·2 가 같은 재화일 때) 재화별 합계로 검사한다.
		public static bool TrySpendAll(CurrencyDto currency, List<CurrencyCost> costs)
		{
			for (int i = 0; i < costs.Count; i++)
			{
				int required = 0;
				for (int j = 0; j < costs.Count; j++)
				{
					if (costs[j].currency == costs[i].currency)
					{
						required += costs[j].amount;
					}
				}

				CurrencyAmountDto owned = find(currency, (int)costs[i].currency);
				if (owned == null || owned.amount < required)
				{
					return false;
				}
			}

			for (int i = 0; i < costs.Count; i++)
			{
				find(currency, (int)costs[i].currency).amount -= costs[i].amount;
			}

			return true;
		}

		// 재화를 더한다 (분해 환급). 아직 가진 적 없는 재화면 항목을 새로 만든다. 보유 상한을 넘친 만큼은 버린다.
		public static void AddAll(CurrencyDto currency, List<CurrencyCost> gains)
		{
			for (int i = 0; i < gains.Count; i++)
			{
				CurrencyAmountDto owned = find(currency, (int)gains[i].currency);
				if (owned == null)
				{
					owned = new CurrencyAmountDto();
					owned.currencyId = (int)gains[i].currency;
					currency.amounts.Add(owned);
				}

				owned.amount = CurrencyRules.Clamp(gains[i].currency, owned.amount, gains[i].amount);
			}
		}

		// 1회분 비용을 재화별 합계에 더한다 — 묶음 강화의 차감 합계(응답 spent).
		public static void AddCosts(List<CurrencyCost> sum, List<CurrencyCost> costs)
		{
			for (int i = 0; i < costs.Count; i++)
			{
				int index = -1;
				for (int j = 0; j < sum.Count; j++)
				{
					if (sum[j].currency == costs[i].currency)
					{
						index = j;
						break;
					}
				}

				if (index < 0)
				{
					sum.Add(costs[i]);
					continue;
				}

				CurrencyCost total = sum[index];
				total.amount += costs[i].amount;
				sum[index] = total;
			}
		}

		// 차감 합계를 응답용 DTO 배열로 바꾼다.
		public static CurrencyAmountDto[] ToSpentDto(List<CurrencyCost> costs)
		{
			CurrencyAmountDto[] result = new CurrencyAmountDto[costs.Count];
			for (int i = 0; i < costs.Count; i++)
			{
				CurrencyAmountDto spent = new CurrencyAmountDto();
				spent.currencyId = (int)costs[i].currency;
				spent.amount = costs[i].amount;
				result[i] = spent;
			}

			return result;
		}

		private static CurrencyAmountDto find(CurrencyDto currency, int currencyId)
		{
			for (int i = 0; i < currency.amounts.Count; i++)
			{
				CurrencyAmountDto entry = currency.amounts[i];
				if (entry != null && entry.currencyId == currencyId)
				{
					return entry;
				}
			}

			return null;
		}
	}

	// 내 도메인 행(유저당 1행) 조회 공용 헬퍼 — Data 컬럼의 DTO JSON 을 읽는다.
	public static class MyData
	{
		// 트랜잭션 읽기 한 번에 담을 수 있는 테이블 수(뒤끝 제한).
		private const int MaxPreloadTables = 10;

		// 한 번에 읽어 둔 행. GetRow 가 꺼내 쓰면 지운다 — 저장한 뒤 다시 읽을 때 옛 값을 받지 않게 한다.
		private static readonly Dictionary<string, JsonData> _preloaded = new Dictionary<string, JsonData>();

		// 내 계정의 owner_inDate — 이 호출에서 처음 읽은 내 행에서 얻는다. 펑션 안에서는 Backend.UserInDate 가 쓸 수 없는 값이다.
		private static string _ownerInDate;

		// 펑션 호출마다 처음에 비운다 — 워밍 컨테이너는 앞 호출(다른 유저일 수 있다)의 정적 상태를 물려받는다.
		public static void ClearPreloaded()
		{
			_preloaded.Clear();
			_ownerInDate = null;
		}

		public static bool IsPreloaded(string tableName)
		{
			return _preloaded.ContainsKey(tableName);
		}

		// 여러 테이블의 내 행을 한 번의 요청으로 읽어 둔다. 하나씩 읽으면 테이블마다 왕복 시간이 들고, 그 시간도 요금이다.
		// 행이 없는 테이블이 하나라도 있으면 요청 전체가 실패한다. 그때는 false — GetRow 가 평소처럼 하나씩 읽는다.
		// 이 호출에서 아직 아무것도 읽지 않았으면 첫 테이블만 따로 읽어 계정을 알아낸다.
		public static bool Preload(List<string> tables)
		{
			int first = 0;
			if (_ownerInDate == null)
			{
				if (GetRow(tables[0], out JsonData firstRow, out string err) == false || firstRow == null)
				{
					return false;
				}

				_preloaded[tables[0]] = firstRow;
				first = 1;
				if (_ownerInDate == null)
				{
					return false;
				}
			}

			for (int start = first; start < tables.Count; start += MaxPreloadTables)
			{
				int count = System.Math.Min(tables.Count - start, MaxPreloadTables);
				PlayerDataTransactionRead read = new PlayerDataTransactionRead();
				for (int i = 0; i < count; i++)
				{
					read.AddGetOtherLatestData(tables[start + i], _ownerInDate);
				}

				var readResult = Backend.PlayerData.TransactionRead(read);
				if (!readResult.IsSuccess())
				{
					return false;
				}

				// 결과는 담은 순서대로 온다.
				JsonData json = readResult.GetFlattenJSON();
				JsonData rows = (json.ContainsKey("Responses") == true) ? json["Responses"] : null;
				if (rows == null || rows.Count != count)
				{
					return false;
				}

				for (int i = 0; i < count; i++)
				{
					if (rows[i].ContainsKey("owner_inDate") == false || rows[i]["owner_inDate"].ToString() != _ownerInDate)
					{
						return false;
					}

					_preloaded[tables[start + i]] = rows[i];
				}
			}

			return true;
		}

		// 내 행 하나. 행이 없으면 row 가 null 이고, 조회 자체가 실패하면 false.
		public static bool GetRow(string tableName, out JsonData row, out string err)
		{
			err = null;
			if (_preloaded.Remove(tableName, out row) == true)
			{
				return true;
			}

			var getResult = Backend.GameData.GetMyData(tableName, new Where());
			if (!getResult.IsSuccess())
			{
				err = tableName + " Get Failed: " + getResult.GetErrorCode();
				return false;
			}

			JsonData rows = getResult.FlattenRows();
			row = (rows.Count > 0) ? rows[0] : null;
			if (row != null && row.ContainsKey("owner_inDate") == true)
			{
				_ownerInDate = row["owner_inDate"].ToString();
			}

			return true;
		}

		// 행이 없으면 실패 — GetUserData 가 로그인 시 먼저 ensure 한다.
		public static bool Load<T>(string tableName, out T data, out string err) where T : class, new()
		{
			data = null;
			if (GetRow(tableName, out JsonData row, out err) == false)
			{
				return false;
			}

			if (row == null)
			{
				err = tableName + " row not found";
				return false;
			}

			data = JsonConvert.DeserializeObject<T>(row["Data"].ToString());
			if (data == null)
			{
				data = new T();
			}

			err = null;
			return true;
		}

		// 저장용 Param — DTO 를 "Data" 컬럼 JSON 으로 싣는다.
		public static Param ToParam(object dto)
		{
			Param param = new Param();
			param.Add("Data", JsonConvert.SerializeObject(dto));
			return param;
		}
	}
}
