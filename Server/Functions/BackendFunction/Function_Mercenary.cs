using System;
using System.IO;
using BackEnd;
using EDT;
using Newtonsoft.Json;
using ProjectOne.Shared;

namespace BackendFunction
{
	// 작위 저장 조작 — 승급 시험 펑션과 룬 장착이 같이 쓴다.
	public static class MercenaryOps
	{
		public static bool Load(out MercenaryDto dto, out string err)
		{
			return MyData.Load("USER_MERCENARY", out dto, out err);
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

	// 승급 시험 — 입장 · 정산 (작위 설계 3.5).
	public class MercenaryFunctions
	{
		// 승급 시험 입장 — 지금 작위의 시험 런을 발급한다. 이전 런이 남아 있으면(강제 종료 등) 새 런으로 덮는다.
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

		// 승급 시험 종료 — 클리어가 제한 시간(+ 허용 오차) 안이면 작위를 올린다. 런은 결과와 무관하게 닫는다.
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
					else if (trial.TimeLimit > 0 && elapsed > trial.TimeLimit + MercenaryRules.TrialSettleSlackSeconds)
					{
						rejectReason = "time over: " + elapsed.ToString("F1") + "s > " + trial.TimeLimit;
					}
					else
					{
						mercenary.rank = rank + 1;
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

				// 작위 스탯이 바뀌면 전투력도 바뀐다.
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
	}
}
