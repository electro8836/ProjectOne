using System;
using System.Collections.Generic;
using System.IO;
using BackEnd;
using EDT;
using Newtonsoft.Json;
using ProjectOne.Shared;

namespace BackendFunction
{
	// 공용 스킬 — 슬롯 저장, 레벨업(묶음), 승급 (스킬성장 설계 6·7장). 판정·비용은 클라와 같은 공유 규칙(SkillRules)으로 한다.
	//
	// 레벨업·승급은 재화 차감 + 스킬 상태 변경이라 SKILL·CURRENCY 를 트랜잭션 하나로 저장한다.
	// 장착 스킬의 등급·레벨은 전투력에 들어가므로 저장 뒤 랭킹을 갱신한다.
	public class SkillFunctions
	{
		// 레벨업 묶음 1회 요청의 최대 횟수 — 서버 처리 시간을 묶어 둔다.
		private const int MaxLevelUpCount = 100;

		// SaveSkillSlots — 슬롯 최종 상태를 서버 보유 목록으로 검증하고 슬롯만 교체한다(설계 7.3).
		// 하나라도 규칙을 어기면 아무것도 저장하지 않는다 — 클라가 dirty 를 되살려 다음에 재전송한다.
		public Stream SaveSkillSlots()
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

				SaveSkillSlotsRequest req = JsonConvert.DeserializeObject<SaveSkillSlotsRequest>(Backend.Content["req"].ToString());
				if (req == null || req.slots == null)
				{
					return FuncResult.Error("req parse failed");
				}

				if (MyData.Load("USER_SKILL", out SkillDto skill, out string skillErr) == false)
				{
					return FuncResult.Error(skillErr);
				}

				// 5·6번째 칸은 용병 계급이 연다 (스킬성장 설계 7.4)
				if (MercenaryOps.Load(out MercenaryDto mercenary, out string mercenaryErr) == false)
				{
					return FuncResult.Error(mercenaryErr);
				}

				int unlocked = SkillRules.GetUnlockedSlotCount(MercenaryRules.GetRank(mercenary));
				string invalid = SkillRules.ValidateSlots(skill, req.slots, unlocked);
				if (invalid != null)
				{
					return FuncResult.Error("invalid slots: " + invalid);
				}

				skill.slots = new List<int>(req.slots);

				var updateResult = Backend.GameData.Update("USER_SKILL", new Where(), toParam(skill));
				if (!updateResult.IsSuccess())
				{
					return FuncResult.Error("USER_SKILL Update Failed: " + updateResult.GetErrorCode());
				}

				// 장착한 스킬만 전투력에 들어간다.
				RankOps.Refresh(null, null, null, skill, null, null);

