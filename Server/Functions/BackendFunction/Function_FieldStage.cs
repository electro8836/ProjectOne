using System;
using System.Collections.Generic;
using System.IO;
using BackEnd;
using EDT;
using Newtonsoft.Json;
using ProjectOne.Shared;

namespace BackendFunction
{
	// 필드 단계 진행 (월드진행 설계 4·5장) — 단계 보상 상자, 보물상자, 관문 보스 첫 처치.
	//
	// 단계 게이지는 배치 정산(FieldSettle)이 검증된 처치로만 쌓는다. 여기서는 쌓인 게이지를 상자로 바꾸고
	// 진행(최고 단계·관문)을 연다. 보물상자는 처치가 아니라 개봉 간격으로만 막는다.
	public class FieldStageFunctions
	{
		public Stream FieldStageBox()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				FieldStageBoxRequest req = parse<FieldStageBoxRequest>();
				if (req == null)
				{
					return FuncResult.Error("req parse failed");
				}

				Table_FieldStage.Row stage = Table_FieldStage.Get(req.stageId);
				if (stage == null)
				{
					return FuncResult.Error("invalid stage " + req.stageId);
				}

				if (MyData.Load("USER_FIELD", out FieldSessionDto field, out string fieldErr) == false)
				{
					return FuncResult.Error(fieldErr);
				}

				FieldStageRules.EnsureDefaults(field);
				bool credited = FieldSettlement.CreditGaugeAhead(field, req.sessionSeed, req.kills);
				if (FieldStageRules.TryClaimBox(field, stage) == false)
				{
					// 선반영한 게이지는 상자를 못 받아도 남겨 둔다 — 다음 배치 정산이 같은 처치를 다시 쌓지 않는다.
					if (credited == true)
					{
						var updateResult = Backend.GameData.Update("USER_FIELD", new Where(), DungeonProgressOps.ToParam(field));
						if (!updateResult.IsSuccess())
						{
							return FuncResult.Error("USER_FIELD update failed: " + updateResult.GetErrorCode());
						}
					}

					return FuncResult.Error("gauge not full: stage " + req.stageId + " points " + FieldStageRules.GetGauge(field, req.stageId));
				}

				RewardResult granted = grant(stage.RewardGroupID, field, out string grantErr);
				if (granted == null)
				{
					return FuncResult.Error(grantErr);
				}

				FieldStageBoxResponse response = new FieldStageBoxResponse();
				response.success = true;
				response.rewards = granted.rewards;
				response.equipments = granted.equipments;
				response.region = FieldStageRules.GetRegion(field, stage.FieldID, true);
				response.gauge = FieldStageRules.AddGauge(field, stage.ID, 0);
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		public Stream FieldChestOpen()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				FieldChestRequest req = parse<FieldChestRequest>();
				if (req == null)
				{
					return FuncResult.Error("req parse failed");
				}

				Table_FieldStage.Row stage = Table_FieldStage.Get(req.stageId);
				Table_Field.Row region = (stage != null) ? Table_Field.Get(stage.FieldID) : null;
				if (stage == null || region == null)
				{
					return FuncResult.Error("invalid stage " + req.stageId);
				}

				if (MyData.Load("USER_FIELD", out FieldSessionDto field, out string fieldErr) == false)
				{
					return FuncResult.Error(fieldErr);
				}

				FieldStageRules.EnsureDefaults(field);
				if (FieldStageRules.IsStageOpen(field, stage) == false)
				{
					return FuncResult.Error("stage not open " + req.stageId);
				}

				long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
				if (nowMs - field.lastChestUnixMs < FieldStageRules.ChestIntervalMs)
				{
					return FuncResult.Error("chest too soon");
				}

				field.lastChestUnixMs = nowMs;
				FieldGaugeDto gauge = FieldStageRules.AddGauge(field, stage.ID, region.ChestGauge);

				RewardResult granted = grant(region.ChestRewardGroupID, field, out string grantErr);
				if (granted == null)
				{
					return FuncResult.Error(grantErr);
				}

