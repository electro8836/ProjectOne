using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 제단 규칙 (월드진행 설계 10장). 클라 진행과 서버 정산이 같은 규칙을 쓴다.
	//
	//   발견   : 제단 방에 처음 들어가면 발견 — 1단계가 열린다 (FieldRoomRules.TryEnter 가 부른다).
	//   활성화 : 열린 단계 중 하나를 골라 그 제단의 인장 1개를 쓰고 판을 시작한다.
	//   성공   : 학살 = 시간 종료 때 처치 수 ≥ 목표, 정예 = 정예 전부 처치, 파괴 = 대상 파괴. 처음 깬 단계면 다음 단계가 열린다.
	//   보상   : 단계 보상 그룹. 학살은 처치 수에 비례해 재화량이 늘어난다(목표 = 100%, 상한 = BonusRewardCap).
	public static class FieldAltarRules
	{
		// 활성화 1회에 쓰는 인장 수 — 단계와 관계없다.
		public const int SealCost = 1;

		// 정예·파괴 — 제한 시간을 넘긴 정산을 받아 주는 여유(요청 왕복·연출).
		public const int LateGraceMs = 30000;

		// 학살 — 시간 종료 전에 온 정산을 받아 주는 여유(서버·클라 시계 차).
		public const int EarlyGraceMs = 2000;

		private static Dictionary<int, Table_FieldAltar.Row> _byRoom;
		private static Dictionary<long, Table_FieldAltarStage.Row> _byStage;
		private static Dictionary<int, int> _maxStage;

		// ── 테이블 ────────────────────────────────────────────────────

		public static Table_FieldAltar.Row FindByRoom(int roomId)
		{
			ensureIndex();
			Table_FieldAltar.Row row;
			return _byRoom.TryGetValue(roomId, out row) ? row : null;
		}

		public static Table_FieldAltarStage.Row FindStage(int altarId, int stage)
		{
			ensureIndex();
			Table_FieldAltarStage.Row row;
			return _byStage.TryGetValue(stageKey(altarId, stage), out row) ? row : null;
		}

		public static int GetMaxStage(int altarId)
		{
			ensureIndex();
			int max;
			return _maxStage.TryGetValue(altarId, out max) ? max : 0;
		}

		// ── 진행 상태 ─────────────────────────────────────────────────

		public static FieldAltarDto GetAltar(FieldSessionDto dto, int altarId)
		{
			for (int i = 0; i < dto.altars.Count; i++)
			{
				if (dto.altars[i].altarId == altarId)
				{
					return dto.altars[i];
				}
			}

			return null;
		}

		public static bool IsDiscovered(FieldSessionDto dto, int altarId)
		{
			return GetAltar(dto, altarId) != null;
		}

		// 열린 최고 단계. 발견 전이면 0.
		public static int GetOpenStage(FieldSessionDto dto, int altarId)
		{
			FieldAltarDto altar = GetAltar(dto, altarId);
			return (altar != null) ? altar.openStage : 0;
		}

		// 제단 방에 들어왔다 — 처음이면 발견하고 1단계를 연다. 새로 발견했으면 true.
		public static bool Discover(FieldSessionDto dto, Table_FieldRoom.Row room)
		{
			Table_FieldAltar.Row altar = (room != null) ? FindByRoom(room.ID) : null;
			if (altar == null || IsDiscovered(dto, altar.ID) == true)
			{
				return false;
			}

			FieldAltarDto state = new FieldAltarDto();
			state.altarId = altar.ID;
			state.openStage = 1;
			dto.altars.Add(state);
			return true;
		}

		// 활성화 가능한 단계인가 — 발견했고, 열린 단계 이하이며, 단계 행이 있다.
		public static bool CanStart(FieldSessionDto dto, Table_FieldAltar.Row altar, int stage)
		{
			if (altar == null || stage < 1 || stage > GetOpenStage(dto, altar.ID))
			{
				return false;
			}

			return FindStage(altar.ID, stage) != null;
		}

		// 성공한 단계가 열린 최고 단계면 다음 단계를 연다. 새로 열었으면 true.
		public static bool OpenNext(FieldSessionDto dto, Table_FieldAltar.Row altar, int stage)
		{
			FieldAltarDto state = (altar != null) ? GetAltar(dto, altar.ID) : null;
			if (state == null || stage != state.openStage || stage >= GetMaxStage(altar.ID))
			{
				return false;
			}

			state.openStage = stage + 1;
			return true;
		}

		// ── 판정 ──────────────────────────────────────────────────────

		// 한 판에서 나올 수 있는 최대 처치 수 — 정산 검증용.
		// 학살 = 처음 동시 수 + 보충 간격마다 1마리, 정예 = 정예 수, 파괴 = 대상 1 + 잡몹(학살과 같은 식).
		public static int GetMaxKills(Table_FieldAltar.Row altar, Table_FieldAltarStage.Row stage)
		{
			if (altar == null || stage == null)
			{
				return 0;
			}

			if (altar.AltarType == FieldAltarType.Elite)
			{
				return stage.TargetCount;
			}

			int refills = 0;
			if (altar.RefillSeconds > 0f)
			{
				refills = (int)(altar.TimeLimit / altar.RefillSeconds) + 1;
			}

			int max = altar.MaxAlive + refills;
			if (altar.AltarType == FieldAltarType.Destroy)
			{
				max += 1;
			}

			return max;
		}

		// 성공했는가. killCount = 판에서 처치한 수(파괴는 대상 제외 잡몹), targetDestroyed = 파괴 대상을 부쉈는가.
		// elapsedMs 는 판 시작부터 정산까지 — 서버는 자기 시계로 잰다.
		public static bool IsSuccess(Table_FieldAltar.Row altar, Table_FieldAltarStage.Row stage, int killCount, bool targetDestroyed, long elapsedMs)
		{
			if (altar == null || stage == null)
			{
				return false;
			}

			long limitMs = (long)(altar.TimeLimit * 1000f);
			if (altar.AltarType == FieldAltarType.Slaughter)
			{
				return killCount >= stage.TargetCount && elapsedMs >= limitMs - EarlyGraceMs;
			}

			if (elapsedMs > limitMs + LateGraceMs)
			{
				return false;
			}

			if (altar.AltarType == FieldAltarType.Elite)
			{
				return killCount >= stage.TargetCount;
			}

			return targetDestroyed;
		}

		// 학살 — 재화 수량 보너스(퍼밀). 목표 처치 수 = 0, 넘긴 만큼 비례해 늘고 BonusRewardCap 배율에서 멈춘다. 다른 제단은 0.
		public static int GetCurrencyBonusPermille(Table_FieldAltar.Row altar, Table_FieldAltarStage.Row stage, int killCount)
		{
			if (altar == null || stage == null || altar.AltarType != FieldAltarType.Slaughter || stage.TargetCount <= 0)
			{
				return 0;
			}

			int ratio = killCount * 1000 / stage.TargetCount;
			int cap = (int)(altar.BonusRewardCap * 1000f + 0.5f);
			if (cap > 0 && ratio > cap)
			{
				ratio = cap;
			}

			return (ratio > 1000) ? ratio - 1000 : 0;
		}

		// ── 내부 ──────────────────────────────────────────────────────

		private static long stageKey(int altarId, int stage)
		{
			return ((long)altarId << 32) | (uint)stage;
		}

		private static void ensureIndex()
		{
			if (_byRoom != null)
			{
				return;
			}

			Dictionary<int, Table_FieldAltar.Row> byRoom = new Dictionary<int, Table_FieldAltar.Row>();
			Dictionary<int, Table_FieldAltar.Row>.Enumerator altars = Table_FieldAltar.All().GetEnumerator();
			while (altars.MoveNext() == true)
			{
				Table_FieldAltar.Row row = altars.Current.Value;
				byRoom[row.RoomID] = row;
			}

			Dictionary<long, Table_FieldAltarStage.Row> byStage = new Dictionary<long, Table_FieldAltarStage.Row>();
			Dictionary<int, int> maxStage = new Dictionary<int, int>();
			Dictionary<int, Table_FieldAltarStage.Row>.Enumerator stages = Table_FieldAltarStage.All().GetEnumerator();
			while (stages.MoveNext() == true)
			{
				Table_FieldAltarStage.Row row = stages.Current.Value;
				byStage[stageKey(row.AltarID, row.Stage)] = row;

				int max;
				if (maxStage.TryGetValue(row.AltarID, out max) == false || row.Stage > max)
				{
					maxStage[row.AltarID] = row.Stage;
				}
			}

			_byStage = byStage;
			_maxStage = maxStage;
			_byRoom = byRoom;
		}
	}
}
