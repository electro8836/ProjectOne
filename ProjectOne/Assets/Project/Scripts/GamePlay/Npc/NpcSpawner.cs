using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using EDT;
using UnityEngine;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Map;
using ProjectOne.Quests;
using ProjectOne.Resources;
using ProjectOne.UserData;
using ProjectOne.Localizing;

namespace ProjectOne.Npcs
{
	// NPC 방의 NPC 배치 (퀘스트 설계 7.3 · 월드진행 설계 3.4).
	//
	// 층을 깔 때 NPC 방마다 `(RoomID, SpawnPointID)` 로 방 프리펩 안의 마커를 찾고 그 자리에 프리팹을 띄운다.
	// NPC 는 방의 자식으로 붙인다 — 방이 켜지고 꺼질 때 함께 켜지고 꺼진다.
	// 등장 조건은 메인 퀘스트 진행도가 정하므로, 퀘스트 상태가 바뀌면 다시 평가한다.
	//
	// 마커가 없으면 테이블은 멀쩡한데 NPC 만 조용히 안 나온다 — 이 구조의 유일한 위험이라
	// 반드시 경고를 남긴다.
	public sealed class NpcSpawner
	{
		// NpcSpawn.ID → 살아 있는 인스턴스. 조건이 풀리면 이 목록에서 지우고 파괴한다.
		private readonly Dictionary<int, GameObject> _spawned = new Dictionary<int, GameObject>();

		// 회수 대상 임시 버퍼 — 순회 중 딕셔너리를 수정하지 않기 위한 것이다.
		private readonly List<int> _removeBuffer = new List<int>(8);

		private readonly CancellationToken _ct;

		private Dictionary<int, FieldRoom> _rooms;

		public NpcSpawner(CancellationToken ct)
		{
			_ct = ct;
			EventManager.Instance.Subscribe<QuestChangeEvent>(onQuestChanged);
		}

		public void Dispose()
		{
			EventManager.Instance.Unsubscribe<QuestChangeEvent>(onQuestChanged);
			Clear();
		}

		// 층의 방을 다 깐 뒤에 호출한다 — 마커를 찾을 수 있어야 한다.
		public void Begin(Dictionary<int, FieldRoom> rooms)
		{
			Clear();
			_rooms = rooms;
			Refresh();
		}

		public void Refresh()
		{
			if (_rooms == null)
			{
				return;
			}

			int cleared = Account.Instance.Quests.ClearedQuestId;

			despawnInactive(cleared);

			Dictionary<int, FieldRoom>.Enumerator e = _rooms.GetEnumerator();
			while (e.MoveNext() == true)
			{
				refreshRoom(e.Current.Value, cleared);
			}
		}

		// 방이 해제되기 전에 부른다 — NPC 는 방의 자식이라 방과 함께 지워지면 어드레서블 핸들이 남는다.
		public void Clear()
		{
			Dictionary<int, GameObject>.Enumerator e = _spawned.GetEnumerator();
			while (e.MoveNext() == true)
			{
				destroyInstance(e.Current.Value);
			}

			_spawned.Clear();
			_rooms = null;
		}

		// 그 방에 지금 서 있어야 할 NPC 의 자리. 없으면 false.
		public static bool TryGetNpcPosition(FieldRoom room, out Vector3 position)
		{
			position = Vector3.zero;
			if (room == null || room.Data == null)
			{
				return false;
			}

			IReadOnlyList<Table_NpcSpawn.Row> spawns = QuestCatalog.GetSpawnsOfRoom(room.Data.ID);
			int cleared = Account.Instance.Quests.ClearedQuestId;
			for (int i = 0; i < spawns.Count; i++)
			{
				if (QuestCatalog.IsSpawnActive(spawns[i], cleared) == false)
				{
					continue;
				}

				NpcSpawnPoint point = findPoint(room.Grid.NpcPoints, spawns[i].SpawnPointID);
				if (point != null)
				{
					position = point.Position;
					return true;
				}
			}

			return false;
		}

		// ── 내부 ──────────────────────────────────────────────────────

