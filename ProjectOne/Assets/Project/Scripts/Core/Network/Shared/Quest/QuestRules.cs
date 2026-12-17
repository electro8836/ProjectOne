using System;
using System.Collections.Generic;
using System.Globalization;
using EDT;

namespace ProjectOne.Shared
{
	// 퀘스트 목표 1개 — QuestParam_1~2 를 목표 타입별로 해석한 값. 타입마다 쓰는 필드가 다르다 (퀘스트 설계 5.2).
	public struct QuestTarget
	{
		public QuestTargetType type;

		public int roomId;				// RoomClear · RoomVisit
		public int fieldId;				// FloorBossKill
		public int level;				// ReachLevel · EquipEnhance(강화 단계)
		public int battlePower;			// ReachBattlePower — 최고 전투력 기준
		public ItemGradeType grade;		// EquipWear 최소 등급
		public int rank;				// RankUp — MercenaryRank.ID
		public int altarId;				// AltarClear
		public int stage;				// AltarClear 단계
		public int worldBossId;			// WorldBossKill (0 = 아무 보스)
		public int count;				// EquipWear 부위 수 · EquipCraft · WorldBossKill 횟수
	}

	// 퀘스트 규칙 중 테이블만 보고 판단하는 부분. 클라·서버 공용.
	//
	// QuestParam_1~2 는 자유 형식 문자열이고 QuestTargetType 마다 뜻이 다르다 (설계 5.2 표가 전부).
	//
	//   RoomClear        Param1=방 ID
	//   RoomVisit        Param1=방 ID              (NPC 방 · 제단 방 방문)
	//   FloorBossKill    Param1=층 ID              (층 최종 방 클리어)
	//   ReachLevel       Param1=레벨
	//   ReachBattlePower Param1=전투력             (최고 전투력 기준)
	//   EquipWear        Param1=최소 등급(이름)    Param2=부위 수(비면 1)
	//   EquipEnhance     Param1=강화 단계          (보유 장비 중 최고)
	//   EquipCraft       Param1=횟수               (이 퀘스트가 열린 뒤 누적 — 카운터)
	//   RankUp           Param1=계급(MercenaryRank ID)
	//   AltarClear       Param1=제단 ID            Param2=단계(비면 1)
	//   WorldBossKill    Param1=월드보스 ID(0=아무 보스)  Param2=횟수(비면 1) — 카운터
	//
	// 체인은 ID 오름차순이다 — 클리어한 마지막 ID 보다 큰 것 중 가장 작은 ID 가 다음 퀘스트다.
	// 콘텐츠 해금은 따로 저장하지 않는다 — ClearedQuestId ≥ 그 콘텐츠의 해금 퀘스트 ID 로 판정한다 (설계 2.1).
	public static class QuestRules
	{
		// ID 오름차순 — 처음 쓸 때 만든다.
		private static List<int> _chain;

		// 콘텐츠 → 해금 퀘스트 ID. 처음 쓸 때 만든다.
		private static Dictionary<UnlockContent, int> _unlockQuest;

		// 목표 파라미터를 해석한다. 해석에 실패하면 false — 진행 대상에서 제외한다.
		public static bool TryParseTarget(Table_Quest.Row row, out QuestTarget target)
		{
			target = default(QuestTarget);
			if (row == null)
			{
				return false;
			}

			target.type = row.QuestTargetType;

			switch (row.QuestTargetType)
			{
				case QuestTargetType.RoomClear:
				case QuestTargetType.RoomVisit:
					target.roomId = parseInt(row.QuestParam_1, 0);
					return target.roomId > 0;

				case QuestTargetType.FloorBossKill:
					target.fieldId = parseInt(row.QuestParam_1, 0);
					return target.fieldId > 0;

				case QuestTargetType.ReachLevel:
				case QuestTargetType.EquipEnhance:
					target.level = parseInt(row.QuestParam_1, 0);
					return target.level > 0;

				case QuestTargetType.ReachBattlePower:
					target.battlePower = parseInt(row.QuestParam_1, 0);
					return target.battlePower > 0;

				case QuestTargetType.EquipWear:
					if (Enum.TryParse(trim(row.QuestParam_1), out target.grade) == false || target.grade == ItemGradeType.None)
					{
						return false;
					}

					target.count = parseInt(row.QuestParam_2, 1);
					return target.count > 0;

				case QuestTargetType.EquipCraft:
					target.count = parseInt(row.QuestParam_1, 0);
					return target.count > 0;

				case QuestTargetType.RankUp:
					target.rank = parseInt(row.QuestParam_1, 0);
					return target.rank > 0;

				case QuestTargetType.AltarClear:
					target.altarId = parseInt(row.QuestParam_1, 0);
					target.stage = parseInt(row.QuestParam_2, 1);
					return target.altarId > 0 && target.stage > 0;

				case QuestTargetType.WorldBossKill:
					target.worldBossId = parseInt(row.QuestParam_1, -1);
					target.count = parseInt(row.QuestParam_2, 1);
					return target.worldBossId >= 0 && target.count > 0;
			}

			return false;
		}