				FieldChestResponse response = new FieldChestResponse();
				response.success = true;
				response.rewards = granted.rewards;
				response.equipments = granted.equipments;
				response.gauge = gauge;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		public Stream FieldGateClear()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				FieldGateClearRequest req = parse<FieldGateClearRequest>();
				if (req == null)
				{
					return FuncResult.Error("req parse failed");
				}

				Table_Field.Row region = Table_Field.Get(req.fieldId);
				if (region == null)
				{
					return FuncResult.Error("invalid field " + req.fieldId);
				}

				if (MyData.Load("USER_FIELD", out FieldSessionDto field, out string fieldErr) == false)
				{
					return FuncResult.Error(fieldErr);
				}

				FieldStageRules.EnsureDefaults(field);
				if (FieldStageRules.TryClearGate(field, region) == false)
				{
					return FuncResult.Error("gate not clearable: field " + req.fieldId);
				}

				RewardResult granted = grant(region.GateRewardGroupID, field, out string grantErr);
				if (granted == null)
				{
					return FuncResult.Error(grantErr);
				}

				List<FieldRegionDto> regions = new List<FieldRegionDto>();
				regions.Add(FieldStageRules.GetRegion(field, region.ID, true));
				Table_Field.Row next = FieldStageRules.FindNextField(region);
				if (next != null)
				{
					regions.Add(FieldStageRules.GetRegion(field, next.ID, true));
				}

				FieldGateClearResponse response = new FieldGateClearResponse();
				response.success = true;
				response.rewards = granted.rewards;
				response.equipments = granted.equipments;
				response.regions = regions.ToArray();
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// ── 공통 ──────────────────────────────────────────────────────

		private sealed class RewardResult
		{
			public GrantedRewardDto[] rewards;
			public EquipmentInstanceDto[] equipments;
		}

		private static T parse<T>() where T : class
		{
			if (Backend.HasKey("req") == false)
			{
				return null;
			}

			return JsonConvert.DeserializeObject<T>(Backend.Content["req"].ToString());
		}

		// 보상 그룹을 굴려 지급하고 USER_FIELD 와 함께 원자 저장한다. 실패하면 null.
		// 상자에는 장비·수집품(펫·코스튬)·공용 스킬이 섞일 수 있다 — 필드보스 정산과 같은 묶음을 싣는다.
		private static RewardResult grant(int rewardGroupId, FieldSessionDto field, out string error)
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

			List<RolledReward> rolled = new List<RolledReward>();
			RewardRoller.Roll(rewardGroupId, 0, new ServerRandomSource(), rolled, null);

			RewardApplier applier = new RewardApplier(inventory, currency, pet, costume);
			applier.AutoDecompose = true;
			applier.Skill = skill;
			applier.ApplyAll(rolled);

			List<TransactionValue> tx = new List<TransactionValue>();
			tx.Add(TransactionValue.SetUpdate("USER_FIELD", new Where(), DungeonProgressOps.ToParam(field)));
			tx.Add(TransactionValue.SetUpdate("USER_INVENTORY", new Where(), DungeonProgressOps.ToParam(inventory)));
			tx.Add(TransactionValue.SetUpdate("USER_CURRENCY", new Where(), DungeonProgressOps.ToParam(currency)));

			if (applier.PetChanged == true)
			{
				tx.Add(TransactionValue.SetUpdate("USER_PET", new Where(), DungeonProgressOps.ToParam(pet)));
			}

			if (applier.CostumeChanged == true)
			{
				tx.Add(TransactionValue.SetUpdate("USER_COSTUME", new Where(), DungeonProgressOps.ToParam(costume)));
			}

			if (applier.SkillChanged == true)
			{
				tx.Add(TransactionValue.SetUpdate("USER_SKILL", new Where(), DungeonProgressOps.ToParam(skill)));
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

			RewardResult result = new RewardResult();
			result.rewards = applier.Granted;
			result.equipments = applier.Equipments;
			return result;
		}
	}
}