		private void refreshRoom(FieldRoom room, int clearedQuestId)
		{
			if (room == null || room.Data == null)
			{
				return;
			}

			IReadOnlyList<Table_NpcSpawn.Row> spawns = QuestCatalog.GetSpawnsOfRoom(room.Data.ID);
			for (int i = 0; i < spawns.Count; i++)
			{
				Table_NpcSpawn.Row row = spawns[i];
				if (QuestCatalog.IsSpawnActive(row, clearedQuestId) == false || _spawned.ContainsKey(row.ID) == true)
				{
					continue;
				}

				NpcSpawnPoint point = findPoint(room.Grid.NpcPoints, row.SpawnPointID);
				if (point == null)
				{
					Debug.LogWarning($"[NpcSpawner] 방 {room.Data.ID} 에 SpawnPointID {row.SpawnPointID} 마커가 없습니다 — NpcSpawn {row.ID} 이 배치되지 않습니다.");
					continue;
				}

				// 로드 완료 전에 같은 행을 또 띄우지 않도록 자리를 먼저 잡는다.
				_spawned[row.ID] = null;
				spawnAsync(row, room.transform, point.Position).Forget();
			}
		}

		private async UniTaskVoid spawnAsync(Table_NpcSpawn.Row row, Transform parent, Vector3 position)
		{
			Table_Npc.Row npc = Table_Npc.Get(row.NpcID);
			if (npc == null || string.IsNullOrEmpty(npc.PrefabName) == true)
			{
				Debug.LogWarning($"[NpcSpawner] Npc {row.NpcID} 의 PrefabName 이 비었습니다 — NpcSpawn {row.ID} 을 건너뜁니다.");
				_spawned.Remove(row.ID);
				return;
			}

			GameObject go = await AddressableHelper.TryInstantiateAsync(npc.PrefabName, parent, true, _ct);
			if (go == null)
			{
				_spawned.Remove(row.ID);
				return;
			}

			// 로드 중에 조건이 바뀌었거나 층이 내려갔을 수 있다 — 자리 표시가 사라졌으면 즉시 회수한다.
			if (_spawned.ContainsKey(row.ID) == false)
			{
				destroyInstance(go);
				return;
			}

			go.transform.position = position;
			go.name = $"Npc_{npc.ID}_{Loc.Get(npc.Name)}";

			NpcUnit unit = go.GetComponent<NpcUnit>();
			if (unit == null)
			{
				unit = go.AddComponent<NpcUnit>();
			}

			unit.Setup(npc.ID, npc);
			_spawned[row.ID] = go;
		}

		// 메인 퀘스트가 진행되면서 소멸 조건에 걸린 NPC 를 걷어낸다.
		private void despawnInactive(int clearedQuestId)
		{
			_removeBuffer.Clear();

			Dictionary<int, GameObject>.Enumerator e = _spawned.GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_NpcSpawn.Row row = Table_NpcSpawn.Get(e.Current.Key);
				if (QuestCatalog.IsSpawnActive(row, clearedQuestId) == false)
				{
					_removeBuffer.Add(e.Current.Key);
				}
			}

			for (int i = 0; i < _removeBuffer.Count; i++)
			{
				GameObject go;
				if (_spawned.TryGetValue(_removeBuffer[i], out go) == true)
				{
					destroyInstance(go);
				}

				_spawned.Remove(_removeBuffer[i]);
			}

			_removeBuffer.Clear();
		}

		private static NpcSpawnPoint findPoint(IReadOnlyList<NpcSpawnPoint> points, int spawnPointId)
		{
			if (points == null)
			{
				return null;
			}

			for (int i = 0; i < points.Count; i++)
			{
				if (points[i] != null && points[i].SpawnPointId == spawnPointId)
				{
					return points[i];
				}
			}

			return null;
		}

		private static void destroyInstance(GameObject go)
		{
			if (go == null)
			{
				return;
			}

			if (AddressableHelper.ReleaseInstance(go) == false)
			{
				Object.Destroy(go);
			}
		}

		// 메인 퀘스트 진행에 따라 등장/소멸이 바뀐다. 매 프레임 순회하지 않는다.
		private void onQuestChanged(QuestChangeEvent e)
		{
			Refresh();
		}
	}
}