		// 진행도 분모 — 카운터형은 횟수, 수치 도달형은 목표값, EquipWear 는 부위 수, 나머지는 1.
		public static int GetRequiredCount(QuestTarget target)
		{
			switch (target.type)
			{
				case QuestTargetType.ReachLevel:
				case QuestTargetType.EquipEnhance:
					return target.level;

				case QuestTargetType.ReachBattlePower:
					return target.battlePower;

				case QuestTargetType.EquipWear:
				case QuestTargetType.EquipCraft:
				case QuestTargetType.WorldBossKill:
					return target.count;
			}

			return 1;
		}

		// 진행 상태를 카운터로 저장하는 목표인가 — 서버는 이 카운터를 클라 값으로 받는다. 나머지는 매번 재평가한다.
		public static bool IsCounterTarget(QuestTargetType type)
		{
			return type == QuestTargetType.EquipCraft || type == QuestTargetType.WorldBossKill;
		}

		// 그 층의 층 보스(최종 방)를 클리어했는가.
		public static bool IsFloorBossCleared(FieldSessionDto field, int fieldId)
		{
			Table_FieldRoom.Row final = FieldRoomRules.FindFinalRoom(fieldId);
			return final != null && FieldRoomRules.GetState(field, final.ID) == FieldRoomState.Cleared;
		}

		// 제단의 그 단계를 클리어했는가 — 단계를 깨면 다음 단계가 열리므로 열린 단계가 더 높으면 깬 것이다.
		// 마지막 단계는 깨도 기록이 남지 않는다 — 검증 단계에서 목표로 쓰지 못하게 막는다.
		public static bool IsAltarStageCleared(int openStage, int stage)
		{
			return openStage > stage;
		}

		// ── 체인 ──────────────────────────────────────────────────────

		// 클리어한 마지막 퀘스트 다음 ID. 다 깼으면 0.
		public static int GetNextQuestId(int clearedQuestId)
		{
			List<int> chain = getChain();
			for (int i = 0; i < chain.Count; i++)
			{
				if (chain[i] > clearedQuestId)
				{
					return chain[i];
				}
			}

			return 0;
		}

		// ── 콘텐츠 해금 ───────────────────────────────────────────────

		// 그 콘텐츠를 여는 퀘스트 ID. 체인에 해금 퀘스트가 없으면 0 — 아직 잠글 지점이 없는 콘텐츠라 열린 것으로 본다.
		public static int GetUnlockQuestId(UnlockContent content)
		{
			Dictionary<UnlockContent, int> map = getUnlockMap();
			int questId;
			return map.TryGetValue(content, out questId) == true ? questId : 0;
		}

		public static bool IsUnlocked(UnlockContent content, int clearedQuestId)
		{
			if (content == UnlockContent.None)
			{
				return true;
			}

			return clearedQuestId >= GetUnlockQuestId(content);
		}

		// ── 내부 ──────────────────────────────────────────────────────

		private static List<int> getChain()
		{
			if (_chain != null)
			{
				return _chain;
			}

			List<int> chain = new List<int>();
			Dictionary<int, Table_Quest.Row>.Enumerator e = Table_Quest.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				if (e.Current.Value.ID > 0)
				{
					chain.Add(e.Current.Value.ID);
				}
			}

			chain.Sort();
			_chain = chain;
			return _chain;
		}

		// 같은 콘텐츠가 두 행에 있으면 앞(작은 ID) 행이 이긴다 — 검증 단계가 경고한다.
		private static Dictionary<UnlockContent, int> getUnlockMap()
		{
			if (_unlockQuest != null)
			{
				return _unlockQuest;
			}

			Dictionary<UnlockContent, int> map = new Dictionary<UnlockContent, int>();
			List<int> chain = getChain();
			for (int i = 0; i < chain.Count; i++)
			{
				Table_Quest.Row row = Table_Quest.Get(chain[i]);
				if (row == null || row.UnlockContent == UnlockContent.None || map.ContainsKey(row.UnlockContent) == true)
				{
					continue;
				}

				map[row.UnlockContent] = row.ID;
			}

			_unlockQuest = map;
			return _unlockQuest;
		}

		private static string trim(string text)
		{
			return (text == null) ? string.Empty : text.Trim();
		}

		private static int parseInt(string text, int fallback)
		{
			if (string.IsNullOrEmpty(text) == true)
			{
				return fallback;
			}

			int value;
			if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) == true)
			{
				return value;
			}

			return fallback;
		}
	}
}
