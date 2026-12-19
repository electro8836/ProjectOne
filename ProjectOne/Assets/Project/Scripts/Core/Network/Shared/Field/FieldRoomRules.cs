using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 층 · 격자 방 · 방 게이지 · 최초 클리어 규칙 (월드진행 설계 3·4장). 클라 로컬 진행과 서버 정산이 같은 규칙을 쓴다.
	//
	//   연결   : 격자에서 이웃이고 서로 마주 보는 문 비트가 모두 켜져 있을 때만 이어진다.
	//   상태   : 잠김 → 열림(연결된 방 하나가 클리어) → 클리어(수호자 조우 승리). 층에 처음 들어가면 시작 방만 열려 있다.
	//   공략   : 클리어 전 방은 공략 처치 수(FieldRoom.ClearKillCount)를 채워야 클리어할 수 있다. 방에 다시 들어오거나 지면 0 부터다.
	//   게이지 : 클리어한 방(사냥)에서만 쌓는다. 방마다 저장하고 한 바퀴마다 바인딩 보상.
	//   입장   : 처음 가는 방은 지금 방과 문으로 이어진 방이어야 한다. 방문한 방은 어디서든 순간이동으로 간다.
	//            클리어한 방에 들어가면 마지막 사냥터로 기록한다. 입장 검사는 클라만 한다 — 서버는 정산에 실린 방문만 반영한다(ApplyVisit).
	//   제단 방: 잠김 · 열림만 있다. 처음 들어가면 제단 발견(FieldAltarRules), 층 진행도에서 뺀다.
	public static class FieldRoomRules
	{
		public const int DoorNorth = 1;
		public const int DoorEast = 2;
		public const int DoorSouth = 4;
		public const int DoorWest = 8;

		// 사냥 중 사망 — 그 방 게이지에서 깎는 몫(%)
		public const int DeathPenaltyPercent = 20;

		private static readonly int[] _doors = { DoorNorth, DoorEast, DoorSouth, DoorWest };
		private static readonly int[] _dx = { 0, 1, 0, -1 };
		private static readonly int[] _dy = { 1, 0, -1, 0 };

		private static Dictionary<long, Table_FieldRoom.Row> _byCoord;
		private static Dictionary<int, Table_FieldRoom.Row> _startByField;
		private static Dictionary<int, Table_FieldRoom.Row> _finalByField;

		// ── 격자 ──────────────────────────────────────────────────────

		public static Table_FieldRoom.Row FindRoom(int fieldId, int x, int y)
		{
			ensureIndex();
			Table_FieldRoom.Row row;
			return _byCoord.TryGetValue(key(fieldId, x, y), out row) ? row : null;
		}

		public static Table_FieldRoom.Row FindStartRoom(int fieldId)
		{
			ensureIndex();
			Table_FieldRoom.Row row;
			return _startByField.TryGetValue(fieldId, out row) ? row : null;
		}

		public static Table_FieldRoom.Row FindFinalRoom(int fieldId)
		{
			ensureIndex();
			Table_FieldRoom.Row row;
			return _finalByField.TryGetValue(fieldId, out row) ? row : null;
		}

		// 그 방향 문으로 이어진 방. 문이 없거나 맞은편 문이 없으면 null.
		public static Table_FieldRoom.Row GetNeighbor(Table_FieldRoom.Row room, int door)
		{
			if (room == null || (room.Doors & door) == 0)
			{
				return null;
			}

			int dir = dirIndex(door);
			if (dir < 0)
			{
				return null;
			}

			Table_FieldRoom.Row other = FindRoom(room.FieldID, room.X + _dx[dir], room.Y + _dy[dir]);
			if (other == null || (other.Doors & Opposite(door)) == 0)
			{
				return null;
			}

			return other;
		}

		public static bool IsConnected(Table_FieldRoom.Row a, Table_FieldRoom.Row b)
		{
			if (a == null || b == null)
			{
				return false;
			}

			for (int i = 0; i < _doors.Length; i++)
			{
				if (GetNeighbor(a, _doors[i]) == b)
				{
					return true;
				}
			}

			return false;
		}

		// 공략 · 클리어가 있는 방인가 — 제단 방은 전투로 클리어하지 않는다.
		public static bool HasClear(Table_FieldRoom.Row room)
		{
			return room != null && room.RoomType != FieldRoomType.Altar;
		}

		public static int Opposite(int door)
		{
			if (door == DoorNorth)
			{
				return DoorSouth;
			}

			if (door == DoorSouth)
			{
				return DoorNorth;
			}

			if (door == DoorEast)
			{
				return DoorWest;
			}

			if (door == DoorWest)
			{
				return DoorEast;
			}

			return 0;
		}

		// 같은 월드에서 Order 가 다음인 층. 없으면 null.
		public static Table_Field.Row FindNextField(Table_Field.Row field)
		{
			if (field == null)
			{
				return null;
			}

			Dictionary<int, Table_Field.Row>.Enumerator e = Table_Field.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_Field.Row row = e.Current.Value;
				if (row.WorldID == field.WorldID && row.Order == field.Order + 1)
				{
					return row;
				}
			}

			return null;
		}

		// 월드의 첫 층(Order 가 가장 작은 층) 또는 마지막 층(가장 큰 층). 층이 없는 월드면 null.
		public static Table_Field.Row FindEdgeField(int worldId, bool last)
		{
			Table_Field.Row found = null;
			Dictionary<int, Table_Field.Row>.Enumerator e = Table_Field.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_Field.Row row = e.Current.Value;
				if (row.WorldID != worldId)
				{
					continue;
				}

				if (found == null || (last == true && row.Order > found.Order) || (last == false && row.Order < found.Order))
				{
					found = row;
				}
			}

			return found;
		}

		// 층 보스 재도전 — 첫 처치한 보스 방에서 갱신일마다 1회. [도전] 을 누를 때 횟수를 쓴다 (월드진행 설계 5.4).
		public static bool CanRetryBoss(FieldSessionDto dto, Table_FieldRoom.Row room, int resetDay)
		{
			if (room == null || room.RetryRewardGroupID <= 0 || GetState(dto, room.ID) != FieldRoomState.Cleared)
			{
				return false;
			}

			FieldBossRetryDto retry = findBossRetry(dto, room.ID);
			return retry == null || retry.resetDay != resetDay;
		}

		// 층 보스 재도전 승리로 인정하는 최소 전투 시간
		public const int MinBossRetrySeconds = 10;

		// 재도전 시작 거절(오늘 이미 썼거나 재도전할 수 없는 방) 오류 문구 — 클라가 이 문구로 기기에도 사용을 기록한다
		public const string BossRetryUnavailableError = "boss retry not available";

		// 재도전을 시작한다 — 그날의 횟수를 쓴다. 쓸 수 없으면 false.
		public static bool TryStartBossRetry(FieldSessionDto dto, Table_FieldRoom.Row room, int resetDay, long nowUnixMs)
		{
			if (CanRetryBoss(dto, room, resetDay) == false)
			{
				return false;
			}

			FieldBossRetryDto retry = findBossRetry(dto, room.ID);
			if (retry == null)
			{
				retry = new FieldBossRetryDto();
				retry.roomId = room.ID;
				dto.bossRetries.Add(retry);
			}

			retry.resetDay = resetDay;
			retry.startUnixMs = nowUnixMs;
			retry.rewarded = false;
			return true;
		}

		// 시작한 재도전의 승리 — 보상을 한 번만 받게 표시한다. 자정을 넘겨 이긴 판도 받는다(시작한 날의 다음 날까지).
		// 시작하고 최소 전투 시간이 지나지 않은 승리는 받지 않는다.
		public static bool TryClaimBossRetry(FieldSessionDto dto, Table_FieldRoom.Row room, int resetDay, long nowUnixMs)
		{
			FieldBossRetryDto retry = (room != null) ? findBossRetry(dto, room.ID) : null;
			if (retry == null || retry.rewarded == true || resetDay - retry.resetDay < 0 || resetDay - retry.resetDay > 1)
			{
				return false;
			}

			if (nowUnixMs - retry.startUnixMs < MinBossRetrySeconds * 1000L)
			{
				return false;
			}

			retry.rewarded = true;
			return true;
		}

		private static FieldBossRetryDto findBossRetry(FieldSessionDto dto, int roomId)
		{
			for (int i = 0; i < dto.bossRetries.Count; i++)
			{
				if (dto.bossRetries[i].roomId == roomId)
				{
					return dto.bossRetries[i];
				}
			}

			return null;
		}

		// 월드 완료 — 마지막 층의 최종 방(층 보스)을 클리어했다. 월드보스가 열리는 조건이다(월드진행 설계 6장).
		public static bool IsWorldCleared(FieldSessionDto dto, int worldId)
		{
			Table_Field.Row lastField = FindEdgeField(worldId, true);
			Table_FieldRoom.Row final = (lastField != null) ? FindFinalRoom(lastField.ID) : null;
			return final != null && GetState(dto, final.ID) == FieldRoomState.Cleared;
		}

		// 월드를 연다 — 첫 층 시작 방을 연다. 새로 열었으면 그 방, 이미 열렸거나 층이 없으면 null.
		public static FieldRoomDto OpenWorld(FieldSessionDto dto, int worldId)
		{
			Table_Field.Row first = FindEdgeField(worldId, false);
			return (first != null) ? openRoom(dto, FindStartRoom(first.ID)) : null;
		}

		// ── 진행 상태 ─────────────────────────────────────────────────

		// 월드 1의 첫 층은 처음부터 시작 방이 열려 있다.
		// 앞 층의 최종 방을 이미 클리어했으면 다음 층 시작 방을 연다 — 그 층이 생기기 전에 앞 층을 깬 진행도 따라온다.
		// 월드보스를 이미 첫 처치했으면 다음 월드를 연다 — 그 월드의 층이 생기기 전에 잡은 진행도 따라온다.
		// 제단 방은 이웃 방이 이미 클리어돼 있으면 연다 — 그 방이 생기기 전에 이웃을 클리어한 진행도 따라온다.
		public static void EnsureDefaults(FieldSessionDto dto)
		{
			Dictionary<int, Table_Field.Row>.Enumerator e = Table_Field.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_Field.Row row = e.Current.Value;
				if (row.WorldID == 1 && row.Order == 1)
				{
					openRoom(dto, FindStartRoom(row.ID));
				}

				Table_FieldRoom.Row final = FindFinalRoom(row.ID);
				Table_Field.Row next = FindNextField(row);
				if (final != null && next != null && GetState(dto, final.ID) == FieldRoomState.Cleared)
				{
					openRoom(dto, FindStartRoom(next.ID));
				}
			}

			for (int i = 0; i < dto.worldBosses.Count; i++)
			{
				Table_WorldBoss.Row boss = Table_WorldBoss.Get(dto.worldBosses[i].bossId);
				if (boss != null && dto.worldBosses[i].firstKilled == true)
				{
					OpenWorld(dto, boss.WorldID + 1);
				}
			}

			Dictionary<int, Table_FieldRoom.Row>.Enumerator rooms = Table_FieldRoom.All().GetEnumerator();
			while (rooms.MoveNext() == true)
			{
				Table_FieldRoom.Row room = rooms.Current.Value;
				if (HasClear(room) == true || GetState(dto, room.ID) != FieldRoomState.Locked)
				{
					continue;
				}

				for (int i = 0; i < _doors.Length; i++)
				{
					Table_FieldRoom.Row neighbor = GetNeighbor(room, _doors[i]);
					if (neighbor != null && GetState(dto, neighbor.ID) == FieldRoomState.Cleared)
					{
						openRoom(dto, room);
						break;
					}
				}
			}
		}

		public static FieldRoomDto GetRoom(FieldSessionDto dto, int roomId, bool create)
		{
			for (int i = 0; i < dto.rooms.Count; i++)
			{
				if (dto.rooms[i].roomId == roomId)
				{
					return dto.rooms[i];
				}
			}

			if (create == false)
			{
				return null;
			}

			FieldRoomDto room = new FieldRoomDto();
			room.roomId = roomId;
			dto.rooms.Add(room);
			return room;
		}

		public static FieldRoomState GetState(FieldSessionDto dto, int roomId)
		{
			FieldRoomDto room = GetRoom(dto, roomId, false);
			return (room != null) ? room.state : FieldRoomState.Locked;
		}

		public static bool IsVisited(FieldSessionDto dto, int roomId)
		{
			FieldRoomDto room = GetRoom(dto, roomId, false);
			return room != null && room.visited == true;
		}

		public static int GetGauge(FieldSessionDto dto, int roomId)
		{
			FieldRoomDto room = GetRoom(dto, roomId, false);
			return (room != null) ? room.gauge : 0;
		}

		// 층이 열렸는가 — 시작 방이 열려 있으면 열린 층이다.
		public static bool IsFloorOpen(FieldSessionDto dto, int fieldId)
		{
			Table_FieldRoom.Row start = FindStartRoom(fieldId);
			return start != null && GetState(dto, start.ID) != FieldRoomState.Locked;
		}

		// 그 층에서 마지막으로 있던 방. 없거나 테이블에서 지워진 방이면 시작 방.
		public static int GetCurrentRoomId(FieldSessionDto dto, int fieldId)
		{
			for (int i = 0; i < dto.floors.Count; i++)
			{
				if (dto.floors[i].fieldId == fieldId && dto.floors[i].roomId != 0 && Table_FieldRoom.Get(dto.floors[i].roomId) != null)
				{
					return dto.floors[i].roomId;
				}
			}

			Table_FieldRoom.Row start = FindStartRoom(fieldId);
			return (start != null) ? start.ID : 0;
		}

		// 마지막 사냥터. 없거나 클리어한 방이 아니면 0.
		public static int GetHuntRoomId(FieldSessionDto dto)
		{
			return (dto.huntRoomId > 0 && GetState(dto, dto.huntRoomId) == FieldRoomState.Cleared) ? dto.huntRoomId : 0;
		}

		// 방 입장(클라) — 잠긴 방이면 false. 처음 가는 방은 지금 방과 문으로 이어져 있어야 한다.
		// 클리어 전 방은 공략을 처음부터 한다(서버는 공략 처치 수를 되돌리지 않고 다 채웠는지만 본다).
		public static bool TryEnter(FieldSessionDto dto, Table_FieldRoom.Row room)
		{
			if (room == null || GetState(dto, room.ID) == FieldRoomState.Locked)
			{
				return false;
			}

			FieldRoomDto state = GetRoom(dto, room.ID, true);
			if (state.visited == false && room.RoomType != FieldRoomType.Start)
			{
				Table_FieldRoom.Row current = Table_FieldRoom.Get(GetCurrentRoomId(dto, room.FieldID));
				if (current != room && IsConnected(current, room) == false)
				{
					return false;
				}
			}

			if (state.state == FieldRoomState.Open)
			{
				state.clearKills = 0;
			}

			return ApplyVisit(dto, room);
		}

		// 방문 반영 — 방문 기록 · 층의 마지막 방 · 마지막 사냥터(클리어한 방, 제단 방 제외) · 제단 발견. 잠긴 방이면 false.
		// 서버는 정산에 실려 온 방문을 들어간 순서대로 여기에 넣는다.
		public static bool ApplyVisit(FieldSessionDto dto, Table_FieldRoom.Row room)
		{
			if (room == null || GetState(dto, room.ID) == FieldRoomState.Locked)
			{
				return false;
			}

			FieldRoomDto state = GetRoom(dto, room.ID, true);
			state.visited = true;
			setCurrentRoom(dto, room.FieldID, room.ID);
			if (state.state == FieldRoomState.Cleared && HasClear(room) == true)
			{
				dto.huntRoomId = room.ID;
			}

			if (room.RoomType == FieldRoomType.Altar)
			{
				FieldAltarRules.Discover(dto, room);
			}

			return true;
		}

		// ── 게이지 ────────────────────────────────────────────────────

		// 처치 1회의 게이지. 보스·기타 유형은 0 이다.
		public static int GaugeFor(Table_FieldRoom.Row room, MonsterType monsterType)
		{
			if (room == null)
			{
				return 0;
			}

			if (monsterType == MonsterType.Normal)
			{
				return room.NormalGauge;
			}

			if (monsterType == MonsterType.Elite)
			{
				return room.EliteGauge;
			}

			return 0;
		}

		// 처치 1회를 방에 쌓는다. 잠긴 방이면 false. points 는 GaugeFor 값이고, 0 이면(보스 등) 아무것도 쌓지 않는다.
		//   클리어 전 : 공략 처치 수를 1 올린다(공략 처치 수에서 멈춘다). 게이지는 쌓지 않는다.
		//   클리어 후 : 게이지를 쌓는다.
		public static bool AddGauge(FieldSessionDto dto, Table_FieldRoom.Row room, int points)
		{
			if (room == null)
			{
				return false;
			}

			FieldRoomDto state = GetRoom(dto, room.ID, false);
			if (state == null || state.state == FieldRoomState.Locked)
			{
				return false;
			}

			if (points <= 0)
			{
				return true;
			}

			if (state.state == FieldRoomState.Open)
			{
				if (state.clearKills < room.ClearKillCount)
				{
					state.clearKills++;
				}

				return true;
			}

			state.gauge += points;
			return true;
		}

		public static int GetClearKills(FieldSessionDto dto, int roomId)
		{
			FieldRoomDto room = GetRoom(dto, roomId, false);
			return (room != null) ? room.clearKills : 0;
		}

		// 공략 처치 수를 다 채웠는가 — 수호자 조우를 시작할 수 있다.
		public static bool IsClearKillsDone(FieldSessionDto dto, Table_FieldRoom.Row room)
		{
			return room != null && GetClearKills(dto, room.ID) >= room.ClearKillCount;
		}

		public static bool IsGaugeFull(FieldSessionDto dto, Table_FieldRoom.Row room)
		{
			return room != null && room.GaugeMax > 0 && GetGauge(dto, room.ID) >= room.GaugeMax;
		}

		// 클리어한 방의 게이지 한 바퀴를 바인딩 보상 1회로 바꾼다.
		public static bool TryClaimBound(FieldSessionDto dto, Table_FieldRoom.Row room)
		{
			if (room == null || GetState(dto, room.ID) != FieldRoomState.Cleared || IsGaugeFull(dto, room) == false)
			{
				return false;
			}

			GetRoom(dto, room.ID, false).gauge -= room.GaugeMax;
			return true;
		}

		// 수호자 조우 승리 — 공략 처치 수를 채운 열린 방만. 연결된 잠긴 방을 열고, 최종 방이면 다음 층 시작 방을 연다.
		// 그 방에서 사냥이 이어지므로 마지막 사냥터가 된다. changed 에 상태가 바뀐 방을 담는다.
		public static bool TryClear(FieldSessionDto dto, Table_FieldRoom.Row room, List<FieldRoomDto> changed)
		{
			if (room == null || GetState(dto, room.ID) != FieldRoomState.Open || IsClearKillsDone(dto, room) == false)
			{
				return false;
			}

			FieldRoomDto state = GetRoom(dto, room.ID, false);
			state.state = FieldRoomState.Cleared;
			state.gauge = 0;
			state.clearKills = 0;
			dto.huntRoomId = room.ID;
			addChanged(changed, state);

			for (int i = 0; i < _doors.Length; i++)
			{
				addChanged(changed, openRoom(dto, GetNeighbor(room, _doors[i])));
			}

			if (room.RoomType == FieldRoomType.Final)
			{
				Table_Field.Row next = FindNextField(Table_Field.Get(room.FieldID));
				if (next != null)
				{
					addChanged(changed, openRoom(dto, FindStartRoom(next.ID)));
				}
			}

			return true;
		}

		// ── 층 완주 ───────────────────────────────────────────────────

		// 층 진행도 — 클리어한 방 수 / 층의 방 수. 제단 방은 셈에서 뺀다(클리어가 없는 방).
		public static void GetFloorProgress(FieldSessionDto dto, int fieldId, out int cleared, out int total)
		{
			cleared = 0;
			total = 0;
			Dictionary<int, Table_FieldRoom.Row>.Enumerator e = Table_FieldRoom.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_FieldRoom.Row row = e.Current.Value;
				if (row.FieldID != fieldId || HasClear(row) == false)
				{
					continue;
				}

				total++;
				if (GetState(dto, row.ID) == FieldRoomState.Cleared)
				{
					cleared++;
				}
			}
		}

		public static bool IsFloorRewarded(FieldSessionDto dto, int fieldId)
		{
			FieldFloorDto floor = GetFloor(dto, fieldId, false);
			return floor != null && floor.rewarded == true;
		}

		// 모든 방을 클리어했고 아직 받지 않았으면 완주 보상 1회를 기록한다.
		public static bool TryClaimFloorReward(FieldSessionDto dto, int fieldId)
		{
			if (IsFloorRewarded(dto, fieldId) == true)
			{
				return false;
			}

			GetFloorProgress(dto, fieldId, out int cleared, out int total);
			if (total <= 0 || cleared < total)
			{
				return false;
			}

			GetFloor(dto, fieldId, true).rewarded = true;
			return true;
		}

		// 실패 — 클리어 전 방(공략 · 수호자 · 층 보스 패배)이면 공략을 처음부터 하고, 클리어한 방(사냥 중 사망)이면 게이지 일부를 깎는다.
		// 서버는 사냥 중 사망만 정산에 실려 받는다. 공략을 처음부터 하는 것은 클라만 한다.
		public static FieldRoomDto ApplyFail(FieldSessionDto dto, Table_FieldRoom.Row room)
		{
			if (room == null)
			{
				return null;
			}

			FieldRoomDto state = GetRoom(dto, room.ID, false);
			if (state == null || state.state == FieldRoomState.Locked)
			{
				return null;
			}

			if (state.state == FieldRoomState.Open)
			{
				state.clearKills = 0;
			}
			else
			{
				state.gauge -= room.GaugeMax * DeathPenaltyPercent / 100;
				if (state.gauge < 0)
				{
					state.gauge = 0;
				}
			}

			return state;
		}

		// ── 내부 ──────────────────────────────────────────────────────

		// 잠긴 방을 연다. 새로 열었으면 그 방, 아니면 null.
		private static FieldRoomDto openRoom(FieldSessionDto dto, Table_FieldRoom.Row room)
		{
			if (room == null)
			{
				return null;
			}

			FieldRoomDto state = GetRoom(dto, room.ID, true);
			if (state.state != FieldRoomState.Locked)
			{
				return null;
			}

			state.state = FieldRoomState.Open;
			return state;
		}

		private static void addChanged(List<FieldRoomDto> changed, FieldRoomDto room)
		{
			if (changed != null && room != null && changed.Contains(room) == false)
			{
				changed.Add(room);
			}
		}

		private static void setCurrentRoom(FieldSessionDto dto, int fieldId, int roomId)
		{
			GetFloor(dto, fieldId, true).roomId = roomId;
		}

		public static FieldFloorDto GetFloor(FieldSessionDto dto, int fieldId, bool create)
		{
			for (int i = 0; i < dto.floors.Count; i++)
			{
				if (dto.floors[i].fieldId == fieldId)
				{
					return dto.floors[i];
				}
			}

			if (create == false)
			{
				return null;
			}

			FieldFloorDto floor = new FieldFloorDto();
			floor.fieldId = fieldId;
			dto.floors.Add(floor);
			return floor;
		}

		private static int dirIndex(int door)
		{
			for (int i = 0; i < _doors.Length; i++)
			{
				if (_doors[i] == door)
				{
					return i;
				}
			}

			return -1;
		}

		private static long key(int fieldId, int x, int y)
		{
			return ((long)fieldId << 32) | ((long)(x & 0xFFFF) << 16) | (long)(y & 0xFFFF);
		}

		private static void ensureIndex()
		{
			if (_byCoord != null)
			{
				return;
			}

			Dictionary<long, Table_FieldRoom.Row> byCoord = new Dictionary<long, Table_FieldRoom.Row>();
			Dictionary<int, Table_FieldRoom.Row> starts = new Dictionary<int, Table_FieldRoom.Row>();
			Dictionary<int, Table_FieldRoom.Row> finals = new Dictionary<int, Table_FieldRoom.Row>();
			Dictionary<int, Table_FieldRoom.Row>.Enumerator e = Table_FieldRoom.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_FieldRoom.Row row = e.Current.Value;
				byCoord[key(row.FieldID, row.X, row.Y)] = row;
				if (row.RoomType == FieldRoomType.Start)
				{
					starts[row.FieldID] = row;
				}
				else if (row.RoomType == FieldRoomType.Final)
				{
					finals[row.FieldID] = row;
				}
			}

			_startByField = starts;
			_finalByField = finals;
			_byCoord = byCoord;
		}
	}
}
