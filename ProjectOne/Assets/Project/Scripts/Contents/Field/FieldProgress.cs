using System.Collections.Generic;
using UnityEngine;
using EDT;
using ProjectOne.Event;
using ProjectOne.Network;
using ProjectOne.Shared;

namespace ProjectOne.Field
{
	// 층 · 방 진행과 방 게이지를 한곳에서 소유한다 (월드진행 설계 3·4장).
	//
	// 규칙은 공유 FieldRoomRules 가 정한다. 로그인 상태면 서버 USER_FIELD 의 진행을 받아 들고,
	// 아니면 기기(PlayerPrefs)에 저장한다.
	//
	// 게이지·상자·입장·실패는 여기서 먼저 반영한다(화면 반응). 로그인 상태에서 저장되는 값을 정하는 것은 서버다 —
	// 응답이 오면 서버의 방 상태로 맞춘다. 방 입장은 따로 요청하지 않고 쌓아 두었다가 정산에 싣는다(PeekVisits).
	public static class FieldProgress
	{
		private const string LocalKey = "FieldRoomProgress";

		private static FieldSessionDto _state;

		// 서버에 아직 보내지 않은 방문 — 들어간 순서대로. 같은 방에 다시 들어가면 앞 기록을 지우고 뒤에 붙인다.
		// 번호(seq)는 보낸 뒤 응답으로 지울 범위를 가린다 — 보내는 사이 새로 들어간 방은 남는다.
		private static readonly List<int> _visitRooms = new List<int>();
		private static readonly List<int> _visitSeqs = new List<int>();
		private static int _lastVisitSeq;

		// 로그인 상태에서 서버 진행을 받는다 — 로그인 직후와 필드 세션 교체 응답마다.
		public static void Load(FieldSessionDto server)
		{
			FieldSessionDto state = new FieldSessionDto();
			if (server != null)
			{
				if (server.rooms != null)
				{
					state.rooms.AddRange(server.rooms);
				}

				if (server.floors != null)
				{
					state.floors.AddRange(server.floors);
				}

				if (server.altars != null)
				{
					state.altars.AddRange(server.altars);
				}

				if (server.worldBosses != null)
				{
					state.worldBosses.AddRange(server.worldBosses);
				}

				if (server.bossRetries != null)
				{
					state.bossRetries.AddRange(server.bossRetries);
				}

				state.huntRoomId = server.huntRoomId;
				state.offlineSeconds = server.offlineSeconds;
			}

			FieldRoomRules.EnsureDefaults(state);
			_state = state;
			EventManager.Instance.Publish(new FieldProgressChangedEvent());
		}

		public static bool IsOpen(Table_Field.Row field)
		{
			return field != null && FieldRoomRules.IsFloorOpen(getState(), field.ID);
		}

		// 오늘 그 방의 변이 (클리어 여부와 무관 — 표시용). 변이 방이 아니면 null.
		public static RoomMutation GetMutation(Table_FieldRoom.Row room)
		{
			return RoomMutationRules.Get(ProjectOne.Utils.DailyReset.GetResetDay(), room);
		}

		// 오늘 그 방에 실제로 걸리는 변이 — 클리어한 변이 방일 때만. 아니면 null.
		public static RoomMutation GetActiveMutation(Table_FieldRoom.Row room)
		{
			return RoomMutationRules.GetActive(getState(), ProjectOne.Utils.DailyReset.GetResetDay(), room);
		}

		public static FieldRoomState GetState(int roomId)
		{
			return FieldRoomRules.GetState(getState(), roomId);
		}

		public static bool IsVisited(int roomId)
		{
			return FieldRoomRules.IsVisited(getState(), roomId);
		}

		public static int GetGauge(int roomId)
		{
			return FieldRoomRules.GetGauge(getState(), roomId);
		}

		public static bool IsGaugeFull(Table_FieldRoom.Row room)
		{
			return FieldRoomRules.IsGaugeFull(getState(), room);
		}

		// 지금 공략의 처치 수 (클리어 전 방)
		public static int GetClearKills(int roomId)
		{
			return FieldRoomRules.GetClearKills(getState(), roomId);
		}

		// 공략 처치 수를 다 채웠는가
		public static bool IsClearKillsDone(Table_FieldRoom.Row room)
		{
			return FieldRoomRules.IsClearKillsDone(getState(), room);
		}

		// 마지막 사냥터. 없으면 0.
		public static int GetHuntRoomId()
		{
			return FieldRoomRules.GetHuntRoomId(getState());
		}

