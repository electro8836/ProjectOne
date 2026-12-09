using System;
using System.Collections.Generic;
using System.IO;
using BackEnd;
using EDT;
using Newtonsoft.Json;
using ProjectOne.Shared;

namespace BackendFunction
{
	// 용병단 공용 조작 — 로그인(빈 칸 채우기)·처치 배치 정산·제단 정산 경로가 같이 쓴다.
	// 규칙은 클라와 같은 ContractRules 다.
	public static class MercenaryOps
	{
		public static bool Load(out MercenaryDto dto, out string err)
		{
			if (MyData.Load("USER_MERCENARY", out dto, out err) == false)
			{
				return false;
			}

			if (dto.contracts == null)
			{
				dto.contracts = new List<ContractSlotDto>();
			}

			return true;
		}

		public static TransactionValue ToUpdate(MercenaryDto dto)
		{
			Param param = new Param();
			param.Add("Data", JsonConvert.SerializeObject(dto));
			return TransactionValue.SetUpdate("USER_MERCENARY", new Where(), param);
		}

		public static string Save(MercenaryDto dto)
		{
			Param param = new Param();
			param.Add("Data", JsonConvert.SerializeObject(dto));
			var updateResult = Backend.GameData.Update("USER_MERCENARY", new Where(), param);
			if (!updateResult.IsSuccess())
			{
				return "USER_MERCENARY update failed: " + updateResult.GetErrorCode();
			}

			return null;
		}
	}

