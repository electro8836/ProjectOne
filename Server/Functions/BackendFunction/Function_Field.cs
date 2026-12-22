using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using BackEnd;
using EDT;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ProjectOne.Shared;

namespace BackendFunction
{
	// 필드 처치 배치 정산 — 클라가 모아 보낸 처치를 같은 시드로 재현해 경험치와 "주운 보상"만 지급한다.
	//
	// 클라는 처치마다 KillSeed(세션 시드, killIndex, monsterId) 로 굴린 결과를 로컬에 먼저 반영하고,
	// 드랍 정리가 끝난 처치를 killIndex 순서로 보낸다. 서버는 결과를 믿지 않고 직접 다시 굴린다.
	//
	// 시드는 "그 처치라면 그 보상"만 보장한다 — 처치 자체가 진짜인지는 아래 상한 검증으로 막는다.
	public class FieldSettlement
	{
		// 처치 수 상한 — 넘친 처치는 버리지 않고 다음 정산으로 미룬다.
		// 방은 동시 30마리를 0.3초마다 무리째 채우므로 빈 시간 없이 쓸어 담는 경우를 기준으로 잡았다.
		private const double MaxKillsPerSecond = 10.0;

		// 한 번에 인정하는 최대 시간 — 방치 모드 정산 주기(클라 FieldSettleTicker, 60분)에 늦은 전송 여유를 더했다.
		private const double MaxWindowSeconds = 5400.0;

		// 처치 시점과 정산 시점의 차이(드랍 수명 60초 + 전송 주기)를 흡수하는 여유.
		private const double SettleLagSeconds = 60.0;
		private const int KillBurst = 30;

		// 처치 1건에서 추적하는 보상 수 상한 — pickedMask 비트 수(클라 FieldKillLedger.MaxTrackedRewards).
		private const int MaxTrackedRewards = 64;

		// 보너스 퍼밀 상한. 지금은 Exp/Gold 보너스 옵션 데이터가 없다.
		// TODO — 서버 스탯 계산이 생기면 장비·마스터리·펫 이론 최대치로 교체한다.
		private const int MaxBonusPermille = 1000;

		// 정산이 읽는 행 — 한꺼번에 읽는다. 펫 · 코스튬 · 룬은 드물게 쓰여 나왔을 때만 따로 읽는다.
		private static readonly List<string> _settleTables = new List<string>
		{
			"USER_FIELD", "USER_INVENTORY", "USER_CURRENCY", "USER_CHARACTER",
			"USER_HEROPASS", "USER_MERCENARY", CodexOps.Table, TalentOps.Table
		};

		// 세션이 바뀌어(재로그인) 이 배치를 받을 수 없을 때 — 클라가 원장을 전부 비우게 한다.
		private const int DiscardAllIndex = int.MaxValue;

		// 검증용 정적 데이터 — 테이블 로드 후 한 번만 만든다.
		private static Dictionary<int, HashSet<int>> _spawnGroupsByMonster;
		private static int _maxMonsterLevel;

		// 주기 · 일시정지 · 종료 정산 — 처치 배치는 다른 요청과 같이 본문의 FieldSettleKey 칸에 실려 오고,
		// 진입점이 먼저 정산해 결과를 응답에 붙인다(SettleAttached · Attach). 이 action 자체는 할 일이 없다.
		public Stream FieldSettle()
		{
			ServerResponse response = new ServerResponse();
			response.success = true;
			return FuncResult.Json(response);
		}

		// 요청에 실린 정산을 처리한다 — 진입점이 action 핸들러보다 먼저 부른다. 실린 것이 없으면 null.
		// 정산은 따로 저장한다 — 뒤따르는 요청이 거절돼도 처치는 반영된다. 뒤따르는 요청은 저장된 값을 다시 읽는다.
		public static FieldSettleResult SettleAttached()
		{
			if (Backend.HasKey(FunctionName.FieldSettleKey) == false)
			{
				return null;
			}

			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return failed(loadErr);
				}

				buildValidationData();

				FieldSettleRequest req = JsonConvert.DeserializeObject<FieldSettleRequest>(Backend.Content[FunctionName.FieldSettleKey].ToString());
				if (req == null)
				{
					return failed("settle parse failed");
				}

