using System;
using System.Collections.Generic;
using System.IO;
using BackEnd;
using EDT;
using Newtonsoft.Json;
using ProjectOne.Shared;

namespace BackendFunction
{
	// 룬 — 슬롯 저장, 강화(묶음), 성급 승급, 소환 (스킬성장 설계 4.6 · 6 · 7장). 판정·비용은 클라와 같은 공유 규칙(RuneRules)으로 한다.
	//
	// 강화·승급·소환은 재화 차감 + 룬 상태 변경이라 RUNE·CURRENCY 를 트랜잭션 하나로 저장한다.
	// 장착 룬의 강화도·성급은 전투력에 들어가므로 저장 뒤 랭킹을 갱신한다.
	public class RuneFunctions
	{
		// 강화 묶음 1회 요청의 최대 횟수 — 서버 처리 시간을 묶어 둔다.
		private const int MaxLevelUpCount = 100;

		// SaveRuneSlots — 슬롯 최종 상태를 서버 보유 목록으로 검증하고 슬롯만 교체한다(설계 7.3).
		// 하나라도 규칙을 어기면 아무것도 저장하지 않는다 — 클라가 dirty 를 되살려 다음에 재전송한다.
		public Stream SaveRuneSlots()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				if (Backend.HasKey("req") == false)
				{
					return FuncResult.Error("req key is not exist");
				}

				SaveRuneSlotsRequest req = JsonConvert.DeserializeObject<SaveRuneSlotsRequest>(Backend.Content["req"].ToString());
				if (req == null || req.slots == null)
				{
					return FuncResult.Error("req parse failed");
				}

				if (MyData.Load("USER_RUNE", out RuneDto rune, out string runeErr) == false)
				{
					return FuncResult.Error(runeErr);
				}

				// 5·6번째 칸은 용병 계급이 연다 (스킬성장 설계 7.4)
				if (MercenaryOps.Load(out MercenaryDto mercenary, out string mercenaryErr) == false)
				{
					return FuncResult.Error(mercenaryErr);
				}

				int unlocked = RuneRules.GetUnlockedSlotCount(MercenaryRules.GetRank(mercenary));
				string invalid = RuneRules.ValidateSlots(rune, req.slots, unlocked);
				if (invalid != null)
				{
					return FuncResult.Error("invalid slots: " + invalid);
				}

				rune.slots = new List<int>(req.slots);

				var updateResult = Backend.GameData.Update("USER_RUNE", new Where(), toParam(rune));
				if (!updateResult.IsSuccess())
				{
					return FuncResult.Error("USER_RUNE Update Failed: " + updateResult.GetErrorCode());
				}

				// 장착한 룬만 전투력에 들어간다.
				RankOps.Refresh(null, null, null, rune, null, null);

