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
	// 월드보스 (균열 설계 · 월드진행 설계 6장) — 입장(개방 · 옵션 · 소환석 확인 + 판 발급), 판 정산(보스 처치 인정 · 주운 드랍 지급).
	//
	// 하루 첫 처치 · 첫 처치 여부는 입장 시각으로 정해 판에 적는다 — 자정을 넘겨 처치해도 그 판은 입장 때 정한 대로다.
	//
	// 입장은 무료 · 무제한이다. 소환석은 처치가 인정된 소환석 판만 차감한다 — 패배 · 시간 초과 · 포기는 아무것도 쓰지 않는다.
	// 보상은 판 안에서 떨어진 것 가운데 주운 것뿐이다 — 따로 주는 판 보상은 없다.
	// 판은 USER_FIELD 의 worldBossRun 하나다. 정산 전 판이 남아 있어도 다음 입장이 덮는다(클라이언트는 남은 판을 먼저 정산하고 연다).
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
				int today = ResetDay.FromUtc(DateTime.UtcNow);
				bool dailyAvailable = WorldBossRules.IsDailyRewardAvailable(field, boss.ID, today);
				if (req.useStone == true)
				{
					if (dailyAvailable == true)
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
				run.day = today;
				run.daily = dailyAvailable == true || req.useStone == true;
				run.firstKill = record.firstKilled == false;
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

		// 판 정산 — 한 판에 한 번. 보스를 쓰러뜨린 판이면 처치 시간을 검사해 인정하고, 인정되면 입장 때 정한 대로
		// 하루 첫 처치 사용(입장한 날로) · 소환석 1개 차감 · 첫 처치(다음 월드 개방) · 옵션 기록 · 도감 처치 수를 처리한다.
		// 판 안에서 떨어진 드랍(통로 처치 · 보물상자 · 인정된 보스)은 판 시드로 다시 굴려 주운 드랍 번호의 것만 지급한다.
		// 통로 처치 경험치는 칸별 처치 수로 준다. 실패 판도 같다(균열 설계 4.3 · 7장 · 9장).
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

				// 보스 처치 — 클라이언트가 잰 처치 시간이 판을 연 뒤 지난 시간 안이고 제한 시간 안이면 인정한다.
				bool cleared = req.bossKilled == true && req.bossKillMs > 0 && req.bossKillMs <= elapsedMs
					&& WorldBossRules.IsSuccess(WorldBossRules.GetSettleTimeLimit(boss, run.options), true, req.bossKillMs);
				WorldBossSettleResponse response = new WorldBossSettleResponse();
				response.success = true;
				response.cleared = cleared;
				List<CurrencyCost> costs = null;
				TransactionValue codexTx = null;
				List<FieldRoomDto> opened = new List<FieldRoomDto>();
				if (cleared == true)
				{
					WorldBossDto record = WorldBossRules.GetBoss(field, boss.ID, true);
					WorldBossRules.UpdateRecord(record, run.options, req.bossKillMs);
					if (run.daily == true && run.useStone == false)
					{
						record.freeDay = run.day;
					}

					// 소환석 판 — 입장 때 개수를 확인했고 판은 하나뿐이라 모자랄 일은 없지만, 모자라면 정산을 막지 않게 있는 만큼만 낸다.
					if (run.daily == true && run.useStone == true)
					{
						costs = new List<CurrencyCost>();
						CurrencyCost stone = new CurrencyCost();
						stone.currency = EDT.Currency.WorldBossStone;
						stone.amount = WorldBossRules.StoneCost;
						costs.Add(stone);
					}

					if (run.firstKill == true && record.firstKilled == false)
					{
						record.firstKilled = true;
						WorldBossRules.OpenNextWorld(field, boss.WorldID, opened);
					}

					// 도감 처치 수 — 처치가 인정된 판만 센다.
					if (CodexOps.Load(out CodexDto codex, out string codexErr) == false)
					{
						return FuncResult.Error(codexErr);
					}

					if (CodexRules.AddKill(codex, boss.MonsterID, 1) == true)
					{
						codexTx = CodexOps.ToUpdate(codex);
					}

					response.rooms = opened.ToArray();
				}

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

				if (cleared == true)
				{
					one.Clear();
					WorldBossRules.RollBoss(boss, run.seed, run.daily, bonusPermille, run.firstKill, one);
					pick(one, run.runId, WorldBossRules.BossSlot, 0, picked, grants, uids);
				}

				FieldRewardResult granted = FieldRewardGrant.GrantRun(null, costs, true, grants, uids, exp, field, codexTx, out string grantErr);
				if (granted == null)
				{
					return FuncResult.Error(grantErr);
				}

				if (cleared == true)
				{
					response.spent = CurrencyUtil.ToSpentDto((costs != null) ? costs : new List<CurrencyCost>());
				}

				// 처치를 인정하지 않은 판도 보스 기록을 돌려준다 — 클라이언트가 처치 순간 먼저 바꾼 기록을 되돌린다.
				if (req.bossKilled == true || cleared == true)
				{
					response.boss = WorldBossRules.GetBoss(field, boss.ID, true);
				}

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
