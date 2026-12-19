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
	// 월드보스 (월드진행 설계 6장) — 입장 · 재소환(입장 가능 확인 + 판 발급)과 판 정산(입장 차감 · 배수 보상 · 첫 처치).
	//
	// 입장(무료 입장 · 소환석)은 처치가 인정된 판만 차감한다 — 패배 · 시간 초과 · 포기는 아무것도 쓰지 않는다.
	// 판은 USER_FIELD 의 worldBossRun 하나다. 정산 전 판이 남아 있어도 다음 입장이 덮는다.
	public class WorldBossFunctions
	{
		public Stream WorldBossStart()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				WorldBossStartRequest req = parse<WorldBossStartRequest>();
				Table_WorldBoss.Row boss = (req != null) ? Table_WorldBoss.Get(req.bossId) : null;
				Table_WorldBossMultiplier.Row multiplier = (req != null) ? Table_WorldBossMultiplier.Get(req.multiplier) : null;
				if (boss == null || multiplier == null)
				{
					return FuncResult.Error("invalid world boss " + ((req != null) ? req.bossId + " x" + req.multiplier : "null"));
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
				if (WorldBossRules.IsOpen(field, boss) == false)
				{
					return FuncResult.Error("world boss locked " + boss.ID);
				}

				// 지금 처치하면 낼 수 있는지만 본다 — 차감은 처치를 인정한 정산에서 한다.
				int today = ResetDay.FromUtc(DateTime.UtcNow);
				int stones = WorldBossRules.GetStoneCost(multiplier, WorldBossRules.IsFreeAvailable(field, boss.ID, today));
				if (CurrencyUtil.GetAmount(currency, EDT.Currency.WorldBossStone) < stones)
				{
					return FuncResult.Error("not enough world boss stone " + stones);
				}

				WorldBossDto record = WorldBossRules.GetBoss(field, boss.ID, true);

				field.worldBossRunCounter++;
				WorldBossRunDto run = new WorldBossRunDto();
				run.runId = field.worldBossRunCounter;
				run.bossId = boss.ID;
				run.multiplier = multiplier.ID;
				run.seed = newSeed();
				run.startUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
				field.worldBossRun = run;

				string saveErr = saveField(field);
				if (saveErr != null)
				{
					return FuncResult.Error(saveErr);
				}

				WorldBossStartResponse response = new WorldBossStartResponse();
				response.success = true;
				response.run = run;
				response.boss = record;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// 판 정산 — 한 판에 한 번. 처치로 인정되면 배수 보상을 굴리고, 첫 처치면 첫 처치 보상과 다음 월드 개방을 같이 처리한다.
		public Stream WorldBossSettle()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				WorldBossSettleRequest req = parse<WorldBossSettleRequest>();
				if (req == null)
				{
					return FuncResult.Error("req parse failed");
				}

				if (MyData.Load("USER_FIELD", out FieldSessionDto field, out string fieldErr) == false)
				{
					return FuncResult.Error(fieldErr);
				}

				WorldBossRunDto run = field.worldBossRun;
				if (run == null || run.runId != req.runId || run.settled == true)
				{
					return FuncResult.Error("invalid world boss run " + req.runId);
				}

				Table_WorldBoss.Row boss = Table_WorldBoss.Get(run.bossId);
				Table_WorldBossMultiplier.Row multiplier = Table_WorldBossMultiplier.Get(run.multiplier);
				if (boss == null || multiplier == null)
				{
					return FuncResult.Error("world boss data missing " + run.bossId + " x" + run.multiplier);
				}

				FieldRoomRules.EnsureDefaults(field);
				run.settled = true;

				long elapsedMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - run.startUnixMs;
				bool cleared = WorldBossRules.IsSuccess(multiplier, req.victory, elapsedMs);

				WorldBossDto record = WorldBossRules.GetBoss(field, boss.ID, true);
				WorldBossSettleResponse response = new WorldBossSettleResponse();
				response.success = true;
				response.cleared = cleared;

				if (cleared == false)
				{
					string saveErr = saveField(field);
					if (saveErr != null)
					{
						return FuncResult.Error(saveErr);
					}

					response.boss = record;
					if (req.victory == true)
					{
						response.error = "elapsed out of range " + elapsedMs + "ms";
					}

					return FuncResult.Json(response);
				}

				// 입장 차감 — 무료 입장 1회가 소환석 1개 몫이다. 남았으면 쓰고 나머지만 소환석으로 낸다.
				int today = ResetDay.FromUtc(DateTime.UtcNow);
				bool free = WorldBossRules.IsFreeAvailable(field, boss.ID, today);
				List<CurrencyCost> costs = new List<CurrencyCost>();
				int stones = WorldBossRules.GetStoneCost(multiplier, free);
				if (stones > 0)
				{
					CurrencyCost stone = new CurrencyCost();
					stone.currency = EDT.Currency.WorldBossStone;
					stone.amount = stones;
					costs.Add(stone);
				}

				if (free == true)
				{
					record.freeDay = today;
				}

				bool firstKill = record.firstKilled == false;
				List<FieldRoomDto> opened = new List<FieldRoomDto>();
				if (firstKill == true)
				{
					record.firstKilled = true;
					WorldBossRules.OpenNextWorld(field, boss.WorldID, opened);
				}

				// 판의 시드로 굴린다 — 같은 판이면 재시도해도 같은 결과다.
				List<RolledReward> rolled = new List<RolledReward>();
				WorldBossRules.RollRewards(boss, multiplier.ID, firstKill, new DeterministicRandom((ulong)run.seed), rolled);

				// 도감 처치 수 — 처치가 인정된 판만 센다.
				if (CodexOps.Load(out CodexDto codex, out string codexErr) == false)
				{
					return FuncResult.Error(codexErr);
				}

				TransactionValue codexTx = (CodexRules.AddKill(codex, boss.MonsterID, 1) == true) ? CodexOps.ToUpdate(codex) : null;

				FieldRewardResult granted = FieldRewardGrant.GrantRolled(rolled, costs, field, codexTx, out string grantErr);
				if (granted == null)
				{
					return FuncResult.Error(grantErr);
				}

				response.firstKill = firstKill;
				response.boss = record;
				response.rooms = opened.ToArray();
				response.rewards = granted.rewards;
				response.equipments = granted.equipments;
				response.spent = CurrencyUtil.ToSpentDto(costs);
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// ── 공통 ──────────────────────────────────────────────────────

		// 예측할 수 없는 판 시드 — 0 은 "판 없음" 과 헷갈리지 않게 피한다.
		private static long newSeed()
		{
			byte[] bytes = RandomNumberGenerator.GetBytes(8);
			long seed = BitConverter.ToInt64(bytes, 0);
			return (seed != 0) ? seed : 1;
		}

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
