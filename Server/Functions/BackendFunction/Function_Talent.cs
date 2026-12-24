using System;
using System.Collections.Generic;
using System.IO;
using BackEnd;
using EDT;
using Newtonsoft.Json;
using ProjectOne.Shared;

namespace BackendFunction
{
	// 특성 공용 조작 — 저장과 필드 정산 · 랭킹이 같이 쓴다. 규칙은 클라와 같은 TalentRules 다.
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
			if (dto.traits == null)
			{
				dto.traits = new List<TraitPointDto>();
			}

			if (dto.engraveNodes == null)
			{
				dto.engraveNodes = new List<int>();
			}
		}
	}

	public class TalentFunctions
	{
		// SaveTalent — 특성 · 각인의 최종 상태를 서버 레벨 · 퀘스트로 검증하고 교체한다(특성 설계 8장).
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
