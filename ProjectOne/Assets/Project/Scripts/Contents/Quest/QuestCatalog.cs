using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.Shared;
using ProjectOne.Localizing;

namespace ProjectOne.Quests
{
	// 퀘스트 정적 조회 캐시 + 데이터 정합성 검증.
	//
	// QuestParam_1~2 의 슬롯 뜻은 공유 QuestRules 의 표가 전부다 — 서버도 같은 해석을 쓴다.
	// 판정 때마다 문자열을 파싱하지 않도록 Build 시점에 강타입으로 굽는다.
	//
	// RewardCatalog / ConsumableCatalog 와 동일 패턴 — BootState 가 테이블 로드 직후 Build() 를 호출한다.
	public static class QuestCatalog
	{
		// 파싱이 끝난 퀘스트 1개. 목표 타입별로 쓰는 필드가 다르다 (QuestTarget).
		public sealed class BakedQuest
		{
			public Table_Quest.Row row;
			public QuestTarget target;

			// 파싱에 실패한 퀘스트는 진행 대상에서 제외한다. 경고는 Build 가 이미 냈다.
			public bool isValid;
		}

		private static readonly Dictionary<int, BakedQuest> _byId = new Dictionary<int, BakedQuest>();

		// 퀘스트 체인 — ID 오름차순. ID 가 곧 진행 순서 데이터다.
		private static readonly List<BakedQuest> _chain = new List<BakedQuest>();

		// NPC 방별 NPC 배치
		private static readonly Dictionary<int, List<Table_NpcSpawn.Row>> _spawnsByRoom = new Dictionary<int, List<Table_NpcSpawn.Row>>();

		private static readonly List<Table_NpcSpawn.Row> _emptySpawns = new List<Table_NpcSpawn.Row>();

		// NPC 대사 — (NpcID, QuestID, TriggerType) → 말풍선에 보일 글. Text 의 '|' 는 줄바꿈이다.
		private static readonly Dictionary<long, string> _dialogs = new Dictionary<long, string>();

		private static readonly char[] _lineSeparator = { '|' };

		private static bool _built;

		public static bool IsBuilt
		{
			get { return _built; }
		}

		public static void Build()
		{
			_byId.Clear();
			_chain.Clear();
			_spawnsByRoom.Clear();
			_dialogs.Clear();

			buildQuests();
			buildSpawns();
			buildDialogs();

			_built = true;
			Debug.Log($"[QuestCatalog] 구축 완료 — 퀘스트:{_byId.Count} NPC:{Table_Npc.All().Count} 배치:{Table_NpcSpawn.All().Count}");

			validate();
		}

		// ── 조회 ──────────────────────────────────────────────────────

		public static BakedQuest Get(int questId)
		{
			BakedQuest baked;
			_byId.TryGetValue(questId, out baked);
			return baked;
		}

		public static IReadOnlyList<BakedQuest> Chain
		{
			get { return _chain; }
		}

		// 클리어한 마지막 퀘스트 ID 를 넘기면 그 다음 퀘스트를 돌려준다.
		// 없으면 null — 마지막까지 다 깼다는 뜻이다.
		public static BakedQuest GetNext(int clearedQuestId)
		{
			for (int i = 0; i < _chain.Count; i++)
			{
				if (_chain[i].row.ID > clearedQuestId)
				{
					return _chain[i];
				}
			}

			return null;
		}

		public static IReadOnlyList<Table_NpcSpawn.Row> GetSpawnsOfRoom(int roomId)
		{
			List<Table_NpcSpawn.Row> list;
			if (_spawnsByRoom.TryGetValue(roomId, out list) == true)
			{
				return list;
			}

			return _emptySpawns;
		}

		// NPC 표시 이름 "직함 이름" — 직함이 없으면 이름만.
		public static string GetNpcLabel(Table_Npc.Row npc)
		{
			if (npc.Title == Localization.None)
			{
				return Loc.Get(npc.Name);
			}

			return Loc.Get(npc.Title) + " " + Loc.Get(npc.Name);
		}

