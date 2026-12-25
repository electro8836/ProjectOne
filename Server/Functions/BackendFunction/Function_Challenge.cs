using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using BackEnd;
using EDT;
using Newtonsoft.Json;
using ProjectOne.Shared;

namespace BackendFunction
{
	// 증명의 전장 · 콜로세움 · 룬석 광산 (도전콘텐츠 설계 8장) — 시작 · 종료 · 소탕.
	//
	// 클리어는 그 단계의 대상을 모두 잡았다는 뜻이다 — 처치 수를 받지 않고, 단계 데이터와 판 시드로 드랍을 다시 굴려 지급한다.
	// 큰 보상 판인지는 시작할 때 입장 시각으로 정한다. 실패한 판은 닫기만 하고 아무것도 쓰지 않는다.
	public class ChallengeFunctions
	{
		public const string Table = "USER_CHALLENGE";

		public Stream ChallengeStart()
		{
			try
			{
				if (begin(out ChallengeStartRequest req, out ChallengeDto dto, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				if (Table_Challenge.Get(req.challengeId) == null)
				{
					return FuncResult.Error("invalid challenge " + req.challengeId);
				}

				ChallengeRecordDto record = ChallengeRules.GetRecord(dto, req.challengeId);
				if (ChallengeRules.IsStageOpen(record, req.stage) == false)
				{
					return FuncResult.Error("challenge stage locked " + req.challengeId + "-" + req.stage);
				}

				if (HeroPassOps.Load(out HeroPassDto pass, out string passErr) == false)
				{
					return FuncResult.Error(passErr);
				}

				// 닫힌 판은 runId 를 음수로 남긴다 — 절댓값이 마지막 발급 번호다. 남은 판은 실패로 보고 덮는다.
				int lastRunId = (dto.run != null) ? Math.Abs(dto.run.runId) : 0;
				int today = HeroPassOps.Today();

				ChallengeRunDto run = new ChallengeRunDto();
				run.runId = lastRunId + 1;
				run.challengeId = req.challengeId;
				run.stage = req.stage;
				run.seed = newSeed();
				run.startUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
				run.day = today;
				run.isBig = ChallengeRules.IsBigRun(record, req.stage, today, pass.purchased);
				dto.run = run;

				string saveErr = save(dto);
				if (saveErr != null)
				{
					return FuncResult.Error(saveErr);
				}

				ChallengeStartResponse response = new ChallengeStartResponse();
				response.success = true;
				response.run = run;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		public Stream ChallengeSettle()
		{
			try
			{
				if (begin(out ChallengeSettleRequest req, out ChallengeDto dto, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				ChallengeRunDto run = dto.run;
				if (run == null || run.runId <= 0 || run.runId != req.runId)
				{
					return FuncResult.Error("invalid challenge run " + req.runId);
				}

				Table_Challenge.Row challenge = Table_Challenge.Get(run.challengeId);
				Table_ChallengeStage.Row stage = ChallengeRules.GetStage(run.challengeId, run.stage);
				if (challenge == null || stage == null)
				{
					return FuncResult.Error("challenge data missing " + run.challengeId + "-" + run.stage);
				}

				ChallengeRecordDto record = ChallengeRules.GetRecord(dto, run.challengeId);
				ChallengeSettleResponse response = new ChallengeSettleResponse();
				response.success = true;
				response.record = record;

				run.runId = -run.runId;
				if (req.cleared == false)
				{
					string saveErr = save(dto);
					return (saveErr != null) ? FuncResult.Error(saveErr) : FuncResult.Json(response);
				}

				int elapsedMs = Math.Clamp(req.elapsedMs, 1, challenge.TimeLimit * 1000);
				ChallengeRules.ApplyClear(record, run, elapsedMs, out response.newRecord);

				List<RolledReward> rolled = new List<RolledReward>();
				ChallengeRules.RollAll(challenge, stage, run.seed, run.isBig, rolled);

				FieldRewardResult granted = grant(rolled, dto, out string grantErr);
				if (granted == null)
				{
					return FuncResult.Error(grantErr);
				}

				response.rewards = granted.rewards;
				response.equipments = granted.equipments;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// 소탕 — 깬 최고 단계의 큰 보상 판 드랍을 굴려 정해진 비율만 준다. 단계도 기록도 바뀌지 않는다.
		public Stream ChallengeSweep()
		{
			try
			{
				if (begin(out ChallengeSweepRequest req, out ChallengeDto dto, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				Table_Challenge.Row challenge = Table_Challenge.Get(req.challengeId);
				if (challenge == null)
				{
					return FuncResult.Error("invalid challenge " + req.challengeId);
				}

				if (HeroPassOps.Load(out HeroPassDto pass, out string passErr) == false)
				{
					return FuncResult.Error(passErr);
				}

				ChallengeRecordDto record = ChallengeRules.GetRecord(dto, req.challengeId);
				int today = HeroPassOps.Today();
				if (ChallengeRules.CanSweep(record, today, pass.purchased) == false)
				{
					return FuncResult.Error("challenge sweep not available " + req.challengeId);
				}

				Table_ChallengeStage.Row stage = ChallengeRules.GetStage(req.challengeId, record.highestStage);
				if (stage == null)
				{
					return FuncResult.Error("challenge data missing " + req.challengeId + "-" + record.highestStage);
				}

				List<RolledReward> rolled = new List<RolledReward>();
				ChallengeRules.RollAll(challenge, stage, newSeed(), true, rolled);
				ChallengeRules.ScaleForSweep(challenge, rolled, new ServerRandomSource());
				ChallengeRules.UseCount(record, today);

				FieldRewardResult granted = grant(rolled, dto, out string grantErr);
				if (granted == null)
				{
					return FuncResult.Error(grantErr);
				}

				ChallengeSweepResponse response = new ChallengeSweepResponse();
				response.success = true;
				response.record = record;
				response.rewards = granted.rewards;
				response.equipments = granted.equipments;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// ── 내부 ──────────────────────────────────────────────────────

		private static bool begin<T>(out T req, out ChallengeDto dto, out string err) where T : class
		{
			req = null;
			dto = null;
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

			return MyData.Load(Table, out dto, out err);
		}

		// 드랍 지급과 기록 저장을 한 트랜잭션으로 묶는다. 실패하면 null.
		private static FieldRewardResult grant(List<RolledReward> rolled, ChallengeDto dto, out string error)
		{
			if (MyData.Load("USER_FIELD", out FieldSessionDto field, out error) == false)
			{
				return null;
			}

			TransactionValue tx = TransactionValue.SetUpdate(Table, new Where(), MyData.ToParam(dto));
			return FieldRewardGrant.GrantRolled(rolled, null, field, tx, out error);
		}

		private static string save(ChallengeDto dto)
		{
			var updateResult = Backend.GameData.Update(Table, new Where(), MyData.ToParam(dto));
			return updateResult.IsSuccess() ? null : Table + " update failed: " + updateResult.GetErrorCode();
		}

		// 0 은 "시드 없음"과 헷갈리지 않게 피한다.
		private static long newSeed()
		{
			long seed = BitConverter.ToInt64(RandomNumberGenerator.GetBytes(8), 0);
			return (seed != 0) ? seed : 1;
		}
	}
}