	// 의뢰 게시판 — 보고(보상 지급 + 칸 새로 뽑기), 교체(무료 횟수 또는 다이아).
	public class MercenaryFunctions
	{
		public Stream ContractReport()
		{
			try
			{
				if (begin(out ContractReportRequest req, out MercenaryDto mercenary, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				if (QuestOps.CheckUnlocked(UnlockContent.Mercenary, out string lockErr) == false)
				{
					return FuncResult.Error(lockErr);
				}

				if (ContractRules.IsValidSlot(mercenary, req.slot) == false)
				{
					return FuncResult.Error("invalid slot " + req.slot);
				}

				ContractSlotDto slot = mercenary.contracts[req.slot];
				if (ContractRules.IsComplete(slot) == false)
				{
					return FuncResult.Error("contract not complete: " + slot.contractId + " (" + slot.progress + ")");
				}

				if (MyData.Load("USER_INVENTORY", out InventoryDto inventory, out string invErr) == false)
				{
					return FuncResult.Error(invErr);
				}

				if (MyData.Load("USER_CURRENCY", out CurrencyDto currency, out string curErr) == false)
				{
					return FuncResult.Error(curErr);
				}

				// 의뢰 보상은 고정값이다 — 보너스를 곱하지 않는다(0‰).
				Table_Contract.Row row = Table_Contract.Get(slot.contractId);
				RewardApplier applier = new RewardApplier(inventory, currency);
				ServerRandomSource random = new ServerRandomSource();
				if (row.RewardGroupID > 0)
				{
					List<RolledReward> rolled = new List<RolledReward>();
					RewardRoller.Roll(row.RewardGroupID, 0, random, rolled, null);
					applier.ApplyAll(rolled);
				}

				ContractRules.Redraw(mercenary, req.slot, random);
				ContractRules.FillSlots(mercenary, random);

				List<TransactionValue> tx = new List<TransactionValue>();
				tx.Add(MercenaryOps.ToUpdate(mercenary));
				tx.Add(TransactionValue.SetUpdate("USER_INVENTORY", new Where(), toParam(inventory)));
				tx.Add(TransactionValue.SetUpdate("USER_CURRENCY", new Where(), toParam(currency)));

				var txResult = Backend.GameData.TransactionWriteV2(tx);
				if (!txResult.IsSuccess())
				{
					return FuncResult.Error("Transaction failed: " + txResult.GetErrorCode());
				}

				ContractReportResponse response = new ContractReportResponse();
				response.success = true;
				response.mercenary = mercenary;
				response.rewards = applier.Granted;
				response.equipments = applier.Equipments;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		public Stream ContractSwap()
		{
			try
			{
				if (begin(out ContractSwapRequest req, out MercenaryDto mercenary, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				if (QuestOps.CheckUnlocked(UnlockContent.Mercenary, out string lockErr) == false)
				{
					return FuncResult.Error(lockErr);
				}

				if (ContractRules.IsValidSlot(mercenary, req.slot) == false)
				{
					return FuncResult.Error("invalid slot " + req.slot);
				}

				int today = ResetDay.FromUtc(DateTime.UtcNow);
				int diaSpent = 0;
				List<TransactionValue> tx = new List<TransactionValue>();

				if (ContractRules.MarkSwap(mercenary, today) == false)
				{
					if (MyData.Load("USER_CURRENCY", out CurrencyDto currency, out string curErr) == false)
					{
						return FuncResult.Error(curErr);
					}

					List<CurrencyCost> costs = new List<CurrencyCost>();
					CurrencyCost cost = new CurrencyCost();
					cost.currency = Currency.Dia;
					cost.amount = ContractRules.SwapDiaCost;
					costs.Add(cost);
					if (CurrencyUtil.TrySpendAll(currency, costs) == false)
					{
						return FuncResult.Error("not enough dia");
					}

					diaSpent = cost.amount;
					tx.Add(TransactionValue.SetUpdate("USER_CURRENCY", new Where(), toParam(currency)));
				}

				ServerRandomSource random = new ServerRandomSource();
				ContractRules.Redraw(mercenary, req.slot, random);
				ContractRules.FillSlots(mercenary, random);
				tx.Add(MercenaryOps.ToUpdate(mercenary));

				var txResult = Backend.GameData.TransactionWriteV2(tx);
				if (!txResult.IsSuccess())
				{
					return FuncResult.Error("Transaction failed: " + txResult.GetErrorCode());
				}

				ContractSwapResponse response = new ContractSwapResponse();
				response.success = true;
				response.mercenary = mercenary;
				response.diaSpent = diaSpent;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// 승급 시험 입장 — 지금 계급의 시험 런을 발급한다. 이전 런이 남아 있으면(강제 종료 등) 새 런으로 덮는다.
		public Stream MercenaryTrialStart()
		{
			try
			{
				if (begin(out MercenaryTrialStartRequest req, out MercenaryDto mercenary, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				if (QuestOps.CheckUnlocked(UnlockContent.Mercenary, out string lockErr) == false)
				{
					return FuncResult.Error(lockErr);
				}

				int rank = MercenaryRules.GetRank(mercenary);
				if (req.rank != rank)
				{
					return FuncResult.Error("rank mismatch: " + req.rank + " (server " + rank + ")");
				}

				if (MercenaryRules.GetTrial(rank) == null)
				{
					return FuncResult.Error("no trial for rank " + rank);
				}

				// 닫힌 런은 runId 를 음수로 남긴다 — 절댓값이 마지막 발급 번호다.
				int lastRunId = (mercenary.trialRun != null) ? Math.Abs(mercenary.trialRun.runId) : 0;
				mercenary.trialRun = new MercenaryTrialRunDto();
				mercenary.trialRun.runId = lastRunId + 1;
				mercenary.trialRun.rank = rank;
				mercenary.trialRun.startUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

				string saveErr = MercenaryOps.Save(mercenary);
				if (saveErr != null)
				{
					return FuncResult.Error(saveErr);
				}

				MercenaryTrialStartResponse response = new MercenaryTrialStartResponse();
				response.success = true;
				response.runId = mercenary.trialRun.runId;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// 승급 시험 종료 — 클리어가 제한 시간(+ 허용 오차) 안이면 계급을 올린다. 런은 결과와 무관하게 닫는다.
		public Stream MercenaryTrialSettle()
		{
			try
			{
				if (begin(out MercenaryTrialSettleRequest req, out MercenaryDto mercenary, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				MercenaryTrialRunDto run = mercenary.trialRun;
				if (run == null || run.runId == 0 || run.runId != req.runId)
				{
					return FuncResult.Error("invalid trial run " + req.runId);
				}

				int rank = MercenaryRules.GetRank(mercenary);
				Table_MercenaryTrial.Row trial = MercenaryRules.GetTrial(rank);
				bool promoted = false;
				string rejectReason = null;

				if (req.cleared == true)
				{
					double elapsed = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - run.startUnixMs) / 1000.0;
					if (trial == null || run.rank != rank)
					{
						rejectReason = "trial changed: run rank " + run.rank + ", rank " + rank;
					}
					else if (elapsed < MercenaryRules.TrialMinClearSeconds)
					{
						rejectReason = "too fast: " + elapsed.ToString("F1") + "s";
					}
					else if (trial.TimeLimit > 0 && elapsed > trial.TimeLimit + MercenaryRules.TrialSettleSlackSeconds)
					{
						rejectReason = "time over: " + elapsed.ToString("F1") + "s > " + trial.TimeLimit;
					}
					else
					{
						mercenary.rank = rank + 1;
						ContractRules.FillSlots(mercenary, new ServerRandomSource());
						promoted = true;
					}
				}

				// 런을 닫는다 — runId 는 음수로 남겨 다음 발급 번호를 잇는다.
				run.rank = 0;
				run.startUnixMs = 0;
				run.runId = -run.runId;

				string saveErr = MercenaryOps.Save(mercenary);
				if (saveErr != null)
				{
					return FuncResult.Error(saveErr);
				}

				// 계급 스탯이 바뀌면 전투력도 바뀐다.
				if (promoted == true)
				{
					RankOps.Refresh(null, null, null, null, null, null, mercenary);
				}

				MercenaryTrialSettleResponse response = new MercenaryTrialSettleResponse();
				response.success = true;
				response.error = rejectReason;
				response.promoted = promoted;
				response.mercenary = mercenary;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// ── 공용 ──────────────────────────────────────────────────────

		private static bool begin<T>(out T req, out MercenaryDto mercenary, out string err) where T : class
		{
			req = null;
			mercenary = null;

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

			return MercenaryOps.Load(out mercenary, out err);
		}

		private static Param toParam(object dto)
		{
			Param param = new Param();
			param.Add("Data", JsonConvert.SerializeObject(dto));
			return param;
		}
	}
}