		// NPC 등장 조건 (설계 5.3).
		//
		// UseSpawnEnd 를 반드시 먼저 본다. 빈칸은 0이라 `Cleared >= 0` 이 항상 참이고,
		// 이 한 줄을 빠뜨리면 모든 NPC 가 에러 없이 사라진다.
		public static bool IsSpawnActive(Table_NpcSpawn.Row row, int clearedQuestId)
		{
			if (row == null)
			{
				return false;
			}

			if (clearedQuestId < row.SpawnStartQuestID)
			{
				return false;
			}

			if (row.UseSpawnEnd == true && clearedQuestId >= row.SpawnEndQuestID)
			{
				return false;
			}

			return true;
		}

		// NPC 에게 말을 걸었을 때 보일 대사 (설계 7.5).
		//
		// 진행 중 퀘스트에 이 NPC 의 대사 행이 있으면 목표 미달은 QuestProgress, 달성(수령 대기)은 QuestComplete.
		// 그런 행이 없으면 퀘스트 무관 Default. 그것도 없으면 null.
		public static string ResolveDialog(int npcId, QuestBook book)
		{
			string text;
			QuestProgress current = book.Current;
			if (current.IsActive == true)
			{
				DialogTriggerType trigger = book.IsObjectiveMet(current.questId) == true ? DialogTriggerType.QuestComplete : DialogTriggerType.QuestProgress;
				if (_dialogs.TryGetValue(dialogKey(npcId, current.questId, trigger), out text) == true)
				{
					return text;
				}
			}

			_dialogs.TryGetValue(dialogKey(npcId, 0, DialogTriggerType.Default), out text);
			return text;
		}

		private static long dialogKey(int npcId, int questId, DialogTriggerType trigger)
		{
			return ((long)npcId << 40) | ((long)questId << 8) | (long)trigger;
		}

		// ── 구축 ──────────────────────────────────────────────────────

		private static void buildQuests()
		{
			Dictionary<int, Table_Quest.Row> all = Table_Quest.All();
			Dictionary<int, Table_Quest.Row>.Enumerator e = all.GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_Quest.Row row = e.Current.Value;
				if (row.ID <= 0)
				{
					continue;
				}

				BakedQuest baked = bake(row);
				_byId[row.ID] = baked;
				_chain.Add(baked);
			}

			_chain.Sort(compareById);
		}

		private static int compareById(BakedQuest a, BakedQuest b)
		{
			return a.row.ID.CompareTo(b.row.ID);
		}

		// 파라미터 해석은 서버와 같이 쓰는 QuestRules 가 한다(규칙 한 벌).
		private static BakedQuest bake(Table_Quest.Row row)
		{
			QuestTarget target;
			bool isValid = QuestRules.TryParseTarget(row, out target);

			BakedQuest baked = new BakedQuest();
			baked.row = row;
			baked.target = target;
			baked.isValid = isValid;
			return baked;
		}

