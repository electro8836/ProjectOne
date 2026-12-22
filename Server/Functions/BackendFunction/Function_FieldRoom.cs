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
					return FuncResult.Error(FieldRoomClearRequest.NotClearableError + " " + req.roomId + " kills " + FieldRoomRules.GetClearKills(field, req.roomId));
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
			List<RolledReward> rolled = new List<RolledReward>();
			RewardRoller.Roll(rewardGroupId, currencyBonusPermille, new ServerRandomSource(), rolled, null);
			return GrantRolled(rolled, null, field, null, out error);
		}

		// 이미 굴린 보상을 지급한다 — 월드보스 정산 · 보물상자가 쓴다.
		// costs — 보상과 함께 차감할 재화(월드보스 소환석). 모자라면 아무것도 저장하지 않고 null. 없으면 null.
		public static FieldRewardResult GrantRolled(List<RolledReward> rolled, List<CurrencyCost> costs, FieldSessionDto field, TransactionValue extraTx, out string error)
		{
			return GrantRun(rolled, costs, false, null, null, 0, field, extraTx, out error);
		}

		// rolled(서버 채번 UID)와 kills(지정 UID)를 한 트랜잭션으로 지급한다. 결과에는 rolled 만 싣는다. 없으면 null.
		// 균열 정산은 kills 만 쓴다 — 클라이언트가 주울 때 이미 받은 것이라 장비는 그때 매긴 UID(EquipmentUid.ForRiftDrop)를 그대로 쓴다. killExp 는 캐릭터 경험치다.
		// spendAvailable — 모자란 재화를 거절하지 않고 있는 만큼만 차감한다(costs 의 수량을 실제 차감량으로 줄인다).
		public static FieldRewardResult GrantRun(List<RolledReward> rolled, List<CurrencyCost> costs, bool spendAvailable, List<RolledReward> kills, List<long> killUids, int killExp, FieldSessionDto field, TransactionValue extraTx, out string error)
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

			if (costs != null && spendAvailable == true)
			{
				for (int i = 0; i < costs.Count; i++)
				{
					CurrencyCost cost = costs[i];
					cost.amount = Math.Min(cost.amount, CurrencyUtil.GetAmount(currency, cost.currency));
					costs[i] = cost;
				}
			}

			if (costs != null && CurrencyUtil.TrySpendAll(currency, costs) == false)
			{
				error = "not enough currency";
				return null;
			}

			RewardApplier applier = new RewardApplier(inventory, currency, pet, costume);
			applier.AutoDecompose = true;
			applier.Runes = rune;
			if (rolled != null)
			{
				applier.ApplyAll(rolled);
			}

			// 결과(Granted)에 rolled 만 남도록 kills 는 그 다음에 지급한다.
			FieldRewardResult result = new FieldRewardResult();
			result.rewards = applier.Granted;
			result.equipments = applier.Equipments;
			if (kills != null)
			{
				for (int i = 0; i < kills.Count; i++)
				{
					applier.Apply(kills[i], killUids[i]);
				}
			}

			int levelKeyBefore = RankOps.LevelKey(character);
			if (killExp > 0)
			{
				CharacterRules.AddExp(character, killExp);
			}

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

			if (killExp > 0)
			{
				tx.Add(TransactionValue.SetUpdate("USER_CHARACTER", new Where(), MyData.ToParam(character)));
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

			// 펫을 얻었거나 레벨이 올랐으면 전투력 · 레벨 순위가 바뀐다.
			if (applier.PetChanged == true || RankOps.LevelKey(character) != levelKeyBefore)
			{
				RankOps.Refresh(loadout, inventory, character, rune, pet, costume);
			}

			return result;
		}
	}
}
