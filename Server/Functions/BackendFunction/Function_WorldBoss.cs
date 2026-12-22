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
	// 월드보스 (균열 설계 · 월드진행 설계 6장) — 입장(개방 · 옵션 · 소환석 확인 + 판 발급)과 판 정산(하루 첫 처치 · 반복 보상 · 첫 처치).
	//
	// 입장은 무료 · 무제한이다. 소환석은 처치가 인정된 소환석 판만 차감한다 — 패배 · 시간 초과 · 포기는 아무것도 쓰지 않는다.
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
				if (boss == null)
				{
					return FuncResult.Error("invalid world boss " + ((req != null) ? req.bossId.ToString() : "null"));
				}

				if (WorldBossRules.AreOptionsValid(boss, req.options) == false)
				{
					return FuncResult.Error("invalid rift options " + boss.ID);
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

				// 소환석 판 — 오늘 첫 처치 보상을 이미 받았고, 처치하면 낼 수 있어야 한다. 차감은 처치를 인정한 정산에서 한다.
				if (req.useStone == true)
				{
					int today = ResetDay.FromUtc(DateTime.UtcNow);
					if (WorldBossRules.IsDailyRewardAvailable(field, boss.ID, today) == true)
					{
						return FuncResult.Error("daily reward still available " + boss.ID);
					}

					if (CurrencyUtil.GetAmount(currency, EDT.Currency.WorldBossStone) < WorldBossRules.StoneCost)
					{
						return FuncResult.Error("not enough world boss stone");
					}
				}

				WorldBossDto record = WorldBossRules.GetBoss(field, boss.ID, true);

				field.worldBossRunCounter++;
				WorldBossRunDto run = new WorldBossRunDto();
				run.runId = field.worldBossRunCounter;
				run.bossId = boss.ID;
				run.options = (req.options != null) ? req.options : System.Array.Empty<int>();
				run.useStone = req.useStone;
				run.seed = newSeed();
				run.chests = WorldBossRules.GetChestCount(run.seed);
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

		// 판 정산 — 한 판에 한 번. 처치로 인정되면 하루 첫 처치 · 반복 보상을 굴리고, 첫 처치면 첫 처치 보상과 다음 월드 개방을 같이 처리한다.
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
				if (boss == null)
				{
					return FuncResult.Error("world boss data missing " + run.bossId);
				}

				FieldRoomRules.EnsureDefaults(field);
				run.settled = true;

				long elapsedMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - run.startUnixMs;
				bool cleared = WorldBossRules.IsSuccess(WorldBossRules.GetSettleTimeLimit(boss, run.options), req.victory, elapsedMs);

				WorldBossDto record = WorldBossRules.GetBoss(field, boss.ID, true);
				WorldBossSettleResponse response = new WorldBossSettleResponse();
				response.success = true;
				response.cleared = cleared;

				// 연 보물상자 — 판이 실패해도 갖고 나간다(균열 설계 4.3). 판의 상자 수를 넘지 않는다.
				int chests = Math.Clamp(req.chests, 0, run.chests);
				int bonusPermille = WorldBossRules.GetBonusPermille(run.options);

				if (cleared == false)
				{
					response.boss = record;
					if (chests > 0)
					{
						List<RolledReward> chestRolled = new List<RolledReward>();
						WorldBossRules.RollChests(boss, chests, bonusPermille, new DeterministicRandom((ulong)run.seed), chestRolled);
						FieldRewardResult chestGranted = FieldRewardGrant.GrantRolled(chestRolled, null, field, null, out string chestErr);
						if (chestGranted == null)
						{
							return FuncResult.Error(chestErr);
						}

						response.rewards = chestGranted.rewards;
						response.equipments = chestGranted.equipments;
					}
					else
					{
						string saveErr = saveField(field);
						if (saveErr != null)
						{
							return FuncResult.Error(saveErr);
						}
					}

					if (req.victory == true)
					{
						response.error = "elapsed out of range " + elapsedMs + "ms";
					}

					return FuncResult.Json(response);
				}

				response.elapsedMs = elapsedMs;
				response.newRecord = WorldBossRules.UpdateRecord(record, run.options, elapsedMs);

				// 하루 첫 처치 보상 — 오늘 남아 있으면 쓰고, 이미 받았으면 소환석 판만 한 번 더 받는다(소환석 1개 차감).
				int today = ResetDay.FromUtc(DateTime.UtcNow);
				bool daily = WorldBossRules.IsDailyRewardAvailable(field, boss.ID, today);
				List<CurrencyCost> costs = new List<CurrencyCost>();
				if (daily == true)
				{
					record.freeDay = today;
				}
				else if (run.useStone == true)
				{
					daily = true;
					CurrencyCost stone = new CurrencyCost();
					stone.currency = EDT.Currency.WorldBossStone;
					stone.amount = WorldBossRules.StoneCost;
					costs.Add(stone);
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
				DeterministicRandom rng = new DeterministicRandom((ulong)run.seed);
				WorldBossRules.RollRewards(boss, daily, bonusPermille, firstKill, rng, rolled);
				WorldBossRules.RollChests(boss, chests, bonusPermille, rng, rolled);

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

				response.daily = daily;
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
