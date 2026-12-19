using System;
using System.Collections.Generic;
using System.IO;
using BackEnd;
using EDT;
using Newtonsoft.Json;
using ProjectOne.Shared;

namespace BackendFunction
{
	// 필드 방 진행 (월드진행 설계 4·5장) — 수호자 조우 승리(최초 클리어), 층 보스 재도전, 층 완주 보상.
	//
	// 공략 처치 수 · 방 게이지 · 게이지 상자(바인딩 보상)는 배치 정산이 검증된 처치로만 쌓는다. 클리어 요청은
	// 아직 정산되지 않은 처치 · 사냥 중 사망을 실어 그 몫만 먼저 반영한 뒤(FieldSettlement.CreditGaugeAhead) 판정한다.
	// 방 입장 · 사냥 중 사망은 따로 요청하지 않는다 — 정산에 실려 온다(FieldSettlement). 공략 처치 수는 되돌리지 않고 다 채웠는지만 본다.
	public class FieldRoomFunctions
	{
		public Stream FieldRoomClear()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				FieldRoomClearRequest req = parse<FieldRoomClearRequest>();
				Table_FieldRoom.Row room = (req != null) ? Table_FieldRoom.Get(req.roomId) : null;
				if (room == null)
				{
					return FuncResult.Error("invalid room");
				}

				if (MyData.Load("USER_FIELD", out FieldSessionDto field, out string fieldErr) == false)
				{
					return FuncResult.Error(fieldErr);
				}

				FieldRoomRules.EnsureDefaults(field);
				FieldSettlement.CreditGaugeAhead(field, req.sessionSeed, req.kills, req.deaths);

				List<FieldRoomDto> changed = new List<FieldRoomDto>();
				if (FieldRoomRules.TryClear(field, room, changed) == false)
				{
					return FuncResult.Error("room not clearable " + req.roomId + " kills " + FieldRoomRules.GetClearKills(field, req.roomId));
				}

				FieldRewardResult granted = FieldRewardGrant.Grant(room.FirstRewardGroupID, field, out string grantErr);
				if (granted == null)
				{
					return FuncResult.Error(grantErr);
				}

				FieldRoomClearResponse response = new FieldRoomClearResponse();
				response.success = true;
				response.rewards = granted.rewards;
				response.equipments = granted.equipments;
				response.rooms = changed.ToArray();
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// 층 보스 재도전 시작 — 첫 처치한 보스 방에서 갱신일마다 1회. [도전] 을 누를 때 그날의 횟수를 쓴다 (월드진행 설계 5.4).
		public Stream FieldBossRetryStart()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				FieldBossRetryStartRequest req = parse<FieldBossRetryStartRequest>();
				Table_FieldRoom.Row room = (req != null) ? Table_FieldRoom.Get(req.roomId) : null;
				if (room == null)
				{
					return FuncResult.Error("invalid room");
				}

				if (MyData.Load("USER_FIELD", out FieldSessionDto field, out string fieldErr) == false)
				{
					return FuncResult.Error(fieldErr);
				}

				FieldRoomRules.EnsureDefaults(field);
				int today = ResetDay.FromUtc(DateTime.UtcNow);
				if (FieldRoomRules.TryStartBossRetry(field, room, today, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) == false)
				{
					return FuncResult.Error(FieldRoomRules.BossRetryUnavailableError + " " + req.roomId);
				}

				var update = Backend.GameData.Update("USER_FIELD", new Where(), MyData.ToParam(field));
				if (!update.IsSuccess())
				{
					return FuncResult.Error("USER_FIELD update failed: " + update.GetErrorCode());
				}

				FieldBossRetryStartResponse response = new FieldBossRetryStartResponse();
				response.success = true;
				response.resetDay = today;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// 층 보스 재도전 승리 — 시작한 재도전의 보상을 한 번 준다.
		public Stream FieldBossRetry()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				FieldBossRetryRequest req = parse<FieldBossRetryRequest>();
				Table_FieldRoom.Row room = (req != null) ? Table_FieldRoom.Get(req.roomId) : null;
				if (room == null)
				{
					return FuncResult.Error("invalid room");
				}

				if (MyData.Load("USER_FIELD", out FieldSessionDto field, out string fieldErr) == false)
				{
					return FuncResult.Error(fieldErr);
				}

				FieldRoomRules.EnsureDefaults(field);
				int today = ResetDay.FromUtc(DateTime.UtcNow);
				if (FieldRoomRules.TryClaimBossRetry(field, room, today, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) == false)
				{
					return FuncResult.Error("boss retry not started " + req.roomId);
				}

				FieldRewardResult granted = FieldRewardGrant.Grant(room.RetryRewardGroupID, field, out string grantErr);
				if (granted == null)
				{
					return FuncResult.Error(grantErr);
				}

				FieldBossRetryResponse response = new FieldBossRetryResponse();
				response.success = true;
				response.rewards = granted.rewards;
				response.equipments = granted.equipments;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// 층 완주 보상 — 층의 모든 방을 클리어했으면 층마다 1회.
		public Stream FieldFloorReward()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				FieldFloorRewardRequest req = parse<FieldFloorRewardRequest>();
				Table_Field.Row floor = (req != null) ? Table_Field.Get(req.fieldId) : null;
				if (floor == null || floor.CompleteRewardGroupID <= 0)
				{
					return FuncResult.Error("invalid floor");
				}

				if (MyData.Load("USER_FIELD", out FieldSessionDto field, out string fieldErr) == false)
				{
					return FuncResult.Error(fieldErr);
				}