		private static void buildSpawns()
		{
			Dictionary<int, Table_NpcSpawn.Row> all = Table_NpcSpawn.All();
			Dictionary<int, Table_NpcSpawn.Row>.Enumerator e = all.GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_NpcSpawn.Row row = e.Current.Value;
				if (row.RoomID <= 0)
				{
					continue;
				}

				List<Table_NpcSpawn.Row> list;
				if (_spawnsByRoom.TryGetValue(row.RoomID, out list) == false)
				{
					list = new List<Table_NpcSpawn.Row>(4);
					_spawnsByRoom[row.RoomID] = list;
				}

				list.Add(row);
			}
		}

		// 행 오류(키 중복·잘못된 조합)는 검증 단계에서 따로 경고한다 — 여기서는 먼저 온 행을 쓴다.
		private static void buildDialogs()
		{
			Dictionary<int, Table_NpcDialog.Row> all = Table_NpcDialog.All();
			Dictionary<int, Table_NpcDialog.Row>.Enumerator e = all.GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_NpcDialog.Row row = e.Current.Value;
				long key = dialogKey(row.NpcID, row.QuestID, row.TriggerType);
				if (row.NpcID <= 0 || _dialogs.ContainsKey(key) == true)
				{
					continue;
				}

				_dialogs[key] = toLines(Loc.Get(row.Text));
			}
		}

		// '|' 로 나눈 조각을 줄바꿈으로 잇는다. 빈 조각은 버린다.
		private static string toLines(string text)
		{
			string[] parts = string.IsNullOrEmpty(text) == true ? new string[0] : text.Split(_lineSeparator);
			List<string> lines = new List<string>(parts.Length);
			for (int i = 0; i < parts.Length; i++)
			{
				string line = parts[i].Trim();
				if (line.Length > 0)
				{
					lines.Add(line);
				}
			}

			return string.Join("\n", lines);
		}

		// ── 검증 ──────────────────────────────────────────────────────
		//
		// 경고 목록이 곧 채워야 할 엑셀 작업 지시서다.

		private static void validate()
		{
			int issues = 0;
			issues += validateQuests();
			issues += validateNpcs();
			issues += validateDialogs();

			if (issues > 0)
			{
				Debug.LogWarning($"[QuestCatalog] 데이터 정합성 문제 {issues}건 — 위 경고 목록이 채워야 할 엑셀 작업입니다.");
			}
		}

		private static int validateQuests()
		{
			int issues = 0;
			HashSet<UnlockContent> unlocks = new HashSet<UnlockContent>();

			Dictionary<int, BakedQuest>.Enumerator e = _byId.GetEnumerator();
			while (e.MoveNext() == true)
			{
				BakedQuest baked = e.Current.Value;
				Table_Quest.Row row = baked.row;

				if (row.CompleteType == QuestCompleteType.None)
				{
					Debug.LogWarning($"[QuestCatalog] Quest {row.ID} 의 CompleteType 이 비었습니다 — 수령 방식이 없어 영원히 완료되지 않습니다.");
					issues++;
				}

				if (row.UnlockContent != UnlockContent.None && unlocks.Add(row.UnlockContent) == false)
				{
					Debug.LogWarning($"[QuestCatalog] Quest {row.ID} 의 UnlockContent {row.UnlockContent} 가 다른 행에도 있습니다 — 해금 퀘스트는 콘텐츠마다 하나입니다.");
					issues++;
				}

				if (baked.isValid == false)
				{
					Debug.LogWarning($"[QuestCatalog] Quest {row.ID} 의 목표 파라미터를 {row.QuestTargetType} 으로 해석하지 못했습니다.");
					issues++;
					continue;
				}

				issues += validateTarget(baked);
			}

			return issues;
		}

		private static int validateTarget(BakedQuest baked)
		{
			int issues = 0;
			Table_Quest.Row row = baked.row;
			QuestTarget target = baked.target;

			switch (row.QuestTargetType)
			{
				case QuestTargetType.RoomClear:
				case QuestTargetType.RoomVisit:
					issues += warnIf(Table_FieldRoom.Get(target.roomId) == null, row, $"방 {target.roomId} 가 FieldRoom 에 없습니다.");
					break;

				case QuestTargetType.FloorBossKill:
					issues += warnIf(FieldRoomRules.FindFinalRoom(target.fieldId) == null, row, $"층 {target.fieldId} 의 최종 방이 없습니다.");
					break;

				case QuestTargetType.RankUp:
					issues += warnIf(Table_MercenaryRank.Get(target.rank) == null, row, $"계급 {target.rank} 가 MercenaryRank 에 없습니다.");
					break;

				case QuestTargetType.AltarClear:
					issues += warnIf(Table_FieldAltar.Get(target.altarId) == null, row, $"제단 {target.altarId} 가 FieldAltar 에 없습니다.");
					// 마지막 단계는 깨도 다음 단계가 열리지 않아 기록이 남지 않는다 (QuestRules.IsAltarStageCleared).
					issues += warnIf(target.stage >= FieldAltarRules.GetMaxStage(target.altarId), row, $"제단 단계 {target.stage} 는 마지막 단계 이상이라 달성 기록이 남지 않습니다.");
					break;

				case QuestTargetType.WorldBossKill:
					issues += warnIf(target.worldBossId > 0 && Table_WorldBoss.Get(target.worldBossId) == null, row, $"월드보스 {target.worldBossId} 가 WorldBoss 에 없습니다.");
					break;
			}

			// 정의되지 않은 슬롯에 값이 있으면 오타일 가능성이 크다 (설계 8장).
			bool usesParam2 = row.QuestTargetType == QuestTargetType.EquipWear
				|| row.QuestTargetType == QuestTargetType.AltarClear
				|| row.QuestTargetType == QuestTargetType.WorldBossKill;
			issues += warnIf(usesParam2 == false && string.IsNullOrEmpty(row.QuestParam_2) == false, row, $"{row.QuestTargetType} 는 QuestParam_2 를 쓰지 않습니다 — 값 '{row.QuestParam_2}' 무시.");

			if (row.RewardGroupID > 0 && Reward.RewardCatalog.GetGroup(row.RewardGroupID).Count == 0)
			{
				Debug.LogWarning($"[QuestCatalog] Quest {row.ID} 의 보상 그룹 {row.RewardGroupID} 에 Reward 행이 없습니다.");
				issues++;
			}

			return issues;
		}

		private static int warnIf(bool condition, Table_Quest.Row row, string message)
		{
			if (condition == false)
			{
				return 0;
			}

			Debug.LogWarning($"[QuestCatalog] Quest {row.ID} — {message}");
			return 1;
		}

		private static int validateNpcs()
		{
			int issues = 0;

			Dictionary<int, Table_NpcSpawn.Row> spawns = Table_NpcSpawn.All();
			Dictionary<int, Table_NpcSpawn.Row>.Enumerator se = spawns.GetEnumerator();
			while (se.MoveNext() == true)
			{
				Table_NpcSpawn.Row row = se.Current.Value;

				if (Table_Npc.Get(row.NpcID) == null)
				{
					Debug.LogWarning($"[QuestCatalog] NpcSpawn {row.ID} 의 NpcID {row.NpcID} 가 Npc 테이블에 없습니다.");
					issues++;
				}

				Table_FieldRoom.Row room = Table_FieldRoom.Get(row.RoomID);
				if (room == null || room.RoomType != FieldRoomType.Npc)
				{
					Debug.LogWarning($"[QuestCatalog] NpcSpawn {row.ID} 의 RoomID {row.RoomID} 가 NPC 방이 아닙니다.");
					issues++;
				}

				if (row.UseSpawnEnd == true && row.SpawnEndQuestID <= 0)
				{
					Debug.LogWarning($"[QuestCatalog] NpcSpawn {row.ID} 의 UseSpawnEnd 가 TRUE 인데 SpawnEndQuestID 가 비었습니다 — 즉시 사라집니다.");
					issues++;
				}
				else if (row.UseSpawnEnd == false && row.SpawnEndQuestID > 0)
				{
					Debug.LogWarning($"[QuestCatalog] NpcSpawn {row.ID} 의 SpawnEndQuestID 가 채워졌지만 UseSpawnEnd 가 FALSE 라 무시됩니다.");
					issues++;
				}
			}

			return issues;
		}

		private static int validateDialogs()
		{
			int issues = 0;
			HashSet<long> keys = new HashSet<long>();

			Dictionary<int, Table_NpcDialog.Row> all = Table_NpcDialog.All();
			Dictionary<int, Table_NpcDialog.Row>.Enumerator e = all.GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_NpcDialog.Row row = e.Current.Value;

				if (Table_Npc.Get(row.NpcID) == null)
				{
					Debug.LogWarning($"[QuestCatalog] NpcDialog {row.ID} 의 NpcID {row.NpcID} 가 Npc 테이블에 없습니다.");
					issues++;
				}

				bool isDefault = row.TriggerType == DialogTriggerType.Default;
				if (row.TriggerType == DialogTriggerType.None)
				{
					Debug.LogWarning($"[QuestCatalog] NpcDialog {row.ID} 의 TriggerType 이 비었습니다 — 어떤 경우에도 보이지 않습니다.");
					issues++;
				}
				else if (isDefault == true && row.QuestID > 0)
				{
					Debug.LogWarning($"[QuestCatalog] NpcDialog {row.ID} 는 Default 인데 QuestID {row.QuestID} 가 있습니다 — Default 는 QuestID 를 비워야 보입니다.");
					issues++;
				}
				else if (isDefault == false && Get(row.QuestID) == null)
				{
					Debug.LogWarning($"[QuestCatalog] NpcDialog {row.ID} 의 QuestID {row.QuestID} 가 Quest 테이블에 없습니다.");
					issues++;
				}

				if (row.Text == Localization.None)
				{
					Debug.LogWarning($"[QuestCatalog] NpcDialog {row.ID} 의 Text 가 비었습니다.");
					issues++;
				}

				if (keys.Add(dialogKey(row.NpcID, row.QuestID, row.TriggerType)) == false)
				{
					Debug.LogWarning($"[QuestCatalog] NpcDialog {row.ID} 가 같은 (NpcID {row.NpcID}, QuestID {row.QuestID}, {row.TriggerType}) 행과 겹칩니다 — 먼저 온 행만 쓰입니다.");
					issues++;
				}
			}

			return issues;
		}
	}
}
