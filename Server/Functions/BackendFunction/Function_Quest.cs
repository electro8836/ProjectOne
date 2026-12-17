using System;
using System.Collections.Generic;
using System.IO;
using BackEnd;
using EDT;
using Newtonsoft.Json;
using ProjectOne.Shared;

namespace BackendFunction
{
	// 퀘스트 — 완료(보상 지급 + 체인 전진), 처치 카운터 저장. 목표 해석은 클라와 같은 QuestRules 로 한다.
	//
	// 카운터형 목표(제작·월드보스)는 클라 값을 신뢰한다(보상이 고정·소량이라 조작 이득이 작다 — 알려진 한계).
	// 나머지 목표는 방·레벨·장비·계급·제단 저장값으로 직접 판정한다.
	public class QuestFunctions
	{
		public Stream QuestComplete()
		{
			try
			{
				if (begin(out QuestCompleteRequest req, out QuestDto quest, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				// 체인 순서 — 클리어한 마지막 퀘스트의 바로 다음만 완료할 수 있다.
				if (req.questId <= 0 || req.questId != QuestRules.GetNextQuestId(quest.clearedQuestId))
				{
					return FuncResult.Error("quest out of order: " + req.questId + " (cleared " + quest.clearedQuestId + ")");
				}

				Table_Quest.Row row = Table_Quest.Get(req.questId);
				if (row == null || QuestRules.TryParseTarget(row, out QuestTarget target) == false)
				{
					return FuncResult.Error("invalid quest: " + req.questId);
				}

				if (isObjectiveMet(target, req.counter, out string objErr) == false)
				{
					return FuncResult.Error(objErr);
				}

				if (MyData.Load("USER_INVENTORY", out InventoryDto inventory, out string invErr) == false)
				{
					return FuncResult.Error(invErr);
				}

				if (MyData.Load("USER_CURRENCY", out CurrencyDto currency, out string curErr) == false)
				{
					return FuncResult.Error(curErr);
				}

				if (MyData.Load("USER_SKILL", out SkillDto skill, out string skillErr) == false)
				{
					return FuncResult.Error(skillErr);
				}

				// 퀘스트 보상은 고정값이다 — 보너스를 곱하지 않는다(0‰).
				RewardApplier applier = new RewardApplier(inventory, currency);
				applier.Skill = skill;
				if (row.RewardGroupID > 0)
				{
					List<RolledReward> rolled = new List<RolledReward>();
					RewardRoller.Roll(row.RewardGroupID, 0, new ServerRandomSource(), rolled, null);
					applier.ApplyAll(rolled);
				}

				// 체인 전진 — 다음 퀘스트를 바로 연다(클라 QuestBook.RefreshCurrent 와 같은 규칙).
				int nextQuestId = QuestRules.GetNextQuestId(req.questId);
				quest.clearedQuestId = req.questId;
				quest.current = new QuestProgressDto();
				quest.current.questId = nextQuestId;

				List<TransactionValue> tx = new List<TransactionValue>();
				tx.Add(TransactionValue.SetUpdate("USER_QUEST", new Where(), toParam(quest)));
				tx.Add(TransactionValue.SetUpdate("USER_INVENTORY", new Where(), toParam(inventory)));
				tx.Add(TransactionValue.SetUpdate("USER_CURRENCY", new Where(), toParam(currency)));

				if (applier.SkillChanged == true)
				{
					tx.Add(TransactionValue.SetUpdate("USER_SKILL", new Where(), toParam(skill)));
				}

				// 용병단 해금 — 로그인 때 비워 둔 의뢰 게시판을 지금 채운다.
				MercenaryDto mercenary = null;
				if (row.UnlockContent == UnlockContent.Mercenary)
				{
					if (MyData.Load("USER_MERCENARY", out mercenary, out string mercErr) == false)
					{
						return FuncResult.Error(mercErr);
					}

					if (MyData.Load("USER_FIELD", out FieldSessionDto field, out string fieldErr) == false)
					{
						return FuncResult.Error(fieldErr);
					}

					if (ContractRules.FillSlots(mercenary, field, new ServerRandomSource()) == true)
					{
						tx.Add(MercenaryOps.ToUpdate(mercenary));
					}
				}

				var txResult = Backend.GameData.TransactionWriteV2(tx);
				if (!txResult.IsSuccess())
				{
					return FuncResult.Error("Transaction failed: " + txResult.GetErrorCode());
				}

				QuestCompleteResponse response = new QuestCompleteResponse();
				response.success = true;
				response.rewards = applier.Granted;
				response.equipments = applier.Equipments;
				response.nextQuestId = nextQuestId;
				response.mercenary = mercenary;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// 진행 중 퀘스트의 카운터 저장(제작·월드보스) — 진행 중(없으면 다음) 퀘스트와 같을 때만, 목표치를 상한으로 저장한다.
		public Stream SaveQuestProgress()
		{
			try
			{
				if (begin(out SaveQuestProgressRequest req, out QuestDto quest, out string err) == false)
				{
					return FuncResult.Error(err);
				}

				int expected = QuestRules.GetNextQuestId(quest.clearedQuestId);
				if (req.questId <= 0 || req.questId != expected)
				{
					return FuncResult.Error("quest mismatch: " + req.questId + " (expected " + expected + ")");
				}

				Table_Quest.Row row = Table_Quest.Get(req.questId);
				if (row == null || QuestRules.TryParseTarget(row, out QuestTarget target) == false || QuestRules.IsCounterTarget(target.type) == false)
				{
					return FuncResult.Error("not a counter quest: " + req.questId);
				}

				int required = QuestRules.GetRequiredCount(target);
				int counter = req.counter;
				if (counter < 0)
				{
					counter = 0;
				}

				if (counter > required)
				{
					counter = required;
				}

				quest.current = new QuestProgressDto();
				quest.current.questId = req.questId;
				quest.current.counter = counter;

				List<TransactionValue> tx = new List<TransactionValue>();
				tx.Add(TransactionValue.SetUpdate("USER_QUEST", new Where(), toParam(quest)));

				var txResult = Backend.GameData.TransactionWriteV2(tx);
				if (!txResult.IsSuccess())
				{
					return FuncResult.Error("Transaction failed: " + txResult.GetErrorCode());
				}

				SaveQuestProgressResponse response = new SaveQuestProgressResponse();
				response.success = true;
				return FuncResult.Json(response);
			}
			catch (Exception ex)
			{
				return FuncResult.Error("Server Error: " + ex.ToString());
			}
		}

		// ── 공용 ──────────────────────────────────────────────────────

		private static bool begin<T>(out T req, out QuestDto quest, out string err) where T : class
		{
			req = null;
			quest = null;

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

			if (MyData.Load("USER_QUEST", out quest, out err) == false)
			{
				return false;
			}

			if (quest.current == null)
			{
				quest.current = new QuestProgressDto();
			}

			return true;
		}

		// 목표 달성 판정 — 카운터형(제작·월드보스)은 클라 카운터, 나머지는 서버 저장값으로 재평가한다.
		// 이미 조건을 채운 채로 퀘스트가 열려도 즉시 달성된다 (설계 6.4).
		private static bool isObjectiveMet(QuestTarget target, int counter, out string err)
		{
			err = null;

			if (QuestRules.IsCounterTarget(target.type) == true)
			{
				if (counter < QuestRules.GetRequiredCount(target))
				{
					err = "counter objective not met: " + counter;
					return false;
				}

				return true;
			}

			switch (target.type)
			{
				case QuestTargetType.RoomClear:
				case QuestTargetType.RoomVisit:
				case QuestTargetType.FloorBossKill:
				case QuestTargetType.AltarClear:
					return isFieldObjectiveMet(target, out err);

				case QuestTargetType.ReachLevel:
				{
					if (MyData.Load("USER_CHARACTER", out CharacterDto character, out err) == false)
					{
						return false;
					}

					int level = CharacterRules.LevelFromExp(character.totalExp);
					return check(level >= target.level, "level " + level + "/" + target.level, out err);
				}

				// 최고 전투력 기준 — 현재 전투력이 떨어져도 달성은 취소되지 않는다 (퀘스트 설계 5.2).
				case QuestTargetType.ReachBattlePower:
				{
					if (RankOps.TryGetBestBattlePower(out int best, out err) == false)
					{
						return false;
					}

					return check(best >= target.battlePower, "battle power " + best + "/" + target.battlePower, out err);
				}

				case QuestTargetType.EquipWear:
				case QuestTargetType.EquipEnhance:
					return isEquipObjectiveMet(target, out err);

				case QuestTargetType.RankUp:
				{
					if (MyData.Load("USER_MERCENARY", out MercenaryDto mercenary, out err) == false)
					{
						return false;
					}

					int rank = MercenaryRules.GetRank(mercenary);
					return check(rank >= target.rank, "rank " + rank + "/" + target.rank, out err);
				}
			}

			err = "unsupported objective: " + target.type;
			return false;
		}

		// 방·방문·층 보스·제단 — USER_FIELD 의 방 상태 · 방문 기록과 제단 기록. 방문은 같은 요청에 실린 정산이 먼저 반영한다.
		private static bool isFieldObjectiveMet(QuestTarget target, out string err)
		{
			if (MyData.Load("USER_FIELD", out FieldSessionDto field, out err) == false)
			{
				return false;
			}

			switch (target.type)
			{
				case QuestTargetType.RoomClear:
					return check(FieldRoomRules.GetState(field, target.roomId) == FieldRoomState.Cleared, "room not cleared: " + target.roomId, out err);

				case QuestTargetType.RoomVisit:
					return check(FieldRoomRules.IsVisited(field, target.roomId), "room not visited: " + target.roomId, out err);

				case QuestTargetType.FloorBossKill:
					return check(QuestRules.IsFloorBossCleared(field, target.fieldId), "floor boss not cleared: " + target.fieldId, out err);

				case QuestTargetType.AltarClear:
				{
					int openStage = FieldAltarRules.GetOpenStage(field, target.altarId);
					return check(QuestRules.IsAltarStageCleared(openStage, target.stage), "altar stage " + openStage + "/" + target.stage, out err);
				}
			}

			err = "unsupported objective: " + target.type;
			return false;
		}

		// 장착 등급·최고 강화 단계 — USER_INVENTORY 의 장비 인스턴스(equippedSlot 은 SaveLoadout 이 맞춰 둔다).
		private static bool isEquipObjectiveMet(QuestTarget target, out string err)
		{
			if (MyData.Load("USER_INVENTORY", out InventoryDto inventory, out err) == false)
			{
				return false;
			}

			int value = 0;
			for (int i = 0; i < inventory.equipments.Count; i++)
			{
				EquipmentInstanceDto equipment = inventory.equipments[i];
				if (target.type == QuestTargetType.EquipEnhance)
				{
					value = Math.Max(value, equipment.level);
				}
				else if (equipment.equippedSlot != 0 && equipment.grade >= (int)target.grade)
				{
					value++;
				}
			}

			int required = QuestRules.GetRequiredCount(target);
			return check(value >= required, target.type + " " + value + "/" + required, out err);
		}

		private static bool check(bool met, string reason, out string err)
		{
			err = met == true ? null : "objective not met: " + reason;
			return met;
		}

		private static Param toParam(object dto)
		{
			Param param = new Param();
			param.Add("Data", JsonConvert.SerializeObject(dto));
			return param;
		}
	}
}

namespace BackendFunction
{
	// 콘텐츠 해금 서버 차단 — 메인 퀘스트가 여는 콘텐츠는 해금 전 요청을 거절한다 (퀘스트 설계 2장).
	// 해금 기록은 따로 없다 — USER_QUEST.clearedQuestId 와 해금 퀘스트 ID 를 비교한다(공유 QuestRules).
	public static class QuestOps
	{
		// 열려 있으면 true. 잠겼거나 퀘스트를 읽지 못하면 false 와 사유.
		public static bool CheckUnlocked(UnlockContent content, out string err)
		{
			err = null;

			// 체인에 해금 퀘스트가 없는 콘텐츠는 잠글 지점이 없다 — 테이블을 읽지 않는다.
			if (QuestRules.GetUnlockQuestId(content) <= 0)
			{
				return true;
			}

			if (MyData.Load("USER_QUEST", out QuestDto quest, out err) == false)
			{
				return false;
			}

			if (QuestRules.IsUnlocked(content, quest.clearedQuestId) == false)
			{
				err = "content locked: " + content;
				return false;
			}

			return true;
		}
	}
}
