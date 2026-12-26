using System;
using System.Collections.Generic;
using System.IO;
using BackEnd;
using EDT;
using Newtonsoft.Json;
using ProjectOne.Shared;

namespace BackendFunction
{
	// 펫 강화·승급 + 외형(펫 장착·코스튬 착용) 저장. 판정·비용은 클라와 같은 공유 규칙(PetRules)으로 한다.
	//
	// 강화·승급은 재화 차감 + 펫 상태 변경이라 PET·CURRENCY 를 트랜잭션 하나로 저장한다.
	// 외형 저장은 재화가 없고 PET·COSTUME 를 함께 저장한다.
	public class PetFunctions
	{
		// 여러 펫의 강화 묶음을 요청 하나로 처리한다 — 한 번 읽고 한 번 저장한다.
		public Stream PetEnhance()
		{
			try
			{
				if (begin(out GrowthStepsRequest req, out PetDto pet, out CurrencyDto currency, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				// 정상 클라는 합계 MaxCount 번까지만 모으므로 대상도 그보다 많을 수 없다.
				if (req.steps == null || req.steps.Length > GrowthStepsRequest.MaxCount)
				{
					return FuncResult.Error("invalid steps");
				}

				int[] levels = new int[req.steps.Length];
				int remaining = GrowthStepsRequest.MaxCount;
				List<CurrencyCost> spent = new List<CurrencyCost>(2);
				List<CurrencyCost> costs = new List<CurrencyCost>(2);
				for (int i = 0; i < req.steps.Length; i++)
				{
					GrowthStepDto step = req.steps[i];
					PetEntryDto target = (step != null) ? findPet(pet, (int)step.key) : null;
					if (target == null)
					{
						levels[i] = -1;
						continue;
					}

					// 레벨이 어긋났으면(앞 묶음 부분 적용 등) 바꾸지 않고 현재 상태로 맞추게 한다.
					int count = (target.level == step.fromLevel) ? Math.Min(step.count, remaining) : 0;
					for (int j = 0; j < count; j++)
					{
						if (PetRules.GetEnhanceBlock(target.level, (ItemGradeType)target.grade) != PetEnhanceBlock.None)
						{
							break;
						}

						if (fillEnhanceCost(target.level, costs) == false || CurrencyUtil.TrySpendAll(currency, costs) == false)
						{
							break;
						}

						target.level++;
						remaining--;
						CurrencyUtil.AddCosts(spent, costs);
					}

					levels[i] = target.level;
				}

				if (spent.Count > 0)
				{
					string saveErr = saveGrowth(pet, currency);
					if (saveErr != null)
					{
						return FuncResult.Error(saveErr);
					}
				}

				GrowthStepsResponse response = new GrowthStepsResponse();
				response.success = true;
				response.levels = levels;
				response.spent = CurrencyUtil.ToSpentDto(spent);
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		public Stream PetPromote()
		{
			try
			{
				if (begin(out PetPromoteRequest req, out PetDto pet, out CurrencyDto currency, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				PetEntryDto target = findPet(pet, req.petId);
				if (target == null)
				{
					return FuncResult.Error("pet not owned: " + req.petId);
				}

				ItemGradeType grade = (ItemGradeType)target.grade;
				PetPromoteBlock block = PetRules.GetPromoteBlock(grade);
				if (block != PetPromoteBlock.None)
				{
					return FuncResult.Error("cannot promote: " + block);
				}

				Table_PetPromotion.Row row = PetRules.GetPromotion(grade);
				List<CurrencyCost> costs = new List<CurrencyCost>(1);
				CurrencyCost cost;
				cost.currency = row.CostCurrencyID;
				cost.amount = row.CostCurrencyValue;
				costs.Add(cost);

				if (CurrencyUtil.TrySpendAll(currency, costs) == false)
				{
					return FuncResult.Error("not enough currency");
				}

				target.grade = (int)row.ToGrade;

				return commit(pet, currency, costs, target);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// 펫 장착 + 코스튬 착용 저장. 보유하지 않은 것·타입이 맞지 않는 코스튬은 거절한다(0 = 해제).
		public Stream SaveAppearance()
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

				SaveAppearanceRequest req = JsonConvert.DeserializeObject<SaveAppearanceRequest>(Backend.Content["req"].ToString());
				if (req == null)
				{
					return FuncResult.Error("req parse failed");
				}

				if (MyData.Load("USER_PET", out PetDto pet, out string petErr) == false)
				{
					return FuncResult.Error(petErr);
				}

				if (MyData.Load("USER_COSTUME", out CostumeDto costume, out string costumeErr) == false)
				{
					return FuncResult.Error(costumeErr);
				}

				if (req.equippedPetId != 0 && findPet(pet, req.equippedPetId) == null)
				{
					return FuncResult.Error("pet not owned: " + req.equippedPetId);
				}

				if (isValidCostume(costume, req.costumeWeaponId, CostumeType.Weapon) == false)
				{
					return FuncResult.Error("invalid weapon costume: " + req.costumeWeaponId);
				}

				if (isValidCostume(costume, req.costumeBodyId, CostumeType.Body) == false)
				{
					return FuncResult.Error("invalid body costume: " + req.costumeBodyId);
				}

				pet.equippedPetId = req.equippedPetId;
				costume.equippedWeaponId = req.costumeWeaponId;
				costume.equippedBodyId = req.costumeBodyId;

				List<TransactionValue> tx = new List<TransactionValue>();
				tx.Add(TransactionValue.SetUpdate("USER_PET", new Where(), toParam(pet)));
				tx.Add(TransactionValue.SetUpdate("USER_COSTUME", new Where(), toParam(costume)));

				var txResult = Backend.GameData.TransactionWriteV2(tx);
				if (!txResult.IsSuccess())
				{
					return FuncResult.Error("Transaction failed: " + txResult.GetErrorCode());
				}

				RankOps.Refresh(null, null, null, null, pet, costume);

				SaveAppearanceResponse response = new SaveAppearanceResponse();
				response.success = true;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// ── 공용 ──────────────────────────────────────────────────────

		// 테이블 로드 → 요청 파싱 → PET·CURRENCY 로드.
		private static bool begin<T>(out T req, out PetDto pet, out CurrencyDto currency, out string err) where T : class
		{
			req = null;
			pet = null;
			currency = null;

			if (GameData.EnsureLoaded(out err) == false)
			{
				return false;
			}

			if (Backend.HasKey("req") == false)
			{
				err = "req key is not exist";
				return false;
			}

			req = JsonConvert.DeserializeObject<T>(Backend.Content["req"].ToString());
			if (req == null)
			{
				err = "req parse failed";
				return false;
			}

			if (MyData.Load("USER_PET", out pet, out err) == false)
			{
				return false;
			}

			return MyData.Load("USER_CURRENCY", out currency, out err);
		}

		// 펫·재화 원자 저장 + 랭킹 갱신. 실패하면 원인을, 성공하면 null 을 돌려준다.
		private static string saveGrowth(PetDto pet, CurrencyDto currency)
		{
			List<TransactionValue> tx = new List<TransactionValue>();
			tx.Add(TransactionValue.SetUpdate("USER_PET", new Where(), toParam(pet)));
			tx.Add(TransactionValue.SetUpdate("USER_CURRENCY", new Where(), toParam(currency)));

			var txResult = Backend.GameData.TransactionWriteV2(tx);
			if (!txResult.IsSuccess())
			{
				return "Transaction failed: " + txResult.GetErrorCode();
			}

			RankOps.Refresh(null, null, null, null, pet, null);
			return null;
		}

		// 원자 저장 후 응답 — 펫 최종 상태와 차감량.
		private static Stream commit(PetDto pet, CurrencyDto currency, List<CurrencyCost> costs, PetEntryDto changed)
		{
			string err = saveGrowth(pet, currency);
			if (err != null)
			{
				return FuncResult.Error(err);
			}

			return respond(costs, changed);
		}

		private static Stream respond(List<CurrencyCost> costs, PetEntryDto changed)
		{
			PetGrowthResponse response = new PetGrowthResponse();
			response.success = true;
			response.pet = changed;
			response.spent = CurrencyUtil.ToSpentDto(costs);
			return FuncResult.Json(response);
		}

		private static bool fillEnhanceCost(int level, List<CurrencyCost> costs)
		{
			costs.Clear();

			EDT.Currency currency;
			int amount;
			if (PetRules.TryGetEnhanceCost(level, out currency, out amount) == false)
			{
				return false;
			}

			CurrencyCost cost;
			cost.currency = currency;
			cost.amount = amount;
			costs.Add(cost);
			return true;
		}

		private static PetEntryDto findPet(PetDto pet, int petId)
		{
			for (int i = 0; i < pet.pets.Count; i++)
			{
				PetEntryDto entry = pet.pets[i];
				if (entry != null && entry.petId == petId)
				{
					return entry;
				}
			}

			return null;
		}

		// 0 은 해제라 항상 통과. 아니면 보유 + 타입 일치.
		private static bool isValidCostume(CostumeDto costume, int costumeId, CostumeType type)
		{
			if (costumeId == 0)
			{
				return true;
			}

			if (costume.owned.Contains(costumeId) == false)
			{
				return false;
			}

			Table_Costume.Row row = Table_Costume.Get(costumeId);
			return row != null && row.CostumeType == type;
		}

		private static Param toParam(object dto)
		{
			Param param = new Param();
			param.Add("Data", JsonConvert.SerializeObject(dto));
			return param;
		}
	}
}
