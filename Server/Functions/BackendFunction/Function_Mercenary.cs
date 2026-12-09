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

	// 의뢰 게시판 — 수락 · 포기, 보고(보상 · 공적 지급 + 칸 새로 뽑기), 교체(무료 횟수 또는 다이아), 수배 런.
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

				if (MyData.Load("USER_FIELD", out FieldSessionDto field, out string fieldErr) == false)
				{
					return FuncResult.Error(fieldErr);
				}

				// 의뢰 보상은 층 보상 그룹 × 등급 · 종류 배율이다 — 골드 보너스 · 방 변이는 곱하지 않는다(4.7).
				RewardApplier applier = new RewardApplier(inventory, currency);
				ServerRandomSource random = new ServerRandomSource();
				List<RolledReward> rolled = new List<RolledReward>();
				ContractRules.RollReward(slot, random, rolled);
				applier.ApplyAll(rolled);

				int merit = ContractRules.GetMerit(slot);
				mercenary.merit += merit;

				ContractRules.Redraw(mercenary, field, req.slot, random);
				ContractRules.FillSlots(mercenary, field, random);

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
				response.merit = merit;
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

				// 교체는 받지 않은 의뢰에만 한다(4.4).
				if (mercenary.contracts[req.slot].accepted == true)
				{
					return FuncResult.Error("contract accepted: " + req.slot);
				}

				if (MyData.Load("USER_FIELD", out FieldSessionDto field, out string fieldErr) == false)
				{
					return FuncResult.Error(fieldErr);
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
				ContractRules.Redraw(mercenary, field, req.slot, random);
				ContractRules.FillSlots(mercenary, field, random);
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

		// 수락 — 동시 수락 수 안에서 받지 않은 의뢰를 받는다(4.2).
		public Stream ContractAccept()
		{
			try
			{
				if (begin(out ContractAcceptRequest req, out MercenaryDto mercenary, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				if (QuestOps.CheckUnlocked(UnlockContent.Mercenary, out string lockErr) == false)
				{
					return FuncResult.Error(lockErr);
				}

				if (ContractRules.CanAccept(mercenary, req.slot) == false)
				{
					return FuncResult.Error("cannot accept slot " + req.slot + " (" + ContractRules.GetAcceptedCount(mercenary) + "/" + ContractRules.GetAcceptLimit(mercenary) + ")");
				}

				mercenary.contracts[req.slot].accepted = true;
				mercenary.contracts[req.slot].progress = 0;
				mercenary.contracts[req.slot].bountyKilled = false;

				string saveErr = MercenaryOps.Save(mercenary);
				if (saveErr != null)
				{
					return FuncResult.Error(saveErr);
				}

				ContractAcceptResponse response = new ContractAcceptResponse();
				response.success = true;
				response.mercenary = mercenary;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// 포기 — 비용 없이 받지 않은 상태로 되돌린다. 진행도는 사라진다(4.4).
		public Stream ContractAbandon()
		{
			try
			{
				if (begin(out ContractAbandonRequest req, out MercenaryDto mercenary, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				if (ContractRules.IsValidSlot(mercenary, req.slot) == false || mercenary.contracts[req.slot].accepted == false)
				{
					return FuncResult.Error("not accepted slot " + req.slot);
				}

				ContractRules.Abandon(mercenary, req.slot);

				string saveErr = MercenaryOps.Save(mercenary);
				if (saveErr != null)
				{
					return FuncResult.Error(saveErr);
				}

				ContractAbandonResponse response = new ContractAbandonResponse();
				response.success = true;
				response.mercenary = mercenary;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// 수배 출현 — 받은 수배 의뢰 칸의 런을 발급한다. 출현 처치 수는 처치 정산이 늦을 수 있어 처치 정산(Settle) 때 확인한다.
		// 이전 런이 남아 있으면(강제 종료 · 방 이탈) 새 런으로 덮는다.
		public Stream ContractBountyStart()
		{
			try
			{
				if (begin(out ContractBountyStartRequest req, out MercenaryDto mercenary, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				if (ContractRules.IsValidSlot(mercenary, req.slot) == false)
				{
					return FuncResult.Error("invalid slot " + req.slot);
				}

				ContractSlotDto slot = mercenary.contracts[req.slot];
				if (ContractRules.IsBounty(slot) == false || slot.accepted == false || slot.bountyKilled == true)
				{
					return FuncResult.Error("not an open bounty: " + req.slot);
				}

				int lastRunId = (mercenary.bountyRun != null) ? Math.Abs(mercenary.bountyRun.runId) : 0;
				mercenary.bountyRun = new ContractBountyRunDto();
				mercenary.bountyRun.runId = lastRunId + 1;
				mercenary.bountyRun.slot = req.slot;
				mercenary.bountyRun.startUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

				string saveErr = MercenaryOps.Save(mercenary);
				if (saveErr != null)
				{
					return FuncResult.Error(saveErr);
				}

				ContractBountyStartResponse response = new ContractBountyStartResponse();
				response.success = true;
				response.runId = mercenary.bountyRun.runId;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// 수배 처치 — 런 · 최소 시간을 확인하고, 정산된 출현 처치 수가 목표량에 닿았으면 완료로 기록한다.
		// 아직 닿지 않았으면(바닥 드랍 정리 대기로 처치가 정산 전) pending 으로 돌려주고 런은 그대로 둔다.
		public Stream ContractBountySettle()
		{
			try
			{
				if (begin(out ContractBountySettleRequest req, out MercenaryDto mercenary, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				ContractBountyRunDto run = mercenary.bountyRun;
				if (run == null || run.runId <= 0 || run.runId != req.runId || ContractRules.IsValidSlot(mercenary, run.slot) == false)
				{
					return FuncResult.Error("invalid bounty run " + req.runId);
				}

				double elapsed = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - run.startUnixMs) / 1000.0;
				if (elapsed < ContractRules.BountyMinKillSeconds)
				{
					return FuncResult.Error("too fast: " + elapsed.ToString("F1") + "s");
				}

				ContractSlotDto slot = mercenary.contracts[run.slot];
				ContractBountySettleResponse response = new ContractBountySettleResponse();
				response.success = true;

				if (ContractRules.IsBountyReady(slot) == false)
				{
					if (ContractRules.IsBounty(slot) == false || slot.accepted == false || slot.bountyKilled == true)
					{
						return FuncResult.Error("bounty slot changed: " + run.slot);
					}

					response.pending = true;
					response.mercenary = mercenary;
					return FuncResult.Json(response);
				}

				slot.bountyKilled = true;
				ContractRules.CloseBountyRun(mercenary);

				string saveErr = MercenaryOps.Save(mercenary);
				if (saveErr != null)
				{
					return FuncResult.Error(saveErr);
				}

				response.mercenary = mercenary;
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

				if (MercenaryRules.HasEnoughMerit(mercenary) == false)
				{
					return FuncResult.Error("not enough merit: " + mercenary.merit + "/" + MercenaryRules.GetRequiredMerit(rank));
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
						if (MyData.Load("USER_FIELD", out FieldSessionDto field, out string fieldErr) == false)
						{
							return FuncResult.Error(fieldErr);
						}

						mercenary.rank = rank + 1;
						ContractRules.FillSlots(mercenary, field, new ServerRandomSource());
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