		// 층에 들어갈 방 — 마지막으로 있던 방. 잠겼으면 시작 방.
		public static int GetCurrentRoomId(int fieldId)
		{
			FieldSessionDto state = getState();
			int roomId = FieldRoomRules.GetCurrentRoomId(state, fieldId);
			if (FieldRoomRules.GetState(state, roomId) == FieldRoomState.Locked)
			{
				Table_FieldRoom.Row start = FieldRoomRules.FindStartRoom(fieldId);
				return (start != null) ? start.ID : 0;
			}

			return roomId;
		}

		// 방 입장 — 방문 기록과 층의 마지막 방. 들어갈 수 없으면 false. 로그인 상태면 다음 정산에 실을 방문으로 남긴다.
		public static bool Enter(Table_FieldRoom.Row room)
		{
			if (FieldRoomRules.TryEnter(getState(), room) == false)
			{
				return false;
			}

			recordVisit(room.ID);
			saveLocal();
			EventManager.Instance.Publish(new FieldProgressChangedEvent());
			return true;
		}

		// 처치 1회 — 클리어 전 방은 공략 처치 수, 클리어한 방은 게이지. 로그인 상태에서는 화면용 예측값이다.
		public static void AddGauge(Table_FieldRoom.Row room, int points)
		{
			if (points <= 0 || FieldRoomRules.AddGauge(getState(), room, points) == false)
			{
				return;
			}

			saveLocal();
			EventManager.Instance.Publish(new FieldProgressChangedEvent());
		}

		// 서버가 돌려준 방 상태로 맞춘다 — 미정산 처치의 게이지까지 쌓은 응답(클리어 · 월드보스 정산)에만 쓴다.
		public static void SetRoom(FieldRoomDto room)
		{
			if (room == null)
			{
				return;
			}

			// 방문은 정산 때 서버에 가므로 서버 기록이 늦을 수 있다 — 방문 표시는 지우지 않는다.
			FieldRoomDto local = FieldRoomRules.GetRoom(getState(), room.roomId, true);
			local.state = room.state;
			local.visited = local.visited == true || room.visited == true;
			local.gauge = room.gauge;
			local.clearKills = room.clearKills;
			EventManager.Instance.Publish(new FieldProgressChangedEvent());
		}

		// 받지 않은 오프라인 보상 — 서버와 같은 규칙으로 계산한 미리보기. 없으면 false (오프라인보상 설계 3장).
		public static bool TryGetOfflineReward(out OfflineReward reward)
		{
			return OfflineRules.TryCalc(getState(), out reward);
		}

		// 오프라인 보상을 받았다 — 받지 않은 시간을 비우고, 서버가 쓴 처치 수만큼 그 방 게이지에 같은 계산을 한다.
		// 서버 게이지로 덮지 않는 이유: 아직 정산되지 않은 처치의 게이지가 클라에만 쌓여 있다.
		public static void ApplyOfflineClaim(int roomId, int kills)
		{
			FieldSessionDto state = getState();
			state.offlineSeconds = 0;

			Table_FieldRoom.Row room = Table_FieldRoom.Get(roomId);
			if (room != null && kills > 0)
			{
				OfflineRules.CalcBound(state, room, kills, out _, out int gaugeAfter);
				FieldRoomRules.GetRoom(state, room.ID, true).gauge = gaugeAfter;
			}

			EventManager.Instance.Publish(new FieldProgressChangedEvent());
		}

		// 마지막 사냥터 — 서버가 클리어를 받아들인 방. 서버도 같은 클리어 처리에서 남긴다.
		public static void SetHuntRoom(int roomId)
		{
			getState().huntRoomId = roomId;
		}

		// 바인딩 보상 1회만큼 게이지를 쓴다. 로그인 상태에서는 서버가 처치를 정산할 때 같은 계산을 한다.
		public static bool TryClaimBound(Table_FieldRoom.Row room)
		{
			if (FieldRoomRules.TryClaimBound(getState(), room) == false)
			{
				return false;
			}

			saveLocal();
			EventManager.Instance.Publish(new FieldProgressChangedEvent());
			return true;
		}

		// 오늘 그 층 보스를 다시 잡을 수 있는가 (월드진행 설계 5.4)
		public static bool CanRetryBoss(Table_FieldRoom.Row room)
		{
			return FieldRoomRules.CanRetryBoss(getState(), room, ProjectOne.Utils.DailyReset.GetResetDay());
		}

		// 재도전을 시작한다(그날의 횟수를 쓴다) — 로그인 상태면 서버가 받아들인 갱신일로, 아니면 오늘로.
		public static bool StartBossRetry(Table_FieldRoom.Row room, int resetDay)
		{
			if (FieldRoomRules.TryStartBossRetry(getState(), room, resetDay, System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) == false)
			{
				return false;
			}

			saveLocal();
			EventManager.Instance.Publish(new FieldProgressChangedEvent());
			return true;
		}