				FieldRoomRules.EnsureDefaults(field);
				if (FieldRoomRules.TryClaimFloorReward(field, floor.ID) == false)
				{
					return FuncResult.Error("floor not complete or already rewarded " + req.fieldId);
				}

				FieldRewardResult granted = FieldRewardGrant.Grant(floor.CompleteRewardGroupID, field, out string grantErr);
				if (granted == null)
				{
					return FuncResult.Error(grantErr);
				}

				FieldFloorRewardResponse response = new FieldFloorRewardResponse();
				response.success = true;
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
	}

	public sealed class FieldRewardResult
	{
		public GrantedRewardDto[] rewards;
		public EquipmentInstanceDto[] equipments;
	}

	// 필드 보상 그룹 지급 — 굴려서 지급하고 USER_FIELD 와 함께 원자 저장한다.
	public static class FieldRewardGrant
	{
		// 실패하면 null. 상자에는 장비·수집품(펫·코스튬)·룬이 섞일 수 있다 — 필드보스 정산과 같은 묶음을 싣는다.
		public static FieldRewardResult Grant(int rewardGroupId, FieldSessionDto field, out string error)
		{
			return Grant(rewardGroupId, 0, field, out error);
		}

		// currencyBonusPermille — 재화 수량 보너스(퍼밀). 제단 학살의 처치 수 비례 보상이 쓴다.
		public static FieldRewardResult Grant(int rewardGroupId, int currencyBonusPermille, FieldSessionDto field, out string error)
		{
			return Grant(rewardGroupId, currencyBonusPermille, field, null, out error);
		}

		// extraTx — 보상과 함께 저장할 행(제단 완료 의뢰 진행 등). 없으면 null.
		public static FieldRewardResult Grant(int rewardGroupId, int currencyBonusPermille, FieldSessionDto field, TransactionValue extraTx, out string error)
		{
			List<RolledReward> rolled = new List<RolledReward>();
			RewardRoller.Roll(rewardGroupId, currencyBonusPermille, new ServerRandomSource(), rolled, null);
			return GrantRolled(rolled, null, field, extraTx, out error);
		}

		// 이미 굴린 보상을 지급한다 — 여러 그룹을 배수만큼 굴리는 월드보스 정산이 쓴다.
		// costs — 보상과 함께 차감할 재화(월드보스 입장 소환석). 모자라면 아무것도 저장하지 않고 null. 없으면 null.
		public static FieldRewardResult GrantRolled(List<RolledReward> rolled, List<CurrencyCost> costs, FieldSessionDto field, TransactionValue extraTx, out string error)
		{
			error = null;

			if (MyData.Load("USER_LOADOUT", out LoadoutDto loadout, out string loadoutErr) == false)
			{
				error = loadoutErr;
				return null;
			}

			if (MyData.Load("USER_INVENTORY", out InventoryDto inventory, out string invErr) == false)
			{
				error = invErr;
				return null;
			}

			if (MyData.Load("USER_CURRENCY", out CurrencyDto currency, out string curErr) == false)
			{
				error = curErr;
				return null;
			}

			if (MyData.Load("USER_CHARACTER", out CharacterDto character, out string characterErr) == false)
			{
				error = characterErr;
				return null;
			}

			if (MyData.Load("USER_RUNE", out RuneDto rune, out string runeErr) == false)
			{
				error = runeErr;
				return null;
			}

			if (MyData.Load("USER_PET", out PetDto pet, out string petErr) == false)
			{
				error = petErr;
				return null;
			}

			if (MyData.Load("USER_COSTUME", out CostumeDto costume, out string costumeErr) == false)
			{
				error = costumeErr;
				return null;
			}

			if (costs != null && CurrencyUtil.TrySpendAll(currency, costs) == false)
			{
				error = "not enough currency";
				return null;
			}

			RewardApplier applier = new RewardApplier(inventory, currency, pet, costume);
			applier.AutoDecompose = true;
			applier.Runes = rune;
			applier.ApplyAll(rolled);

			List<TransactionValue> tx = new List<TransactionValue>();
			tx.Add(TransactionValue.SetUpdate("USER_FIELD", new Where(), MyData.ToParam(field)));
			tx.Add(TransactionValue.SetUpdate("USER_INVENTORY", new Where(), MyData.ToParam(inventory)));
			tx.Add(TransactionValue.SetUpdate("USER_CURRENCY", new Where(), MyData.ToParam(currency)));

			if (applier.PetChanged == true)
			{
				tx.Add(TransactionValue.SetUpdate("USER_PET", new Where(), MyData.ToParam(pet)));
			}

			if (applier.CostumeChanged == true)
			{
				tx.Add(TransactionValue.SetUpdate("USER_COSTUME", new Where(), MyData.ToParam(costume)));
			}

			if (applier.RuneChanged == true)
			{
				tx.Add(TransactionValue.SetUpdate("USER_RUNE", new Where(), MyData.ToParam(rune)));
			}

			if (extraTx != null)
			{
				tx.Add(extraTx);
			}

			var txResult = Backend.GameData.TransactionWriteV2(tx);
			if (!txResult.IsSuccess())
			{
				error = "Transaction failed: " + txResult.GetErrorCode();
				return null;
			}

			// 펫을 얻었으면 전투력이 바뀐다.
			if (applier.PetChanged == true)
			{
				RankOps.Refresh(loadout, inventory, character, rune, pet, costume);
			}

			FieldRewardResult result = new FieldRewardResult();
			result.rewards = applier.Granted;
			result.equipments = applier.Equipments;
			return result;
		}
	}
}
