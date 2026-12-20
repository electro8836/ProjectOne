using System;
using System.Collections.Generic;
using System.IO;
using BackEnd;
using EDT;
using Newtonsoft.Json;
using ProjectOne.Shared;

namespace BackendFunction
{
	// 오프라인 보상 (오프라인보상 설계).
	//
	// 받지 않은 오프라인 시간(USER_FIELD.offlineSeconds)은 로그인(GetUserData)이 쌓는다.
	// 수령은 그 시간을 마지막 사냥터 기준으로 계산해(OfflineRules — 클라 미리보기와 같은 함수) 경험치 · 골드 · 바인딩 보상을 주고 비운다.
	public class OfflineFunctions
	{
		public Stream OfflineClaim()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				if (MyData.Load("USER_FIELD", out FieldSessionDto field, out string fieldErr) == false)
				{
					return FuncResult.Error(fieldErr);
				}

				FieldRoomRules.EnsureDefaults(field);

				OfflineClaimResponse response = new OfflineClaimResponse();
				response.success = true;

				// 받을 것이 없다(사냥터 없음 · 처치 0) — 시간만 비운다.
				if (OfflineRules.TryCalc(field, out OfflineReward reward) == false)
				{
					if (field.offlineSeconds > 0)
					{
						field.offlineSeconds = 0;
						string saveErr = saveField(field);
						if (saveErr != null)
						{
							return FuncResult.Error(saveErr);
						}
					}

					return FuncResult.Json(response);
				}

				if (MyData.Load("USER_CHARACTER", out CharacterDto character, out string characterErr) == false)
				{
					return FuncResult.Error(characterErr);
				}

				int levelBefore = character.level;
				CharacterRules.AddExp(character, reward.exp);

				List<RolledReward> rolled = new List<RolledReward>();
				if (reward.gold > 0)
				{
					RolledReward gold = new RolledReward();
					gold.type = RewardType.Currency;
					gold.currency = EDT.Currency.Gold;
					gold.count = reward.gold;
					rolled.Add(gold);
				}

				Table_FieldRoom.Row room = Table_FieldRoom.Get(reward.roomId);
				ServerRandomSource rng = new ServerRandomSource();
				for (int i = 0; i < reward.boundCount; i++)
				{
					RewardRoller.Roll(room.BoundRewardGroupID, 0, rng, rolled, null);
					RewardRoller.Roll(FieldRoomRules.GetFloorBoundGroupId(room), 0, rng, rolled, null);
				}

				FieldRoomDto roomDto = FieldRoomRules.GetRoom(field, room.ID, true);
				roomDto.gauge = reward.gaugeAfter;
				field.offlineSeconds = 0;

				TransactionValue characterTx = TransactionValue.SetUpdate("USER_CHARACTER", new Where(), MyData.ToParam(character));
				FieldRewardResult granted = FieldRewardGrant.GrantRolled(rolled, null, field, characterTx, out string grantErr);
				if (granted == null)
				{
					return FuncResult.Error(grantErr);
				}

				// 레벨이 오르면 전투력이 바뀐다.
				if (character.level != levelBefore)
				{
					RankOps.Refresh(null, null, character, null, null, null);
				}

				response.seconds = reward.seconds;
				response.exp = reward.exp;
				response.rewards = granted.rewards;
				response.equipments = granted.equipments;
				response.roomId = reward.roomId;
				response.kills = reward.kills;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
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