		// 시작한 재도전의 보상을 받았다고 표시한다. 받을 수 없으면 false.
		public static bool ClaimBossRetry(Table_FieldRoom.Row room)
		{
			if (FieldRoomRules.TryClaimBossRetry(getState(), room, ProjectOne.Utils.DailyReset.GetResetDay(), System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) == false)
			{
				return false;
			}

			saveLocal();
			return true;
		}

		// 로그인하지 않은 상태의 최초 클리어.
		public static bool TryClearLocal(Table_FieldRoom.Row room)
		{
			if (FieldRoomRules.TryClear(getState(), room, null) == false)
			{
				return false;
			}

			saveLocal();
			EventManager.Instance.Publish(new FieldProgressChangedEvent());
			return true;
		}

		// 패배·사망 — 로그인 상태에서도 먼저 반영하고 서버 응답으로 맞춘다.
		public static void ApplyFail(Table_FieldRoom.Row room)
		{
			if (FieldRoomRules.ApplyFail(getState(), room) == null)
			{
				return;
			}

			saveLocal();
			EventManager.Instance.Publish(new FieldProgressChangedEvent());
		}

		// 층 진행도 — 클리어한 방 수 / 층의 방 수.
		public static void GetFloorProgress(int fieldId, out int cleared, out int total)
		{
			FieldRoomRules.GetFloorProgress(getState(), fieldId, out cleared, out total);
		}

		public static bool IsFloorRewarded(int fieldId)
		{
			return FieldRoomRules.IsFloorRewarded(getState(), fieldId);
		}

		// 층 완주 보상 수령 기록. 로그인 상태에서는 서버 지급이 성공한 뒤에 부른다.
		public static bool TryClaimFloorReward(int fieldId)
		{
			if (FieldRoomRules.TryClaimFloorReward(getState(), fieldId) == false)
			{
				return false;
			}

			saveLocal();
			EventManager.Instance.Publish(new FieldProgressChangedEvent());
			return true;
		}

		// ── 제단 (설계 10장) ──────────────────────────────────────────

		public static bool IsAltarDiscovered(int altarId)
		{
			return FieldAltarRules.IsDiscovered(getState(), altarId);
		}

		// 열린 최고 단계. 발견 전이면 0.
		public static int GetAltarOpenStage(int altarId)
		{
			return FieldAltarRules.GetOpenStage(getState(), altarId);
		}

		public static bool CanStartAltar(Table_FieldAltar.Row altar, int stage)
		{
			return FieldAltarRules.CanStart(getState(), altar, stage);
		}

		// 서버가 돌려준 제단 상태로 맞춘다.
		public static void SetAltar(FieldAltarDto altar)
		{
			if (altar == null)
			{
				return;
			}

			FieldAltarDto local = FieldAltarRules.GetAltar(getState(), altar.altarId);
			if (local == null)
			{
				local = new FieldAltarDto();
				local.altarId = altar.altarId;
				getState().altars.Add(local);
			}

			local.openStage = altar.openStage;
			EventManager.Instance.Publish(new FieldProgressChangedEvent());
		}

		// 로그인하지 않은 상태의 단계 성공 — 처음 깬 단계면 다음 단계를 연다. 새로 열었으면 true.
		public static bool OpenNextAltarLocal(Table_FieldAltar.Row altar, int stage)
		{
			if (FieldAltarRules.OpenNext(getState(), altar, stage) == false)
			{
				return false;
			}

			saveLocal();
			EventManager.Instance.Publish(new FieldProgressChangedEvent());
			return true;
		}

		// 지금 서 있는 필드. 던전이거나 타이틀이면 0 이다.
		public static int GetCurrentFieldId()
		{
			if (FieldDirector.HasInstance == false)
			{
				return 0;
			}

			return FieldDirector.Instance.CurrentFieldId;
		}

		// 화면에 처음 띄울 월드 — 지금 필드가 속한 월드, 밖이면 첫 월드.
		public static int GetCurrentWorldId()
		{
			Table_Field.Row field = Table_Field.Get(GetCurrentFieldId());
			return (field != null) ? field.WorldID : 1;
		}

		// 한 월드의 필드를 Order 순으로 담는다.
		// Table_Field.All() 은 Dictionary 라 순서를 보장하지 않는다 — 정렬하지 않으면 칸 위치가 매번 흔들린다.
		public static void CollectFields(int worldId, List<Table_Field.Row> buffer)
		{
			buffer.Clear();

			Dictionary<int, Table_Field.Row> all = Table_Field.All();
			Dictionary<int, Table_Field.Row>.Enumerator e = all.GetEnumerator();
			while (e.MoveNext() == true)
			{
				if (e.Current.Value.WorldID == worldId)
				{
					buffer.Add(e.Current.Value);
				}
			}

			buffer.Sort(compareOrder);
		}

