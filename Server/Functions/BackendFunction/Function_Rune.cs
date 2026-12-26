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

				string invalid = RuneRules.ValidateSlots(rune, req.slots);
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

		// 여러 룬의 강화 묶음을 요청 하나로 처리한다 — 한 번 읽고 한 번 저장한다.
		public Stream RuneLevelUp()
		{
			try
			{
				if (begin(out GrowthStepsRequest req, out RuneDto rune, out CurrencyDto currency, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				// 정상 클라는 합계 MaxCount 번까지만 모으므로 대상도 그보다 많을 수 없다.
				if (req.steps == null || req.steps.Length > GrowthStepsRequest.MaxCount)
				{
					return FuncResult.Error("invalid steps");
				}

				int[] levels = new int[req.steps.Length];
				int remaining = GrowthStepsRequest.MaxCount;
				List<CurrencyCost> spent = new List<CurrencyCost>(2);
				List<CurrencyCost> costs = new List<CurrencyCost>(2);
				bool isEquippedChanged = false;
				for (int i = 0; i < req.steps.Length; i++)
				{
					GrowthStepDto step = req.steps[i];
					OwnedRuneDto target = (step != null) ? RuneRules.Find(rune, (int)step.key) : null;
					if (target == null)
					{
						levels[i] = -1;
						continue;
					}

					// 레벨이 어긋났으면(앞 묶음 부분 적용 등) 바꾸지 않고 현재 상태로 맞추게 한다.
					int count = (target.level == step.fromLevel) ? Math.Min(step.count, remaining) : 0;
					for (int j = 0; j < count; j++)
					{
						if (RuneRules.GetLevelUpBlock(target, getAmount(currency, RuneRules.LevelUpCurrency)) != RuneLevelUpBlock.None)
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

						remaining--;
						CurrencyUtil.AddCosts(spent, costs);
						isEquippedChanged |= isEquipped(rune, target.runeId);
					}

					levels[i] = target.level;
				}

				if (spent.Count > 0)
				{
					string saveErr = saveGrowth(rune, currency, isEquippedChanged);
					if (saveErr != null)
					{
						return FuncResult.Error(saveErr);
					}
				}

				GrowthStepsResponse response = new GrowthStepsResponse();
				response.success = true;
				response.levels = levels;
				response.spent = CurrencyUtil.ToSpentDto(spent);
				return FuncResult.Json(response);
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

		// RuneSummon — 1회 · 10회 소환 (스킬성장 설계 4.6). 소환권이 횟수만큼 있으면 소환권을, 아니면 루비, 루비도 모자라면 다이아를 쓴다.
		// 추첨은 클라와 같은 공유 규칙(RuneSummonRules)으로 서버가 한다.
		public Stream RuneSummon()
		{
			try
			{
				if (begin(out RuneSummonRequest req, out RuneDto rune, out CurrencyDto currency, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				int tickets = getAmount(currency, RuneSummonRules.TicketCurrency);
				int ruby = getAmount(currency, RuneSummonRules.RubyCurrency);
				if (RuneSummonRules.GetPayment(req.count, tickets, ruby, out EDT.Currency payCurrency, out int price) == false)
				{
					return FuncResult.Error("invalid summon count: " + req.count);
				}

				List<CurrencyCost> costs = new List<CurrencyCost>(1);
				CurrencyCost cost;
				cost.currency = payCurrency;
				cost.amount = price;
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

		private static bool isEquipped(RuneDto rune, int runeId)
		{
			return rune.slots != null && rune.slots.Contains(runeId) == true;
		}

		// 룬·재화 원자 저장. 장착 중인 룬이 바뀌었으면 전투력이 달라지므로 랭킹도 갱신한다. 실패하면 원인을, 성공하면 null 을 돌려준다.
		private static string saveGrowth(RuneDto rune, CurrencyDto currency, bool isEquippedChanged)
		{
			List<TransactionValue> tx = new List<TransactionValue>();
			tx.Add(TransactionValue.SetUpdate("USER_RUNE", new Where(), toParam(rune)));
			tx.Add(TransactionValue.SetUpdate("USER_CURRENCY", new Where(), toParam(currency)));

			var txResult = Backend.GameData.TransactionWriteV2(tx);
			if (!txResult.IsSuccess())
			{
				return "Transaction failed: " + txResult.GetErrorCode();
			}

			if (isEquippedChanged == true)
			{
				RankOps.Refresh(null, null, null, rune, null, null);
			}

			return null;
		}

		// 원자 저장 후 응답 — 룬 최종 상태와 차감량.
		private static Stream commit(RuneDto rune, CurrencyDto currency, List<CurrencyCost> costs, OwnedRuneDto changed)
		{
			string err = saveGrowth(rune, currency, isEquipped(rune, changed.runeId));
			if (err != null)
			{
				return FuncResult.Error(err);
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
