using System;
using System.Collections.Generic;
using System.IO;
using BackEnd;
using EDT;
using Newtonsoft.Json;
using ProjectOne.Shared;

namespace BackendFunction
{
	// 필드 방 진행 (월드진행 설계 4·5장) — 방 입장, 바인딩 보상, 수호자 조우 승리(최초 클리어), 실패, 층 완주 보상.
	//
	// 방 게이지는 배치 정산(FieldSettle)이 검증된 처치로만 쌓는다. 보상·클리어 요청은 아직 정산되지 않은 처치를 실어
	// 게이지 몫만 먼저 쌓은 뒤(FieldSettlement.CreditGaugeAhead) 판정한다.
	public class FieldRoomFunctions
	{
		public Stream FieldRoomEnter()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				FieldRoomEnterRequest req = parse<FieldRoomEnterRequest>();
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
				if (FieldRoomRules.TryEnter(field, room) == false)
				{
					return FuncResult.Error("room not enterable " + req.roomId);
				}

				string saveErr = saveField(field);
				if (saveErr != null)
				{
					return FuncResult.Error(saveErr);
				}

				FieldRoomEnterResponse response = new FieldRoomEnterResponse();
				response.success = true;
				response.room = FieldRoomRules.GetRoom(field, room.ID, false);
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		public Stream FieldRoomBox()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				FieldRoomBoxRequest req = parse<FieldRoomBoxRequest>();
				Table_FieldRoom.Row room = (req != null) ? Table_FieldRoom.Get(req.roomId) : null;
				if (room == null)
				{
					return FuncResult.Error("invalid room");
				}

				if (MyData.Load("USER_FIELD", out FieldSessionDto field, out string fieldErr) == false)
				{
					return FuncResult.Error(fieldErr);
				}

				if (TalentOps.Load(out TalentDto talent, out string talentErr) == false)
				{
					return FuncResult.Error(talentErr);
				}

				FieldRoomRules.EnsureDefaults(field);
				bool credited = FieldSettlement.CreditGaugeAhead(field, talent, req.sessionSeed, req.kills);
				if (FieldRoomRules.TryClaimBound(field, room) == false)
				{
					// 선반영한 게이지는 보상을 못 받아도 남겨 둔다 — 다음 배치 정산이 같은 처치를 다시 쌓지 않는다.
					if (credited == true)
					{
						string saveErr = saveField(field);
						if (saveErr != null)
						{
							return FuncResult.Error(saveErr);
						}
					}

					return FuncResult.Error("gauge not full: room " + req.roomId + " points " + FieldRoomRules.GetGauge(field, req.roomId));
				}

				// 방 변이 — 정산 시점의 날짜로 계산하고, 클리어한 변이 방이면 수량에 배율을 건다(월드진행 설계 4.7).
				RoomMutation mutation = RoomMutationRules.GetActive(field, ResetDay.FromUtc(DateTime.UtcNow), room);
				List<RolledReward> rolled = new List<RolledReward>();
				RewardRoller.Roll(room.BoundRewardGroupID, 0, TalentRules.ApplyBoxReward(talent, RoomMutationRules.GetRewardPermille(mutation)), new ServerRandomSource(), rolled, null);
				FieldRewardResult granted = FieldRewardGrant.GrantRolled(rolled, field, null, out string grantErr);
				if (granted == null)
				{
					return FuncResult.Error(grantErr);
				}

				FieldRoomBoxResponse response = new FieldRoomBoxResponse();
				response.success = true;
				response.rewards = granted.rewards;
				response.equipments = granted.equipments;
				response.room = FieldRoomRules.GetRoom(field, room.ID, false);
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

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

				if (TalentOps.Load(out TalentDto talent, out string talentErr) == false)
				{
					return FuncResult.Error(talentErr);
				}

				FieldRoomRules.EnsureDefaults(field);
				FieldSettlement.CreditGaugeAhead(field, talent, req.sessionSeed, req.kills);

				List<FieldRoomDto> changed = new List<FieldRoomDto>();
				if (FieldRoomRules.TryClear(field, room, changed) == false)
				{
					return FuncResult.Error("room not clearable " + req.roomId + " points " + FieldRoomRules.GetGauge(field, req.roomId));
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

		public Stream FieldRoomFail()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				FieldRoomFailRequest req = parse<FieldRoomFailRequest>();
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
				FieldRoomDto state = FieldRoomRules.ApplyFail(field, room, req.encounter);
				if (state == null)
				{
					return FuncResult.Error("room not open " + req.roomId);
				}

				string saveErr = saveField(field);
				if (saveErr != null)
				{
					return FuncResult.Error(saveErr);
				}

				FieldRoomFailResponse response = new FieldRoomFailResponse();
				response.success = true;
				response.room = state;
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

	public sealed class FieldRewardResult
	{
		public GrantedRewardDto[] rewards;
		public EquipmentInstanceDto[] equipments;
	}

	// 필드 보상 그룹 지급 — 굴려서 지급하고 USER_FIELD 와 함께 원자 저장한다.
	public static class FieldRewardGrant
	{
		// 실패하면 null. 상자에는 장비·수집품(펫·코스튬)·공용 스킬이 섞일 수 있다 — 필드보스 정산과 같은 묶음을 싣는다.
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
			return GrantRolled(rolled, field, extraTx, out error);
		}

		// 이미 굴린 보상을 지급한다 — 여러 그룹을 배수만큼 굴리는 월드보스 정산이 쓴다.
		public static FieldRewardResult GrantRolled(List<RolledReward> rolled, FieldSessionDto field, TransactionValue extraTx, out string error)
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

			if (MyData.Load("USER_SKILL", out SkillDto skill, out string skillErr) == false)
			{
				error = skillErr;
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

			RewardApplier applier = new RewardApplier(inventory, currency, pet, costume);
			applier.AutoDecompose = true;
			applier.Skill = skill;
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

			if (applier.SkillChanged == true)
			{
				tx.Add(TransactionValue.SetUpdate("USER_SKILL", new Where(), MyData.ToParam(skill)));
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
				RankOps.Refresh(loadout, inventory, character, skill, pet, costume);
			}

			FieldRewardResult result = new FieldRewardResult();
			result.rewards = applier.Granted;
			result.equipments = applier.Equipments;
			return result;
		}
	}
}