		// 월드가 열렸는가 — 첫 층이 열렸으면 열린 월드다. 층이 없는 월드는 닫혀 있다.
		public static bool IsWorldOpen(int worldId)
		{
			List<Table_Field.Row> fields = new List<Table_Field.Row>();
			CollectFields(worldId, fields);
			return fields.Count > 0 && IsOpen(fields[0]) == true;
		}

		// 월드 완료 — 마지막 층의 최종 방(층 보스)을 클리어했다. 월드보스가 열리는 조건이다(설계 6장).
		public static bool IsWorldCleared(int worldId)
		{
			return FieldRoomRules.IsWorldCleared(getState(), worldId);
		}

		// ── 월드보스 ──────────────────────────────────────────────────

		// 오늘 그 보스의 무료 입장이 남았는가. 기록이 없으면 남아 있다.
		public static bool IsWorldBossFree(int bossId)
		{
			return WorldBossRules.IsFreeAvailable(getState(), bossId, ResetDay.FromUtc(System.DateTime.UtcNow));
		}

		public static bool IsWorldBossFirstKilled(int bossId)
		{
			WorldBossDto boss = WorldBossRules.GetBoss(getState(), bossId, false);
			return boss != null && boss.firstKilled == true;
		}

		// 서버가 돌려준 월드보스 기록으로 맞춘다.
		public static void SetWorldBoss(WorldBossDto boss)
		{
			if (boss == null)
			{
				return;
			}

			WorldBossDto local = WorldBossRules.GetBoss(getState(), boss.bossId, true);
			local.freeDay = boss.freeDay;
			local.firstKilled = boss.firstKilled;
		}

		// 월드 진행도 — 월드 모든 층의 클리어한 방 / 전체 방.
		public static void GetWorldProgress(int worldId, out int cleared, out int total)
		{
			cleared = 0;
			total = 0;
			List<Table_Field.Row> fields = new List<Table_Field.Row>();
			CollectFields(worldId, fields);
			for (int i = 0; i < fields.Count; i++)
			{
				GetFloorProgress(fields[i].ID, out int floorCleared, out int floorTotal);
				cleared += floorCleared;
				total += floorTotal;
			}
		}

		// ── 방문 동기화 ───────────────────────────────────────────────

		// 정산에 실을 방문 — 들어간 순서대로. 없으면 null. lastSeq 는 OnVisitsSynced 에 돌려줄 값이다.
		public static int[] PeekVisits(out int lastSeq)
		{
			lastSeq = _lastVisitSeq;
			return (_visitRooms.Count > 0) ? _visitRooms.ToArray() : null;
		}

		// 서버가 방문을 저장했다 — lastSeq 까지 지운다.
		public static void OnVisitsSynced(int lastSeq)
		{
			for (int i = _visitSeqs.Count - 1; i >= 0; i--)
			{
				if (_visitSeqs[i] <= lastSeq)
				{
					_visitSeqs.RemoveAt(i);
					_visitRooms.RemoveAt(i);
				}
			}
		}

		// 로그인 — 서버 진행을 새로 받으므로 전 계정 · 전 접속의 보내지 못한 방문은 버린다.
		public static void ClearVisits()
		{
			_visitRooms.Clear();
			_visitSeqs.Clear();
		}

		private static void recordVisit(int roomId)
		{
			if (NetworkManager.Instance.IsLoggedIn == false)
			{
				return;
			}

			int index = _visitRooms.IndexOf(roomId);
			if (index >= 0)
			{
				_visitRooms.RemoveAt(index);
				_visitSeqs.RemoveAt(index);
			}

			_lastVisitSeq++;
			_visitRooms.Add(roomId);
			_visitSeqs.Add(_lastVisitSeq);
		}

		private static int compareOrder(Table_Field.Row a, Table_Field.Row b)
		{
			return a.Order.CompareTo(b.Order);
		}

		// 서버 진행을 아직 받지 않았으면 기기 저장분을 읽는다.
		private static FieldSessionDto getState()
		{
			if (_state != null)
			{
				return _state;
			}

			FieldSessionDto state = null;
			string json = PlayerPrefs.GetString(LocalKey, string.Empty);
			if (string.IsNullOrEmpty(json) == false)
			{
				state = JsonUtility.FromJson<FieldSessionDto>(json);
			}

			if (state == null)
			{
				state = new FieldSessionDto();
			}

			FieldRoomRules.EnsureDefaults(state);
			_state = state;
			return _state;
		}

		// 로그인 상태면 서버가 정본이라 기기에 쓰지 않는다.
		private static void saveLocal()
		{
			if (NetworkManager.Instance.IsLoggedIn == true)
			{
				return;
			}

			PlayerPrefs.SetString(LocalKey, JsonUtility.ToJson(_state));
			PlayerPrefs.Save();
		}
	}
}
