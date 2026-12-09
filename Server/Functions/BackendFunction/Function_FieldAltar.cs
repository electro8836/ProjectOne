using System;
using System.Collections.Generic;
using System.IO;
using BackEnd;
using EDT;
using Newtonsoft.Json;
using ProjectOne.Shared;

namespace BackendFunction
{
	// 제단 (월드진행 설계 10장) — 활성화(인장 차감 + 판 발급)와 판 정산(성공 판정 · 단계 개방 · 단계 보상).
	//
	// 판은 USER_FIELD 의 altarRun 하나다. 정산 전 판이 남아 있어도 다음 활성화가 덮는다 — 그 판의 인장은 유실된다(허용).
	public class FieldAltarFunctions
	{
		public Stream FieldAltarStart()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				if (QuestOps.CheckUnlocked(UnlockContent.Altar, out string lockErr) == false)
				{
					return FuncResult.Error(lockErr);
				}

				FieldAltarStartRequest req = parse<FieldAltarStartRequest>();
				Table_FieldAltar.Row altar = (req != null) ? Table_FieldAltar.Get(req.altarId) : null;
				if (altar == null)
				{
					return FuncResult.Error("invalid altar");
				}

				if (MyData.Load("USER_FIELD", out FieldSessionDto field, out string fieldErr) == false)
				{
					return FuncResult.Error(fieldErr);
				}

				if (MyData.Load("USER_CURRENCY", out CurrencyDto currency, out string curErr) == false)
				{
					return FuncResult.Error(curErr);
				}

				FieldRoomRules.EnsureDefaults(field);
				if (FieldAltarRules.CanStart(field, altar, req.stage) == false)
				{
					return FuncResult.Error("altar stage locked " + req.altarId + " " + req.stage);
				}

				List<CurrencyCost> costs = new List<CurrencyCost>();
				CurrencyCost seal = new CurrencyCost();
				seal.currency = altar.ActivateCurrency;
				seal.amount = FieldAltarRules.SealCost;
				costs.Add(seal);
				if (CurrencyUtil.TrySpendAll(currency, costs) == false)
				{
					return FuncResult.Error("not enough seal " + altar.ActivateCurrency);
				}

				field.altarRunCounter++;
				FieldAltarRunDto run = new FieldAltarRunDto();
				run.runId = field.altarRunCounter;
				run.altarId = altar.ID;
				run.stage = req.stage;
				run.startUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
				field.altarRun = run;

				List<TransactionValue> tx = new List<TransactionValue>();
				tx.Add(TransactionValue.SetUpdate("USER_FIELD", new Where(), MyData.ToParam(field)));
				tx.Add(TransactionValue.SetUpdate("USER_CURRENCY", new Where(), MyData.ToParam(currency)));
				var txResult = Backend.GameData.TransactionWriteV2(tx);
				if (!txResult.IsSuccess())
				{
					return FuncResult.Error("Transaction failed: " + txResult.GetErrorCode());
				}

				FieldAltarStartResponse response = new FieldAltarStartResponse();
				response.success = true;
				response.run = run;
				response.spent = CurrencyUtil.ToSpentDto(costs);
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// 판 정산 — 한 판에 한 번. 처치 수가 판에서 나올 수 없는 값이면 실패로 정산한다(보상 없음).
		public Stream FieldAltarSettle()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				FieldAltarSettleRequest req = parse<FieldAltarSettleRequest>();
				if (req == null)
				{
					return FuncResult.Error("req parse failed");
				}

				if (MyData.Load("USER_FIELD", out FieldSessionDto field, out string fieldErr) == false)
				{
					return FuncResult.Error(fieldErr);
				}

				FieldAltarRunDto run = field.altarRun;
				if (run == null || run.runId != req.runId || run.settled == true)
				{
					return FuncResult.Error("invalid altar run " + req.runId);
				}

				Table_FieldAltar.Row altar = Table_FieldAltar.Get(run.altarId);
				Table_FieldAltarStage.Row stage = FieldAltarRules.FindStage(run.altarId, run.stage);
				if (altar == null || stage == null)
				{
					return FuncResult.Error("altar data missing " + run.altarId + " " + run.stage);
				}

				FieldRoomRules.EnsureDefaults(field);
				run.settled = true;

				long elapsedMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - run.startUnixMs;
				bool validCount = req.killCount >= 0 && req.killCount <= FieldAltarRules.GetMaxKills(altar, stage);
				bool cleared = validCount == true && FieldAltarRules.IsSuccess(altar, stage, req.killCount, req.targetDestroyed, elapsedMs);

				FieldAltarSettleResponse response = new FieldAltarSettleResponse();
				response.success = true;
				response.cleared = cleared;

				if (cleared == false)
				{
					string saveErr = saveField(field);
					if (saveErr != null)
					{
						return FuncResult.Error(saveErr);
					}

					response.altar = FieldAltarRules.GetAltar(field, altar.ID);
					if (validCount == false)
					{
						response.error = "kill count out of range " + req.killCount;
					}

					return FuncResult.Json(response);
				}

				response.newStageOpened = FieldAltarRules.OpenNext(field, altar, run.stage);

				// 제단 완료 의뢰 — 보상과 같은 트랜잭션으로 저장한다.
				if (MercenaryOps.Load(out MercenaryDto mercenary, out string mercenaryErr) == false)
				{
					return FuncResult.Error(mercenaryErr);
				}

				TransactionValue mercenaryTx = null;
				if (ContractRules.AddProgress(mercenary, ContractTargetType.AltarClear, 1) == true)
				{
					mercenaryTx = MercenaryOps.ToUpdate(mercenary);
				}

				int bonus = FieldAltarRules.GetCurrencyBonusPermille(altar, stage, req.killCount);
				FieldRewardResult granted = FieldRewardGrant.Grant(stage.RewardGroupID, bonus, field, mercenaryTx, out string grantErr);
				if (granted == null)
				{
					return FuncResult.Error(grantErr);
				}

				response.altar = FieldAltarRules.GetAltar(field, altar.ID);
				response.rewards = granted.rewards;
				response.equipments = granted.equipments;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// ── 공통 ──────────────────────────────────────────────────────

		private static T parse<T>() where T : class
		{
			if (Backend.HasKey("req") == false)
			{
				return null;
			}

			return JsonConvert.DeserializeObject<T>(Backend.Content["req"].ToString());
		}

		private static string saveField(FieldSessionDto field)
		{
			var updateResult = Backend.GameData.Update("USER_FIELD", new Where(), MyData.ToParam(field));
			if (!updateResult.IsSuccess())
			{
				return "USER_FIELD update failed: " + updateResult.GetErrorCode();
			}

			return null;
		}
	}
}
