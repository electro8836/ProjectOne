using System;
using System.Collections.Generic;
using System.IO;
using BackEnd;
using EDT;
using Newtonsoft.Json;
using ProjectOne.Shared;

namespace BackendFunction
{
	// 출석 — 쌓인 몫 수령. 하루 경계는 서버 시간(ResetDay, KST 0시) 기준이다.
	//
	// 하루치는 로그인(GetUserData)과 수령 때 공유 DailyBonusRules.OpenToday 로 열린다.
	// 수령하면 쌓인 몫을 일차 순서대로 전부 준다. 보상은 서버가 공유 코어(RewardRoller)로 굴린다.
	public class DailyBonusFunctions
	{
		public Stream DailyBonusClaim()
		{
			try
			{
				if (GameData.EnsureLoaded(out string loadErr) == false)
				{
					return FuncResult.Error(loadErr);
				}

				if (Backend.HasKey("req") == false)
				{
					return FuncResult.Error("req key is not exist");
				}

				DailyBonusClaimRequest req = JsonConvert.DeserializeObject<DailyBonusClaimRequest>(Backend.Content["req"].ToString());
				if (req == null)
				{
					return FuncResult.Error("req parse failed");
				}

				if (MyData.Load("USER_DAILYBONUS", out DailyBonusDto daily, out string dailyErr) == false)
				{
					return FuncResult.Error(dailyErr);
				}

				DailyBonusType type = (DailyBonusType)req.typeId;
				if (DailyBonusRules.GetCycleLength(type) <= 0)
				{
					return FuncResult.Error("no daily bonus row: " + type);
				}

				// 접속한 채 자정을 넘겼으면 오늘 몫이 아직 안 열려 있다.
				DailyBonusRules.OpenToday(daily, ResetDay.FromUtc(DateTime.UtcNow));

				DailyBonusProgressDto entry = DailyBonusRules.GetOrCreate(daily, type);
				if (entry.pendingCount <= 0 || DailyBonusRules.IsFinished(type, entry) == true)
				{
					return FuncResult.Error("nothing to claim: " + type);
				}

				if (entry.dayCount != req.dayCount)
				{
					return FuncResult.Error("day mismatch: " + req.dayCount + " (server " + entry.dayCount + ")");
				}

				if (MyData.Load("USER_INVENTORY", out InventoryDto inventory, out string invErr) == false)
				{
					return FuncResult.Error(invErr);
				}

				if (MyData.Load("USER_CURRENCY", out CurrencyDto currency, out string curErr) == false)
				{
					return FuncResult.Error(curErr);
				}

				// 신규 출석 보상에 펫·코스튬·공용 스킬이 있을 수 있다.
				if (MyData.Load("USER_PET", out PetDto pet, out string petErr) == false)
				{
					return FuncResult.Error(petErr);
				}

				if (MyData.Load("USER_COSTUME", out CostumeDto costume, out string costumeErr) == false)
				{
					return FuncResult.Error(costumeErr);
				}

				if (MyData.Load("USER_SKILL", out SkillDto skill, out string skillErr) == false)
				{
					return FuncResult.Error(skillErr);
				}

				// 출석 보상은 고정값이다 — 보너스를 곱하지 않는다(0‰).
				RewardApplier applier = new RewardApplier(inventory, currency, pet, costume);
				applier.Skill = skill;

				ServerRandomSource rng = new ServerRandomSource();
				List<RolledReward> rolled = new List<RolledReward>();
				while (entry.pendingCount > 0)
				{
					Table_DailyBonus.Row row = DailyBonusRules.GetDay(type, entry.dayCount);
					if (row == null)
					{
						return FuncResult.Error("no daily bonus row: " + type + " day " + entry.dayCount);
					}

					if (row.RewardGroupID > 0)
					{
						RewardRoller.Roll(row.RewardGroupID, 0, rng, rolled, null);
					}

					DailyBonusRules.Advance(type, entry);
				}

				applier.ApplyAll(rolled);

				List<TransactionValue> tx = new List<TransactionValue>();
				tx.Add(TransactionValue.SetUpdate("USER_DAILYBONUS", new Where(), toParam(daily)));
				tx.Add(TransactionValue.SetUpdate("USER_INVENTORY", new Where(), toParam(inventory)));
				tx.Add(TransactionValue.SetUpdate("USER_CURRENCY", new Where(), toParam(currency)));

				if (applier.PetChanged == true)
				{
					tx.Add(TransactionValue.SetUpdate("USER_PET", new Where(), toParam(pet)));
				}

				if (applier.CostumeChanged == true)
				{
					tx.Add(TransactionValue.SetUpdate("USER_COSTUME", new Where(), toParam(costume)));
				}

				if (applier.SkillChanged == true)
				{
					tx.Add(TransactionValue.SetUpdate("USER_SKILL", new Where(), toParam(skill)));
				}

				var txResult = Backend.GameData.TransactionWriteV2(tx);
				if (!txResult.IsSuccess())
				{
					return FuncResult.Error("Transaction failed: " + txResult.GetErrorCode());
				}

				// 펫은 보유만으로 스탯이 붙는다.
				if (applier.PetChanged == true)
				{
					RankOps.Refresh(null, inventory, null, skill, pet, costume);
				}

				DailyBonusClaimResponse response = new DailyBonusClaimResponse();
				response.success = true;
				response.rewards = applier.Granted;
				response.equipments = applier.Equipments;
				response.progress = entry;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		private static Param toParam(object dto)
		{
			Param param = new Param();
			param.Add("Data", JsonConvert.SerializeObject(dto));
			return param;
		}
	}
}