				return settleRequest(req);
			}
			catch (Exception ex)
			{
				return failed("Server Error: " + ex.ToString());
			}
			finally
			{
				// 정산이 읽어 두고 쓰지 않은 행이 뒤따르는 요청에 옛 값으로 넘어가지 않게 한다.
				MyData.ClearPreloaded();
			}
		}

		// 응답 본문에 정산 결과를 붙인다(FieldSettleEnvelope).
		public static Stream Attach(Stream response, FieldSettleResult settled)
		{
			JObject body = JObject.Parse(RequestOps.ReadAll(response));
			body[FunctionName.FieldSettleKey] = JObject.FromObject(settled);
			return Backend.StringToStream(body.ToString(Formatting.None));
		}

		private static FieldSettleResult settleRequest(FieldSettleRequest req)
		{
			List<FieldKillDto> kills = (req.kills != null) ? FieldKillBatch.Unpack(req.kills) : new List<FieldKillDto>();
			if (kills != null && kills.Count > 0)
			{
				MyData.Preload(_settleTables);
			}

			if (MyData.Load("USER_FIELD", out FieldSessionDto field, out string fieldErr) == false)
			{
				return failed(fieldErr);
			}

			FieldRoomRules.EnsureDefaults(field);
			bool visited = applyVisits(field, req.visits);

			// 접속 중임을 적는다 — 오프라인 시간은 마지막 정산부터 센다(오프라인보상 설계 2.1). 방문처럼 저장 여부에 함께 친다.
			// 로그인 전에 보내는 지난 접속의 처치는 뺀다 — 그 사이가 곧 오프라인 시간이다.
			if (req.resume == false)
			{
				visited |= OfflineRules.Touch(field, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
			}

			// 세션 확인 — 맵 이동·재로그인으로 시드가 바뀌었으면 이 배치는 재현할 수 없다. 방문은 세션과 무관하다.
			if (req.sessionSeed != field.seed)
			{
				return rejectAndSave(field, visited, FieldSettleResult.StaleSessionError, DiscardAllIndex);
			}

			// 풀 수 없는 묶음(손상·조작)은 다시 보내도 같다 — 클라가 비우게 한다.
			if (kills == null)
			{
				return rejectAndSave(field, visited, "invalid kill batch", DiscardAllIndex);
			}

			SettleResult result = settle(field, kills, req.deaths);
			switch (result.status)
			{
				case SettleStatus.Error:
					return failed(result.message);

				case SettleStatus.Nothing:
				{
					if (visited == true || result.fieldChanged == true)
					{
						string saveErr = saveField(field);
						if (saveErr != null)
						{
							return failed(saveErr);
						}
					}

					return succeed(field, 0);
				}

				// 다시 보내도 이어지지 않는다 — 클라가 비우게 한다.
				case SettleStatus.Gap:
					return rejectAndSave(field, visited == true || result.fieldChanged == true, "rejected: " + result.message, DiscardAllIndex);

				case SettleStatus.Discarded:
					return rejectAndSave(field, true, "rejected: " + result.message, field.nextKillIndex);
			}

			List<TransactionValue> tx = new List<TransactionValue>();
			tx.Add(TransactionValue.SetUpdate("USER_FIELD", new Where(), toParam(field)));
			tx.AddRange(result.dataTx);

			var txResult = Backend.GameData.TransactionWriteV2(tx);
			if (!txResult.IsSuccess())
			{
				return failed("Transaction failed: " + txResult.GetErrorCode());
			}

			if (result.rankChanged == true)
			{
				result.RefreshRank();
			}

			return succeed(field, result.deniedBoxes);
		}

		// FieldSessionRotate — 로딩(맵 이동) 시점. 남은 처치를 정산하고 새 시드를 발급한다.
		//
		// 로딩 중에는 처치가 없고 바닥 드랍도 모두 정리되므로, 여기서 끊으면 옛 시드와 새 시드가 섞이지 않는다.
		// 정산이 폐기돼도(조작 의심) 교체는 진행한다 — 세션을 바꾸는 것이 이 호출의 본래 목적이다.
		public Stream FieldSessionRotate()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				buildValidationData();

				if (Backend.HasKey("req") == false)
				{
					return FuncResult.Error("req key is not exist");
				}

				FieldRotateRequest req = JsonConvert.DeserializeObject<FieldRotateRequest>(Backend.Content["req"].ToString());
				if (req == null)
				{
					return FuncResult.Error("req parse failed");
				}

				List<FieldKillDto> kills = FieldKillBatch.Unpack(req.kills);
				if (kills != null && kills.Count > 0)
				{
					MyData.Preload(_settleTables);
				}

				if (MyData.Load("USER_FIELD", out FieldSessionDto field, out string fieldErr) == false)
				{
					return FuncResult.Error(fieldErr);
				}

				// 방문은 세션과 무관하다 — 교체 전에 반영해 응답의 field 가 클라 진행과 맞게 한다.
				FieldRoomRules.EnsureDefaults(field);
				applyVisits(field, req.visits);
				OfflineRules.Touch(field, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

				// 시드가 다르면(다른 기기 재로그인 등) 이 처치들은 재현할 수 없다 — 정산 없이 교체만 한다.
				SettleResult result = SettleResult.NothingToDo;
				string dropReason = null;
				if (kills == null)
				{
					dropReason = "invalid kill batch";
				}
				else if (req.sessionSeed != field.seed)
				{
					dropReason = (kills.Count > 0) ? FieldSettleResult.StaleSessionError : null;
				}
				else
				{
					result = settle(field, kills, req.deaths);
					if (result.status == SettleStatus.Error)
					{
						return FuncResult.Error(result.message);
					}

					dropReason = result.message;
				}

				// 상한에 걸려 남은 처치가 있으면 교체하지 않는다 — 교체하면 사라진다. 클라는 옛 세션을 이어 쓰며 다시 보낸다.
				if (result.truncated == false)
				{
					FieldSessions.Renew(field);
				}

				List<TransactionValue> tx = new List<TransactionValue>();
				tx.Add(TransactionValue.SetUpdate("USER_FIELD", new Where(), toParam(field)));
				if (result.status == SettleStatus.Settled)
				{
					tx.AddRange(result.dataTx);
				}

				var txResult = Backend.GameData.TransactionWriteV2(tx);
				if (!txResult.IsSuccess())
				{
					return FuncResult.Error("Transaction failed: " + txResult.GetErrorCode());
				}

				if (result.status == SettleStatus.Settled && result.rankChanged == true)
				{
					result.RefreshRank();
				}

				if (result.truncated == true)
				{
					return FuncResult.Error("unsettled kills left");
				}

				FieldRotateResponse response = new FieldRotateResponse();
				response.success = true;
				response.error = (dropReason != null) ? "rejected: " + dropReason : null;
				response.field = field;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// ── 정산 핵심 ─────────────────────────────────────────────────

		private enum SettleStatus
		{
			Settled,		// 지급 완료 — dataTx 를 저장해야 한다
			Nothing,		// 새로 정산할 처치가 없다
			Gap,			// 처치 번호가 이어지지 않는다 — 처치는 반영하지 않았다(앞서 반영한 사망은 fieldChanged)
			Discarded,		// 조작·이상치 — 지급 없이 인덱스만 넘겼다(field 만 저장)
			Error			// 데이터 로드 실패 등 — 아무것도 바꾸지 않았다
		}

		private sealed class SettleResult
		{
			public static readonly SettleResult NothingToDo = new SettleResult(SettleStatus.Nothing, null);

			public readonly SettleStatus status;
			public readonly string message;

			// 레벨이 올랐거나 펫을 얻었다 — 저장 뒤 랭킹을 갱신한다.
			public bool rankChanged;

			// 게이지가 모자라 주지 않은 상자 수
			public int deniedBoxes;

			// 상한에 걸려 이번에 정산하지 못한 처치가 남았다.
			public bool truncated;

			// 처치는 정산하지 않았지만 field 가 바뀌었다(사냥 중 사망 반영) — field 를 저장해야 한다.
			public bool fieldChanged;
			public readonly List<TransactionValue> dataTx = new List<TransactionValue>();

			// 정산이 이미 읽은 데이터 — 랭킹 갱신이 다시 읽지 않게 넘긴다. 읽지 않은 것은 null.
			public InventoryDto inventory;
			public CharacterDto character;
			public RuneDto rune;
			public PetDto pet;
			public CostumeDto costume;
			public CodexDto codex;
			public TalentDto talent;

			public SettleResult(SettleStatus status, string message)
			{
				this.status = status;
				this.message = message;
			}

			public void RefreshRank()
			{
				RankOps.Refresh(null, inventory, character, rune, pet, costume, null, codex, talent);
			}
		}

		// 처치 목록을 검증·재현해 유저 데이터를 바꾼다. 저장은 호출자가 USER_FIELD 와 함께 한다.
		// Settled·Discarded 면 field(nextKillIndex·lastSettleUnixMs)도 갱신돼 있다.
		// 사냥 중 사망(deaths)은 처치 사이 제자리에서 게이지를 깎는다 — 그 앞 처치가 모두 쌓인 사망만 반영한다.
		private static SettleResult settle(FieldSessionDto field, List<FieldKillDto> kills, FieldDeathDto[] deaths)
		{
			// 1. 이미 정산된 처치는 건너뛴다(응답 유실 후 재전송).
			int settled = 0;
			while (settled < kills.Count && kills[settled].killIndex < field.nextKillIndex)
			{
				settled++;
			}

			kills.RemoveRange(0, settled);

			// 이미 게이지가 쌓인 처치 뒤의 사망은 지금 반영할 수 있다.
			bool deathApplied = applyDeaths(field, deaths, getCreditedIndex(field));
			if (kills.Count == 0)
			{
				SettleResult nothing = new SettleResult(SettleStatus.Nothing, null);
				nothing.fieldChanged = deathApplied;
				return nothing;
			}

			// 번호를 건너뛰면 좋은 보상이 나오는 처치만 골라 보낼 수 있다(시드는 클라가 안다).
			if (kills[0].killIndex != field.nextKillIndex)
			{
				SettleResult gap = new SettleResult(SettleStatus.Gap, "kill index gap " + field.nextKillIndex + " -> " + kills[0].killIndex);
				gap.fieldChanged = deathApplied;
				return gap;
			}

			long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

			// 2. 처치 수 상한 — 지난 시간으로 가능한 최대 처치 수와 한 번에 처리할 수 있는 수. 넘친 몫은 클라가 다음에 다시 보낸다.
			int allowed = Math.Min(getAllowedKills(field, nowMs), FieldKillBatch.MaxPerSettle);
			bool truncated = kills.Count > allowed;
			if (truncated == true)
			{
				kills.RemoveRange(allowed, kills.Count - allowed);
				if (kills.Count == 0)
				{
					SettleResult waiting = new SettleResult(SettleStatus.Nothing, null);
					waiting.truncated = true;
					waiting.fieldChanged = deathApplied;
					return waiting;
				}
			}

			// 3. 유저 데이터 로드
			if (MyData.Load("USER_INVENTORY", out InventoryDto inventory, out string invErr) == false)
			{
				return new SettleResult(SettleStatus.Error, invErr);
			}

			if (MyData.Load("USER_CURRENCY", out CurrencyDto currency, out string curErr) == false)
			{
				return new SettleResult(SettleStatus.Error, curErr);
			}

			if (MyData.Load("USER_CHARACTER", out CharacterDto character, out string characterErr) == false)
			{
				return new SettleResult(SettleStatus.Error, characterErr);
			}

			if (HeroPassOps.Load(out HeroPassDto heroPass, out string heroPassErr) == false)
			{
				return new SettleResult(SettleStatus.Error, heroPassErr);
			}

			if (CodexOps.Load(out CodexDto codex, out string codexErr) == false)
			{
				return new SettleResult(SettleStatus.Error, codexErr);
			}

			// 재능은 전투력에 든다 — 랭킹 갱신이 다시 읽지 않게 함께 읽어 둔다.
			if (TalentOps.Load(out TalentDto talent, out string talentErr) == false)
			{
				return new SettleResult(SettleStatus.Error, talentErr);
			}

			// 4. 처치별 검증 → 재현. 전부 끝난 뒤에 지급한다 — 하나라도 어긋나면 게이지·보상을 건드리지 않고 배치를 버린다.
			FieldRoomRules.EnsureDefaults(field);
			List<List<RolledReward>> drops = new List<List<RolledReward>>(kills.Count);
			for (int i = 0; i < kills.Count; i++)
			{
				string invalid = validateKill(field, kills[i]);
				if (invalid != null)
				{
					return discard(field, kills, nowMs, invalid + " at kill " + kills[i].killIndex);
				}

				List<RolledReward> rolled = rollDrops(field, kills[i]);

				// 존재하지 않는 보상 인덱스를 주웠다고 하면 조작이다.
				int tracked = Math.Min(rolled.Count, MaxTrackedRewards);
				long validBits = (tracked >= MaxTrackedRewards) ? -1L : (1L << tracked) - 1;
				if ((kills[i].pickedMask & ~validBits) != 0)
				{
					return discard(field, kills, nowMs, "invalid pickedMask at kill " + kills[i].killIndex);
				}

				drops.Add(rolled);
			}

			// 5. 주운 보상·게이지·상자·경험치 지급
			int levelKeyBefore = RankOps.LevelKey(character);
			RewardApplier applier = new RewardApplier(inventory, currency);
			applier.AutoDecompose = true;

			RuneDto rune = null;
			PetDto pet = null;
			CostumeDto costume = null;

			SettleResult result = new SettleResult(SettleStatus.Settled, null);
			result.truncated = truncated;

			// 처치 경험치 합 — 캐릭터에 적립한다(스킬성장 설계 2.4).
			int expSum = 0;
			bool codexChanged = false;
			List<RolledReward> grants = new List<RolledReward>();
			List<long> grantUids = new List<long>();

			for (int i = 0; i < kills.Count; i++)
			{
				FieldKillDto kill = kills[i];
				grants.Clear();
				grantUids.Clear();

				List<RolledReward> rolled = drops[i];
				for (int r = 0; r < rolled.Count && r < MaxTrackedRewards; r++)
				{
					if (((kill.pickedMask >> r) & 1L) != 0)
					{
						grants.Add(rolled[r]);
						grantUids.Add(rolled[r].isEquipment ? EquipmentUid.ForFieldDrop(field.epoch, kill.killIndex, r) : 0);
					}
				}

				if (kill.killIndex >= field.gaugeKillIndex)
				{
					applyDeaths(field, deaths, kill.killIndex);
				}

				collectBoxes(field, kill, ResetDay.FromUtc(DateTime.UtcNow), grants, grantUids, result);

				for (int g = 0; g < grants.Count; g++)
				{
					// 룬·수집품은 드물게 나온다 — 나온 배치에서만 읽는다.
					if (grants[g].type == RewardType.Item && CollectionRules.IsCollection(grants[g].itemId) == true)
					{
						if (CollectionRules.IsRune(grants[g].itemId) == true)
						{
							if (rune == null && MyData.Load("USER_RUNE", out rune, out string runeErr) == false)
							{
								return new SettleResult(SettleStatus.Error, runeErr);
							}

							applier.Runes = rune;
						}
						else if (applier.HasCollections == false)
						{
							if (MyData.Load("USER_PET", out pet, out string petErr) == false)
							{
								return new SettleResult(SettleStatus.Error, petErr);
							}

							if (MyData.Load("USER_COSTUME", out costume, out string costumeErr) == false)
							{
								return new SettleResult(SettleStatus.Error, costumeErr);
							}

							applier.SetCollections(pet, costume);
						}
					}

					applier.Apply(grants[g], grantUids[g]);
				}

				int exp = MonsterExp.Calc(kill.monsterId, kill.level, kill.expBonusPermille);
				if (exp > 0)
				{
					expSum += exp;
				}

				// 히어로패스 활동·도감 처치 수.
				// 월드보스는 판 정산(WorldBossSettle)이 처치를 인정할 때 센다 — 여기서 세면 두 번 쌓인다.
				HeroPassOps.CountKill(heroPass, kill.monsterId);
				if (CodexRules.IsWorldBoss(kill.monsterId) == false && CodexRules.AddKill(codex, kill.monsterId, 1) == true)
				{
					codexChanged = true;
				}
			}

			CharacterRules.AddExp(character, expSum);

			field.nextKillIndex = kills[kills.Count - 1].killIndex + 1;
			useKillTime(field, kills.Count, nowMs);
			removeAheadBoxes(field);
			applyDeaths(field, deaths, getCreditedIndex(field));

			result.rankChanged = RankOps.LevelKey(character) != levelKeyBefore || applier.PetChanged == true;
			result.inventory = inventory;
			result.character = character;
			result.rune = rune;
			result.pet = pet;
			result.costume = costume;
			result.codex = codex;
			result.talent = talent;

			result.dataTx.Add(TransactionValue.SetUpdate("USER_CHARACTER", new Where(), toParam(character)));
			result.dataTx.Add(HeroPassOps.ToUpdate(heroPass));
			if (applier.InventoryChanged == true)
			{
				result.dataTx.Add(TransactionValue.SetUpdate("USER_INVENTORY", new Where(), toParam(inventory)));
			}

			if (applier.CurrencyChanged == true)
			{
				result.dataTx.Add(TransactionValue.SetUpdate("USER_CURRENCY", new Where(), toParam(currency)));
			}

			if (applier.RuneChanged == true)
			{
				result.dataTx.Add(TransactionValue.SetUpdate("USER_RUNE", new Where(), toParam(rune)));
			}

			if (applier.PetChanged == true)
			{
				result.dataTx.Add(TransactionValue.SetUpdate("USER_PET", new Where(), toParam(pet)));
			}

			if (applier.CostumeChanged == true)
			{
				result.dataTx.Add(TransactionValue.SetUpdate("USER_COSTUME", new Where(), toParam(costume)));
			}

			if (codexChanged == true)
			{
				result.dataTx.Add(CodexOps.ToUpdate(codex));
			}

			return result;
		}

		// 처치 1건의 드랍을 클라(MonsterKillReward.rollDrops)와 같은 순서(고유 → 지역)·같은 난수로 재현한다.
		private static List<RolledReward> rollDrops(FieldSessionDto field, FieldKillDto kill)
		{
			List<RolledReward> rolled = new List<RolledReward>();
			DeterministicRandom rng = new DeterministicRandom(KillSeed.Derive(field.seed, kill.killIndex, kill.monsterId));
			Table_Monster.Row monster = Table_Monster.Get(kill.monsterId);
			int countPermille = (kill.lootPermille > 0) ? kill.lootPermille : RoomMutationRules.NoMultiplier;
			RewardRoller.Roll(monster.RewardGroupID, kill.goldBonusPermille, countPermille, rng, rolled, null);
			RewardRoller.Roll(kill.spawnRewardGroupId, kill.goldBonusPermille, countPermille, rng, rolled, null);
			return rolled;
		}

		// 처치의 게이지를 쌓고, 그 처치에서 연 상자를 굴려 지급 목록에 더한다.
		// 게이지를 이미 먼저 쌓은 처치(gaugeKillIndex 미만)는 그때 확인해 둔 상자만 준다.
		private static void collectBoxes(FieldSessionDto field, FieldKillDto kill, int today,
			List<RolledReward> grants, List<long> grantUids, SettleResult result)
		{
			if (kill.roomId == 0)
			{
				return;
			}

			Table_FieldRoom.Row room = Table_FieldRoom.Get(kill.roomId);
			int boxes;
			int permille;
			int bonusGroupId;
			if (kill.killIndex < field.gaugeKillIndex)
			{
				FieldAheadBoxDto ahead = findAheadBox(field, kill.killIndex);
				boxes = (ahead != null) ? ahead.count : 0;
				permille = (ahead != null) ? ahead.countPermille : RoomMutationRules.NoMultiplier;
				bonusGroupId = (ahead != null) ? ahead.bonusGroupId : 0;
			}
			else
			{
				boxes = addGauge(field, room, kill, today, out permille, out bonusGroupId);
			}

			result.deniedBoxes += Math.Max(kill.boxCount - boxes, 0);

			int rewardIndex = FieldBoxRules.FirstRewardIndex;
			List<RolledReward> rolled = new List<RolledReward>();
			for (int b = 0; b < boxes; b++)
			{
				rolled.Clear();
				IRandomSource boxRng = FieldBoxRules.CreateRandom(field.seed, kill.killIndex, room.ID, b);
				RewardRoller.Roll(room.BoundRewardGroupID, 0, permille, boxRng, rolled, null);
				RewardRoller.Roll(FieldRoomRules.GetFloorBoundGroupId(room), 0, permille, boxRng, rolled, null);
				RewardRoller.Roll(bonusGroupId, 0, boxRng, rolled, null);
				for (int r = 0; r < rolled.Count; r++)
				{
					grants.Add(rolled[r]);
					grantUids.Add(rolled[r].isEquipment ? EquipmentUid.ForFieldDrop(field.epoch, kill.killIndex, rewardIndex) : 0);
					rewardIndex++;
				}
			}
		}

		// 처치의 게이지를 쌓고, 실제로 열 수 있는 상자 수만큼 게이지를 쓴다. 준 상자 수와 그때의 수량 배율 · 변이 추가 보상 그룹을 돌려준다.
		private static int addGauge(FieldSessionDto field, Table_FieldRoom.Row room, FieldKillDto kill, int today, out int permille, out int bonusGroupId)
		{
			permille = RoomMutationRules.NoMultiplier;
			bonusGroupId = 0;
			FieldRoomRules.AddGauge(field, room, FieldRoomRules.GaugeFor(room, Table_Monster.Get(kill.monsterId).MonsterType));

			int boxes = 0;
			int requested = Math.Min(kill.boxCount, FieldBoxRules.MaxBoxesPerKill);
			while (boxes < requested && FieldRoomRules.TryClaimBound(field, room) == true)
			{
				boxes++;
			}

			if (boxes > 0)
			{
				// 변이는 상자를 연 날 기준이다. 정산은 자정을 넘겨 늦게 올 수 있어 어제까지 받는다. 그 밖의 날은 오늘로 본다.
				int day = (kill.boxDay >= today - 1 && kill.boxDay <= today) ? kill.boxDay : today;
				RoomMutation mutation = RoomMutationRules.GetActive(field, day, room);
				permille = RoomMutationRules.GetRewardPermille(mutation);
				bonusGroupId = RoomMutationRules.GetBonusRewardGroupId(mutation);
			}

			return boxes;
		}

		private static FieldAheadBoxDto findAheadBox(FieldSessionDto field, int killIndex)
		{
			for (int i = 0; i < field.aheadBoxes.Count; i++)
			{
				if (field.aheadBoxes[i].killIndex == killIndex)
				{
					return field.aheadBoxes[i];
				}
			}

			return null;
		}

		// 정산이 끝난 처치의 기록을 지운다.
		private static void removeAheadBoxes(FieldSessionDto field)
		{
			for (int i = field.aheadBoxes.Count - 1; i >= 0; i--)
			{
				if (field.aheadBoxes[i].killIndex < field.nextKillIndex)
				{
					field.aheadBoxes.RemoveAt(i);
				}
			}
		}

		// 아직 쓰지 않은 시간으로 인정하는 최대 처치 수.
		private static int getAllowedKills(FieldSessionDto field, long nowMs)
		{
			double elapsed = (field.lastSettleUnixMs > 0) ? (nowMs - field.lastSettleUnixMs) / 1000.0 : MaxWindowSeconds;
			double window = Math.Min(elapsed + SettleLagSeconds, MaxWindowSeconds);
			return Math.Max((int)(MaxKillsPerSecond * window) + KillBurst, 0);
		}

		// 정산한 처치 수만큼의 시간을 쓴다. 정산 시각으로 맞추면 나눠 보낼 때 남은 몫이 막히고, 연달아 보낼 때마다 여유 시간이 새로 생긴다.
		private static void useKillTime(FieldSessionDto field, int count, long nowMs)
		{
			long from = Math.Max(field.lastSettleUnixMs, nowMs - (long)(MaxWindowSeconds * 1000.0));
			field.lastSettleUnixMs = from + (long)(count * 1000.0 / MaxKillsPerSecond);
		}

		// 방 클리어 요청에 실려 온 미정산 처치의 게이지만 먼저 쌓는다 — 드랍 정리(최대 60초)를 기다리면 판정이 어긋난다.
		// 배치 정산과 같은 검증(연속 번호·처치 수 상한·처치 유효성·방 개방)을 통과해야 하고, 하나라도 어긋나면 처치는 아무것도 쌓지 않는다.
		// 쌓은 처치는 gaugeKillIndex 로 표시해 나중 배치 정산이 게이지를 두 번 주지 않게 한다. 연 상자는 aheadBoxes 에 적어 두고
		// 보상은 그 처치를 정산할 때 준다. 함께 실린 사냥 중 사망도 처치 사이 제자리에서 깎는다. 저장은 호출자가 한다. 바꿨으면 true.
		public static bool CreditGaugeAhead(FieldSessionDto field, long sessionSeed, FieldKillBatchDto requested, FieldDeathDto[] deaths)
		{
			if (sessionSeed != field.seed)
			{
				return false;
			}

			bool changed = applyDeaths(field, deaths, getCreditedIndex(field));
			if (requested == null)
			{
				return changed;
			}

			buildValidationData();

			List<FieldKillDto> kills = FieldKillBatch.Unpack(requested);
			if (kills == null)
			{
				return changed;
			}

			// 1. 배치 정산·이전 선반영이 끝난 번호 다음부터 이어져야 한다.
			int start = Math.Max(field.nextKillIndex, field.gaugeKillIndex);
			int skip = 0;
			while (skip < kills.Count && kills[skip].killIndex < start)
			{
				skip++;
			}

			kills.RemoveRange(0, skip);
			if (kills.Count == 0 || kills[0].killIndex != start)
			{
				return changed;
			}

			// 2. 처치 수 상한 — 마지막 정산 이후 처치 전체(이미 선반영한 것 포함)로 본다.
			long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
			int unsettled = kills[kills.Count - 1].killIndex + 1 - field.nextKillIndex;
			if (unsettled > getAllowedKills(field, nowMs))
			{
				return changed;
			}

			// 3. 처치별 검증 → 게이지 몫
			for (int i = 0; i < kills.Count; i++)
			{
				if (validateKill(field, kills[i]) != null)
				{
					return changed;
				}
			}

			int today = ResetDay.FromUtc(DateTime.UtcNow);
			for (int i = 0; i < kills.Count; i++)
			{
				applyDeaths(field, deaths, kills[i].killIndex);
				if (kills[i].roomId == 0)
				{
					continue;
				}

				int boxes = addGauge(field, Table_FieldRoom.Get(kills[i].roomId), kills[i], today, out int permille, out int bonusGroupId);
				if (boxes > 0)
				{
					FieldAheadBoxDto ahead = new FieldAheadBoxDto();
					ahead.killIndex = kills[i].killIndex;
					ahead.count = boxes;
					ahead.countPermille = permille;
					ahead.bonusGroupId = bonusGroupId;
					field.aheadBoxes.Add(ahead);
				}
			}

			field.gaugeKillIndex = kills[kills.Count - 1].killIndex + 1;
			applyDeaths(field, deaths, field.gaugeKillIndex);
			return true;
		}

		// 게이지까지 쌓은 처치의 끝 번호 — 사망 때 다음 처치 번호가 이 값 이하면 그 앞 처치가 모두 쌓였다.
		private static int getCreditedIndex(FieldSessionDto field)
		{
			return Math.Max(field.nextKillIndex, field.gaugeKillIndex);
		}

		// 사냥 중 사망을 번호 순서대로 반영한다 — 이미 반영한 번호는 건너뛰고, 사망 때 다음 처치 번호가 upToKillIndex 를 넘으면 멈춘다
		// (그 앞 처치의 게이지가 아직 쌓이지 않았다). 클리어한 방이면 게이지 -20%, 아니면 번호만 넘긴다. 바꿨으면 true.
		private static bool applyDeaths(FieldSessionDto field, FieldDeathDto[] deaths, int upToKillIndex)
		{
			if (deaths == null)
			{
				return false;
			}

			bool changed = false;
			for (int i = 0; i < deaths.Length; i++)
			{
				FieldDeathDto death = deaths[i];
				if (death == null || death.deathIndex < field.nextDeathIndex)
				{
					continue;
				}

				if (death.deathIndex != field.nextDeathIndex || death.killIndex > upToKillIndex)
				{
					break;
				}

				Table_FieldRoom.Row room = Table_FieldRoom.Get(death.roomId);
				if (room != null && FieldRoomRules.GetState(field, room.ID) == FieldRoomState.Cleared)
				{
					FieldRoomRules.ApplyFail(field, room);
				}

				field.nextDeathIndex++;
				changed = true;
			}

			return changed;
		}

		// 정산에 실려 온 방문을 들어간 순서대로 반영한다. 잠긴 방은 건너뛴다. 바꿨으면 true.
		private static bool applyVisits(FieldSessionDto field, int[] visits)
		{
			if (visits == null)
			{
				return false;
			}

			bool changed = false;
			for (int i = 0; i < visits.Length; i++)
			{
				if (FieldRoomRules.ApplyVisit(field, Table_FieldRoom.Get(visits[i])) == true)
				{
					changed = true;
				}
			}

			return changed;
		}

		// 조작·이상치 배치 — 지급 없이 인덱스만 넘겨 버린다. 클라 로컬 반영분은 다음 로그인에 서버값으로 정리된다.
		private static SettleResult discard(FieldSessionDto field, List<FieldKillDto> kills, long nowMs, string reason)
		{
			field.nextKillIndex = kills[kills.Count - 1].killIndex + 1;
			useKillTime(field, kills.Count, nowMs);
			removeAheadBoxes(field);
			return new SettleResult(SettleStatus.Discarded, reason);
		}

		// ── 검증 ──────────────────────────────────────────────────────

		private static string validateKill(FieldSessionDto field, FieldKillDto kill)
		{
			if (Table_Monster.Get(kill.monsterId) == null)
			{
				return "unknown monster " + kill.monsterId;
			}

			// 방 처치는 열린 방에서만 나온다(월드진행 설계 4.4).
			if (kill.roomId != 0 && (Table_FieldRoom.Get(kill.roomId) == null || FieldRoomRules.GetState(field, kill.roomId) == FieldRoomState.Locked))
			{
				return "room not open " + kill.roomId;
			}

			// 지역 드랍 그룹은 그 몬스터가 실제로 배치된 MonsterSpawn 행의 값이어야 한다(0 = 없음).
			if (kill.spawnRewardGroupId != 0)
			{
				if (_spawnGroupsByMonster.TryGetValue(kill.monsterId, out HashSet<int> groups) == false
					|| groups.Contains(kill.spawnRewardGroupId) == false)
				{
					return "invalid spawn reward group " + kill.spawnRewardGroupId + " for monster " + kill.monsterId;
				}
			}

			// TODO — 몬스터별 레벨 범위. 승급 시험처럼 스폰 그룹 밖에서 시험 레벨로 소환되는 경로가 있어 지금은 전체 최대치로 본다.
			if (kill.level < 1 || kill.level > _maxMonsterLevel)
			{
				return "invalid level " + kill.level;
			}

			// 균열 통로 전리품 배율 — 방 밖 처치에만, 최고 연쇄 × 모든 옵션 한도 안에서(균열 설계 6.1).
			if (kill.lootPermille != 0 && (kill.roomId != 0 || kill.lootPermille < RoomMutationRules.NoMultiplier || kill.lootPermille > WorldBossRules.GetMaxKillLootPermille()))
			{
				return "invalid loot permille " + kill.lootPermille;
			}

			if (kill.expBonusPermille < 0 || kill.expBonusPermille > MaxBonusPermille
				|| kill.goldBonusPermille < 0 || kill.goldBonusPermille > MaxBonusPermille)
			{
				return "bonus out of range";
			}

			return null;
		}

		private static void buildValidationData()
		{
			if (_spawnGroupsByMonster != null)
			{
				return;
			}

			Dictionary<int, HashSet<int>> groups = new Dictionary<int, HashSet<int>>();
			int maxLevel = 1;

			Dictionary<int, Table_MonsterSpawn.Row>.Enumerator se = Table_MonsterSpawn.All().GetEnumerator();
			while (se.MoveNext() == true)
			{
				Table_MonsterSpawn.Row row = se.Current.Value;
				if (groups.TryGetValue(row.MonsterID, out HashSet<int> set) == false)
				{
					set = new HashSet<int>();
					groups.Add(row.MonsterID, set);
				}

				if (row.RewardGroupID > 0)
				{
					set.Add(row.RewardGroupID);
				}

				maxLevel = Math.Max(maxLevel, row.Level);
			}

			// 필드 방도 스폰 행 레벨 대신 방 레벨로 소환한다.
			Dictionary<int, Table_FieldRoom.Row>.Enumerator fe = Table_FieldRoom.All().GetEnumerator();
			while (fe.MoveNext() == true)
			{
				maxLevel = Math.Max(maxLevel, fe.Current.Value.MonsterLevel);
			}

			// 승급 시험도 시험 레벨로 소환하고, 그 처치도 배치 정산으로 올라온다.
			Dictionary<int, Table_MercenaryTrial.Row>.Enumerator te = Table_MercenaryTrial.All().GetEnumerator();
			while (te.MoveNext() == true)
			{
				maxLevel = Math.Max(maxLevel, te.Current.Value.MonsterLevel);
			}

			// 제단 판도 단계 레벨로 소환하고, 그 처치도 배치 정산으로 올라온다.
			Dictionary<int, Table_FieldAltarStage.Row>.Enumerator ae = Table_FieldAltarStage.All().GetEnumerator();
			while (ae.MoveNext() == true)
			{
				maxLevel = Math.Max(maxLevel, ae.Current.Value.MonsterLevel);
			}

			// 균열 통로 몬스터도 그 월드 보스 레벨로 소환하고, 그 처치도 배치 정산으로 올라온다.
			Dictionary<int, Table_WorldBoss.Row>.Enumerator we = Table_WorldBoss.All().GetEnumerator();
			while (we.MoveNext() == true)
			{
				maxLevel = Math.Max(maxLevel, we.Current.Value.MonsterLevel);
			}

			_maxMonsterLevel = maxLevel;
			_spawnGroupsByMonster = groups;
		}

		// ── 응답 ──────────────────────────────────────────────────────

		// 처리하지 못했다 — nextKillIndex 가 0 이라 클라가 같은 배치를 다시 보낸다.
		private static FieldSettleResult failed(string error)
		{
			FieldSettleResult result = new FieldSettleResult();
			result.success = false;
			result.error = error;
			return result;
		}

		// 거절 — 방문을 반영했으면 field 를 저장하고, 클라가 정리할 번호를 돌려준다.
		private static FieldSettleResult rejectAndSave(FieldSessionDto field, bool save, string error, int nextKillIndex)
		{
			if (save == true)
			{
				string saveErr = saveField(field);
				if (saveErr != null)
				{
					return failed(saveErr);
				}
			}

			FieldSettleResult result = new FieldSettleResult();
			result.success = false;
			result.error = error;
			result.nextKillIndex = nextKillIndex;

			// 처치를 모두 버리게 하면 그 사이의 사망도 다시 이어 붙일 수 없다 — 함께 비우게 한다.
			result.nextDeathIndex = (nextKillIndex == DiscardAllIndex) ? DiscardAllIndex : field.nextDeathIndex;
			return result;
		}

		private static FieldSettleResult succeed(FieldSessionDto field, int deniedBoxes)
		{
			FieldSettleResult result = new FieldSettleResult();
			result.success = true;
			result.deniedBoxes = deniedBoxes;
			result.nextKillIndex = field.nextKillIndex;
			result.nextDeathIndex = field.nextDeathIndex;
			return result;
		}

		private static string saveField(FieldSessionDto field)
		{
			var updateResult = Backend.GameData.Update("USER_FIELD", new Where(), toParam(field));
			if (!updateResult.IsSuccess())
			{
				return "USER_FIELD update failed: " + updateResult.GetErrorCode();
			}

			return null;
		}

		private static Param toParam(object dto)
		{
			Param param = new Param();
			param.Add("Data", JsonConvert.SerializeObject(dto));
			return param;
		}
	}

	// 필드 세션 발급 — 로그인(GetUserData)과 로딩(FieldSessionRotate)이 함께 쓴다.
	public static class FieldSessions
	{
		// 새 시드(예측 불가 — 암호학적 난수)와 epoch(필드 드랍 장비 UID 대역)를 발급하고 처치 번호를 0 으로 되돌린다.
		public static void Renew(FieldSessionDto field)
		{
			byte[] bytes = RandomNumberGenerator.GetBytes(8);
			long seed = BitConverter.ToInt64(bytes, 0);
			if (seed == 0)
			{
				seed = 1;	// 0 은 클라에서 "세션 없음" 으로 쓴다
			}

			field.seed = seed;
			field.epoch++;
			field.nextKillIndex = 0;
			field.gaugeKillIndex = 0;
			field.nextDeathIndex = 0;
			field.aheadBoxes.Clear();

			// 이미 앞당겨 쓴 시간은 되돌려주지 않는다.
			field.lastSettleUnixMs = Math.Max(field.lastSettleUnixMs, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
		}
	}
}
