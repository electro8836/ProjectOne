using System;
using System.Collections.Generic;
using System.IO;
using BackEnd;
using EDT;
using Newtonsoft.Json;
using ProjectOne.Shared;

namespace BackendFunction
{
	// 재능 공용 조작 — 저장과 필드 정산(수확 노드) · 랭킹이 같이 쓴다. 규칙은 클라와 같은 TalentRules 다.
	public static class TalentOps
	{
		public const string Table = "USER_TALENT";

		public static bool Load(out TalentDto dto, out string err)
		{
			if (MyData.Load(Table, out dto, out err) == false)
			{
				return false;
			}

			EnsureLists(dto);
			return true;
		}

		public static void EnsureLists(TalentDto dto)
		{
			if (dto.nodes == null)
			{
				dto.nodes = new List<int>();
			}

			if (dto.engraveNodes == null)
			{
				dto.engraveNodes = new List<int>();
			}
		}
	}

	public class TalentFunctions
	{
		// SaveTalent — 두 보드의 최종 상태를 서버 레벨 · 퀘스트로 검증하고 교체한다(재능 설계 10장).
		// 하나라도 규칙을 어기면 아무것도 저장하지 않는다 — 클라가 dirty 를 되살려 다음에 재전송한다.
		public Stream SaveTalent()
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

				SaveTalentRequest req = JsonConvert.DeserializeObject<SaveTalentRequest>(Backend.Content["req"].ToString());
				if (req == null || req.talent == null)
				{
					return FuncResult.Error("req parse failed");
				}

				TalentOps.EnsureLists(req.talent);

				if (MyData.Load("USER_CHARACTER", out CharacterDto character, out string characterErr) == false)
				{
					return FuncResult.Error(characterErr);
				}

				if (MyData.Load("USER_QUEST", out QuestDto quest, out string questErr) == false)
				{
					return FuncResult.Error(questErr);
				}

				if (req.talent.line != (int)EngraveLine.None && QuestRules.IsUnlocked(UnlockContent.Engrave, quest.clearedQuestId) == false)
				{
					return FuncResult.Error("content locked: " + UnlockContent.Engrave);
				}

				int level = CharacterRules.LevelFromExp(character.totalExp);
				if (TalentRules.Validate(req.talent, level, quest.clearedQuestId, out string invalid) == false)
				{
					return FuncResult.Error("invalid talent: " + invalid);
				}

				List<TransactionValue> tx = new List<TransactionValue>();
				tx.Add(TransactionValue.SetUpdate(TalentOps.Table, new Where(), MyData.ToParam(req.talent)));

				// 미정산 처치의 방 게이지는 바꾸기 전 재능으로 쌓는다(그 사이 사냥 중 사망도 제자리에서 깎는다).
				bool hasKills = req.kills != null && req.kills.groupIndexes != null && req.kills.groupIndexes.Length > 0;
				if (hasKills == true || (req.deaths != null && req.deaths.Length > 0))
				{
					if (MyData.Load("USER_FIELD", out FieldSessionDto field, out string fieldErr) == false)
					{
						return FuncResult.Error(fieldErr);
					}

					if (TalentOps.Load(out TalentDto before, out string talentErr) == false)
					{
						return FuncResult.Error(talentErr);
					}

					FieldRoomRules.EnsureDefaults(field);
					if (FieldSettlement.CreditGaugeAhead(field, before, req.sessionSeed, req.kills, req.deaths) == true)
					{
						tx.Add(TransactionValue.SetUpdate("USER_FIELD", new Where(), MyData.ToParam(field)));
					}
				}

				var txResult = Backend.GameData.TransactionWriteV2(tx);
				if (!txResult.IsSuccess())
				{
					return FuncResult.Error("Transaction failed: " + txResult.GetErrorCode());
				}

				RankOps.Refresh(null, null, character, null, null, null, null, null, req.talent);

				SaveTalentResponse response = new SaveTalentResponse();
				response.success = true;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}
	}
}
