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
	// 월드보스 (균열 설계 · 월드진행 설계 6장) — 입장(개방 · 옵션 · 소환석 확인 + 판 발급), 보스 처치 판정(하루 첫 처치 · 첫 처치 · 기록), 판 정산(주운 드랍 지급).
	//
	// 입장은 무료 · 무제한이다. 소환석은 처치가 인정된 소환석 판만 차감한다 — 패배 · 시간 초과 · 포기는 아무것도 쓰지 않는다.
	// 보상은 판 안에서 떨어진 것 가운데 주운 것뿐이다 — 따로 주는 판 보상은 없다.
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

		// 보스 처치 판정 — 한 판에 한 번. 서버 시계로 잰 경과 시간으로 처치를 인정하면 하루 첫 처치(이미 받았으면 소환석 판만 · 소환석 1개 차감) ·
		// 첫 처치(다음 월드 개방) · 옵션 기록 · 도감 처치 수를 이때 정해 저장한다. 보스 보상은 정산이 주운 것만 지급한다.
		public Stream WorldBossKill()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				WorldBossKillRequest req = parse<WorldBossKillRequest>();
				if (req == null)
				{
					return FuncResult.Error("req parse failed");
				}

				if (MyData.Load("USER_FIELD", out FieldSessionDto field, out string fieldErr) == false)
				{
					return FuncResult.Error(fieldErr);
				}

				WorldBossRunDto run = field.worldBossRun;
				if (run == null || run.runId != req.runId || run.settled == true || run.judged == true)
				{
					return FuncResult.Error("invalid world boss run " + req.runId);
				}

				Table_WorldBoss.Row boss = Table_WorldBoss.Get(run.bossId);
				if (boss == null)
				{
					return FuncResult.Error("world boss data missing " + run.bossId);
				}

				FieldRoomRules.EnsureDefaults(field);
				run.judged = true;

				long elapsedMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - run.startUnixMs;
				bool cleared = WorldBossRules.IsSuccess(WorldBossRules.GetSettleTimeLimit(boss, run.options), true, elapsedMs);

				WorldBossDto record = WorldBossRules.GetBoss(field, boss.ID, true);
				WorldBossKillResponse response = new WorldBossKillResponse();
				response.success = true;
				response.cleared = cleared;
				response.boss = record;

				if (cleared == false)
				{
					string saveErr = saveField(field);
					if (saveErr != null)
					{
						return FuncResult.Error(saveErr);
					}

					response.error = "elapsed out of range " + elapsedMs + "ms";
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

				run.cleared = true;
				run.daily = daily;
				run.firstKill = firstKill;

				List<TransactionValue> tx = new List<TransactionValue>();
				tx.Add(TransactionValue.SetUpdate("USER_FIELD", new Where(), MyData.ToParam(field)));

				if (costs.Count > 0)
				{
					if (MyData.Load("USER_CURRENCY", out CurrencyDto currency, out string curErr) == false)
					{
						return FuncResult.Error(curErr);
					}

					if (CurrencyUtil.TrySpendAll(currency, costs) == false)
					{
						return FuncResult.Error("not enough world boss stone");
					}

					tx.Add(TransactionValue.SetUpdate("USER_CURRENCY", new Where(), MyData.ToParam(currency)));
				}

				// 도감 처치 수 — 처치가 인정된 판만 센다.
				if (CodexOps.Load(out CodexDto codex, out string codexErr) == false)
				{
					return FuncResult.Error(codexErr);
				}

				if (CodexRules.AddKill(codex, boss.MonsterID, 1) == true)
				{
					tx.Add(CodexOps.ToUpdate(codex));
				}

				var txResult = Backend.GameData.TransactionWriteV2(tx);
				if (!txResult.IsSuccess())
				{
					return FuncResult.Error("Transaction failed: " + txResult.GetErrorCode());
				}

				response.daily = daily;
				response.firstKill = firstKill;
				response.rooms = opened.ToArray();
				response.spent = CurrencyUtil.ToSpentDto(costs);
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// 판 정산 — 한 판에 한 번. 판 안에서 떨어진 드랍(통로 처치 · 보물상자 · 처치가 인정된 보스)을 판 시드로 다시 굴려
		// 주운 드랍 번호의 것만 지급한다. 통로 처치 경험치는 칸별 처치 수로 준다. 실패 판도 같다(균열 설계 4.3 · 7장).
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

				long elapsedMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - run.startUnixMs;
				if (WorldBossRules.AreKillsValid(req.kills, elapsedMs) == false
					|| (req.picked != null && req.picked.Length > WorldBossRules.MaxPickedDrops)
					|| req.goldBonusPermille < 0 || req.goldBonusPermille > WorldBossRules.MaxKillBonusPermille
					|| req.expBonusPermille < 0 || req.expBonusPermille > WorldBossRules.MaxKillBonusPermille)
				{
					return FuncResult.Error("invalid rift settle " + req.runId);
				}

				FieldRoomRules.EnsureDefaults(field);
				run.settled = true;

				// 판에 떨어진 드랍을 모두 다시 굴려 주운 것만 고른다. 판의 상자 수를 넘게 연 상자는 없다.
				HashSet<int> picked = (req.picked != null) ? new HashSet<int>(req.picked) : new HashSet<int>();
				int bonusPermille = WorldBossRules.GetBonusPermille(run.options);
				List<RolledReward> grants = new List<RolledReward>();
				List<long> uids = new List<long>();
				List<RolledReward> one = new List<RolledReward>();
				int exp = 0;

				if (req.kills != null)
				{
					for (int slot = 0; slot < req.kills.Length; slot++)
					{
						for (int index = 0; index < req.kills[slot]; index++)
						{
							one.Clear();
							WorldBossRules.RollKill(boss, run.seed, slot, index, req.goldBonusPermille, bonusPermille, one);
							pick(one, run.runId, slot, index, picked, grants, uids);
							exp += WorldBossRules.GetKillExp(boss, slot, req.expBonusPermille);
						}
					}
				}

				int chests = Math.Clamp(req.chests, 0, run.chests);
				for (int index = 0; index < chests; index++)
				{
					one.Clear();
					WorldBossRules.RollChest(boss, run.seed, index, bonusPermille, one);
					pick(one, run.runId, WorldBossRules.ChestSlot, index, picked, grants, uids);
				}

				if (run.cleared == true)
				{
					one.Clear();
					WorldBossRules.RollBoss(boss, run.seed, run.daily, bonusPermille, run.firstKill, one);
					pick(one, run.runId, WorldBossRules.BossSlot, 0, picked, grants, uids);
				}

				FieldRewardResult granted = FieldRewardGrant.GrantRun(null, null, grants, uids, exp, field, null, out string grantErr);
				if (granted == null)
				{
					return FuncResult.Error(grantErr);
				}

				WorldBossSettleResponse response = new WorldBossSettleResponse();
				response.success = true;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// ── 공통 ──────────────────────────────────────────────────────

		// 한 번의 굴림 결과 중 주운 드랍만 담는다. 장비 UID 는 클라이언트가 떨어뜨릴 때 매긴 값과 같다.
		private static void pick(List<RolledReward> rolled, int runId, int slot, int index, HashSet<int> picked, List<RolledReward> grants, List<long> uids)
		{
			for (int r = 0; r < rolled.Count; r++)
			{
				int code = WorldBossRules.GetDropCode(slot, index, r);
				if (picked.Contains(code) == false)
				{
					continue;
				}

				grants.Add(rolled[r]);
				uids.Add(rolled[r].isEquipment ? EquipmentUid.ForRiftDrop(runId, code) : 0);
			}
		}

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