				SaveRuneSlotsResponse response = new SaveRuneSlotsResponse();
				response.success = true;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		public Stream RuneLevelUp()
		{
			try
			{
				if (begin(out RuneLevelUpRequest req, out RuneDto rune, out CurrencyDto currency, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				OwnedRuneDto target = RuneRules.Find(rune, req.runeId);
				if (target == null)
				{
					return FuncResult.Error("rune not owned: " + req.runeId);
				}

				// 강화도가 어긋났으면(앞 묶음 부분 적용 등) 바꾸지 않고 현재 상태로 맞추게 한다.
				List<CurrencyCost> spent = new List<CurrencyCost>(1);
				if (target.level != req.fromLevel || req.count <= 0)
				{
					return respond(spent, target);
				}

				int count = (req.count < MaxLevelUpCount) ? req.count : MaxLevelUpCount;
				List<CurrencyCost> costs = new List<CurrencyCost>(1);
				for (int i = 0; i < count; i++)
				{
					int have = getAmount(currency, RuneRules.LevelUpCurrency);
					if (RuneRules.GetLevelUpBlock(target, have) != RuneLevelUpBlock.None)
					{
						break;
					}

					costs.Clear();
					CurrencyCost cost;
					cost.currency = RuneRules.LevelUpCurrency;
					cost.amount = RuneRules.ApplyLevelUp(target);
					costs.Add(cost);

					if (CurrencyUtil.TrySpendAll(currency, costs) == false)
					{
						target.level -= 1;
						break;
					}

					CurrencyUtil.AddCosts(spent, costs);
				}

				if (spent.Count == 0)
				{
					return respond(spent, target);
				}

				return commit(rune, currency, spent, target);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		public Stream RunePromote()
		{
			try
			{
				if (begin(out RunePromoteRequest req, out RuneDto rune, out CurrencyDto currency, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				OwnedRuneDto target = RuneRules.Find(rune, req.runeId);
				if (target == null)
				{
					return FuncResult.Error("rune not owned: " + req.runeId);
				}

				RunePromoteBlock block = RuneRules.GetPromoteBlock(target, getAmount(currency, RuneRules.PromoteCurrency));
				if (block != RunePromoteBlock.None)
				{
					return FuncResult.Error("cannot promote: " + block);
				}

				List<CurrencyCost> costs = new List<CurrencyCost>(1);
				CurrencyCost cost;
				cost.currency = RuneRules.PromoteCurrency;
				cost.amount = RuneRules.ApplyPromote(target);
				if (cost.amount > 0)
				{
					costs.Add(cost);
				}

				if (CurrencyUtil.TrySpendAll(currency, costs) == false)
				{
					return FuncResult.Error("not enough currency");
				}

				return commit(rune, currency, costs, target);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// RuneSummon — 1회 · 10회 소환 (스킬성장 설계 4.6). 소환권이 횟수만큼 있으면 소환권을, 아니면 다이아를 쓴다.
		// 추첨은 클라와 같은 공유 규칙(RuneSummonRules)으로 서버가 한다.
		public Stream RuneSummon()
		{
			try
			{
				if (begin(out RuneSummonRequest req, out RuneDto rune, out CurrencyDto currency, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				int dia = RuneSummonRules.GetDiaPrice(req.count);
				if (dia <= 0)
				{
					return FuncResult.Error("invalid summon count: " + req.count);
				}

				List<CurrencyCost> costs = new List<CurrencyCost>(1);
				CurrencyCost cost;
				if (getAmount(currency, RuneSummonRules.TicketCurrency) >= req.count)
				{
					cost.currency = RuneSummonRules.TicketCurrency;
					cost.amount = req.count;
				}
				else
				{
					cost.currency = RuneSummonRules.DiaCurrency;
					cost.amount = dia;
				}

				costs.Add(cost);
				if (CurrencyUtil.TrySpendAll(currency, costs) == false)
				{
					return FuncResult.Error("not enough currency");
				}

				ServerRandomSource rng = new ServerRandomSource();
				int[] runeIds = new int[req.count];
				for (int i = 0; i < req.count; i++)
				{
					int runeId = RuneSummonRules.Roll(rng);
					if (runeId <= 0)
					{
						return FuncResult.Error("summon rolled nothing");
					}

					RuneRules.ApplyGrant(rune, runeId, 1);
					runeIds[i] = runeId;
				}

				List<TransactionValue> tx = new List<TransactionValue>();
				tx.Add(TransactionValue.SetUpdate("USER_RUNE", new Where(), toParam(rune)));
				tx.Add(TransactionValue.SetUpdate("USER_CURRENCY", new Where(), toParam(currency)));
				var txResult = Backend.GameData.TransactionWriteV2(tx);
				if (!txResult.IsSuccess())
				{
					return FuncResult.Error("Transaction failed: " + txResult.GetErrorCode());
				}

				RuneSummonResponse response = new RuneSummonResponse();
				response.success = true;
				response.runeIds = runeIds;
				response.spent = CurrencyUtil.ToSpentDto(costs);
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// ── 공용 ──────────────────────────────────────────────────────

		// 테이블 로드 → 요청 파싱 → RUNE·CURRENCY 로드.
		private static bool begin<T>(out T req, out RuneDto rune, out CurrencyDto currency, out string err) where T : class
		{
			req = null;
			rune = null;
			currency = null;

			if (GameData.EnsureLoaded(out err) == false)
			{
				return false;
			}

			if (Backend.HasKey("req") == false)
			{
				err = "req key is not exist";
				return false;
			}

			req = JsonConvert.DeserializeObject<T>(Backend.Content["req"].ToString());
			if (req == null)
			{
				err = "req parse failed";
				return false;
			}

			if (MyData.Load("USER_RUNE", out rune, out err) == false)
			{
				return false;
			}

			return MyData.Load("USER_CURRENCY", out currency, out err);
		}

		// 원자 저장 후 응답 — 룬 최종 상태와 차감량. 장착 중인 룬이면 전투력이 바뀐다.
		private static Stream commit(RuneDto rune, CurrencyDto currency, List<CurrencyCost> costs, OwnedRuneDto changed)
		{
			List<TransactionValue> tx = new List<TransactionValue>();
			tx.Add(TransactionValue.SetUpdate("USER_RUNE", new Where(), toParam(rune)));
			tx.Add(TransactionValue.SetUpdate("USER_CURRENCY", new Where(), toParam(currency)));

			var txResult = Backend.GameData.TransactionWriteV2(tx);
			if (!txResult.IsSuccess())
			{
				return FuncResult.Error("Transaction failed: " + txResult.GetErrorCode());
			}

			if (rune.slots != null && rune.slots.Contains(changed.runeId) == true)
			{
				RankOps.Refresh(null, null, null, rune, null, null);
			}

			return respond(costs, changed);
		}

		private static Stream respond(List<CurrencyCost> costs, OwnedRuneDto changed)
		{
			RuneGrowthResponse response = new RuneGrowthResponse();
			response.success = true;
			response.rune = changed;
			response.spent = CurrencyUtil.ToSpentDto(costs);
			return FuncResult.Json(response);
		}

		// 보유 재화 수량. 항목이 없으면 0.
		private static int getAmount(CurrencyDto currency, EDT.Currency type)
		{
			for (int i = 0; i < currency.amounts.Count; i++)
			{
				if (currency.amounts[i] != null && currency.amounts[i].currencyId == (int)type)
				{
					return currency.amounts[i].amount;
				}
			}

			return 0;
		}

		private static Param toParam(object dto)
		{
			Param param = new Param();
			param.Add("Data", JsonConvert.SerializeObject(dto));
			return param;
		}
	}
}