				SaveSkillSlotsResponse response = new SaveSkillSlotsResponse();
				response.success = true;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		public Stream SkillLevelUp()
		{
			try
			{
				if (begin(out SkillLevelUpRequest req, out SkillDto skill, out CurrencyDto currency, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				if (QuestOps.CheckUnlocked(UnlockContent.CommonSkill, out string lockErr) == false)
				{
					return FuncResult.Error(lockErr);
				}

				OwnedSkillDto target = SkillRules.Find(skill, req.skillId);
				if (target == null)
				{
					return FuncResult.Error("skill not owned: " + req.skillId);
				}

				// 레벨이 어긋났으면(앞 묶음 부분 적용 등) 바꾸지 않고 현재 상태로 맞추게 한다.
				List<CurrencyCost> spent = new List<CurrencyCost>(1);
				if (target.level != req.fromLevel || req.count <= 0)
				{
					return respond(spent, target);
				}

				int count = (req.count < MaxLevelUpCount) ? req.count : MaxLevelUpCount;
				List<CurrencyCost> costs = new List<CurrencyCost>(1);
				for (int i = 0; i < count; i++)
				{
					int have = getAmount(currency, SkillRules.LevelUpCurrency);
					if (SkillRules.GetLevelUpBlock(target, have) != SkillLevelUpBlock.None)
					{
						break;
					}

					costs.Clear();
					CurrencyCost cost;
					cost.currency = SkillRules.LevelUpCurrency;
					cost.amount = SkillRules.ApplyLevelUp(target);
					costs.Add(cost);

					if (CurrencyUtil.TrySpendAll(currency, costs) == false)
					{
						target.level -= 1;
						break;
					}

					CurrencyUtil.AddCosts(spent, costs);
				}

				if (spent.Count == 0)
				{
					return respond(spent, target);
				}

				return commit(skill, currency, spent, target);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		public Stream SkillPromote()
		{
			try
			{
				if (begin(out SkillPromoteRequest req, out SkillDto skill, out CurrencyDto currency, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				if (QuestOps.CheckUnlocked(UnlockContent.CommonSkill, out string lockErr) == false)
				{
					return FuncResult.Error(lockErr);
				}

				OwnedSkillDto target = SkillRules.Find(skill, req.skillId);
				if (target == null)
				{
					return FuncResult.Error("skill not owned: " + req.skillId);
				}

				SkillPromoteBlock block = SkillRules.GetPromoteBlock(target, getAmount(currency, SkillRules.PromoteCurrency));
				if (block != SkillPromoteBlock.None)
				{
					return FuncResult.Error("cannot promote: " + block);
				}

				List<CurrencyCost> costs = new List<CurrencyCost>(1);
				CurrencyCost cost;
				cost.currency = SkillRules.PromoteCurrency;
				cost.amount = SkillRules.ApplyPromote(target);
				if (cost.amount > 0)
				{
					costs.Add(cost);
				}

				if (CurrencyUtil.TrySpendAll(currency, costs) == false)
				{
					return FuncResult.Error("not enough currency");
				}

				return commit(skill, currency, costs, target);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// ── 공용 ──────────────────────────────────────────────────────

		// 테이블 로드 → 요청 파싱 → SKILL·CURRENCY 로드.
		private static bool begin<T>(out T req, out SkillDto skill, out CurrencyDto currency, out string err) where T : class
		{
			req = null;
			skill = null;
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

			if (MyData.Load("USER_SKILL", out skill, out err) == false)
			{
				return false;
			}

			return MyData.Load("USER_CURRENCY", out currency, out err);
		}

		// 원자 저장 후 응답 — 스킬 최종 상태와 차감량. 장착 중인 스킬이면 전투력이 바뀐다.
		private static Stream commit(SkillDto skill, CurrencyDto currency, List<CurrencyCost> costs, OwnedSkillDto changed)
		{
			List<TransactionValue> tx = new List<TransactionValue>();
			tx.Add(TransactionValue.SetUpdate("USER_SKILL", new Where(), toParam(skill)));
			tx.Add(TransactionValue.SetUpdate("USER_CURRENCY", new Where(), toParam(currency)));

			var txResult = Backend.GameData.TransactionWriteV2(tx);
			if (!txResult.IsSuccess())
			{
				return FuncResult.Error("Transaction failed: " + txResult.GetErrorCode());
			}

			if (skill.slots != null && skill.slots.Contains(changed.skillId) == true)
			{
				RankOps.Refresh(null, null, null, skill, null, null);
			}

			return respond(costs, changed);
		}

		private static Stream respond(List<CurrencyCost> costs, OwnedSkillDto changed)
		{
			SkillGrowthResponse response = new SkillGrowthResponse();
			response.success = true;
			response.skill = changed;
			response.spent = CurrencyUtil.ToSpentDto(costs);
			return FuncResult.Json(response);
		}

		// 보유 재화 수량. 항목이 없으면 0.
		private static int getAmount(CurrencyDto currency, EDT.Currency type)
		{
			for (int i = 0; i < currency.amounts.Count; i++)
			{
				if (currency.amounts[i] != null && currency.amounts[i].currencyId == (int)type)
				{
					return currency.amounts[i].amount;
				}
			}

			return 0;
		}

		private static Param toParam(object dto)
		{
			Param param = new Param();
			param.Add("Data", JsonConvert.SerializeObject(dto));
			return param;
		}
	}
}
