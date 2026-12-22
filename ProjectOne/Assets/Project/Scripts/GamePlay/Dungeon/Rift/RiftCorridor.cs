using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Tilemaps;
using EDT;
using ProjectOne.Field;
using ProjectOne.Map;
using ProjectOne.Monsters;
using ProjectOne.Resources;
using ProjectOne.Localizing;
using ProjectOne.Shared;
using ProjectOne.UI;
using ProjectOne.Unit;

namespace ProjectOne.Dungeon
{
	// 균열 통로 (균열 설계 3.1 · 4.1) — 고른 월드의 방 타일로 RiftLayout 을 칠해 한 맵을 만들고, 히어로를 보스 포탈까지 이끈다.
	//
	// 그 월드 첫 층 시작 방 프리펩을 띄워 바닥 · 벽 타일(룰 타일)을 그대로 쓴다 — 그리드 · 렌더러 · TilemapGrid 연결이 이미 되어 있다.
	// 방의 문 하나를 통로 끝 벽으로 옮겨 보스 포탈로 쓰고, 나머지 문은 숨긴다.
	// 아레나 맵과 겹치지 않게 멀리 띄우고 MapManager.AddGrid 로 등록한다 — 충돌 · 플로우필드는 히어로가 있는 그리드를 따른다.
	//
	// 무리는 히어로가 가까이 오면 그때 소환한다 — 통로 전체를 한 번에 깔면 몬스터가 한꺼번에 몰려온다.
	// 한 번 소환한 무리는 다시 나오지 않는다. 처치 정산은 다른 처치와 같은 경로(MonsterKillReward)다.
	public sealed class RiftCorridor
	{
		// 아레나(원점)에서 충분히 떨어진 자리
		private static readonly Vector3 Origin = new Vector3(0f, 400f, 0f);

		// 이 거리 안에 들어온 무리를 소환한다 — 화면 세로 절반보다 조금 멀다.
		private const float PackSpawnDistance = 11f;

		// 무리 안 몬스터를 흩뿌리는 반경
		private const float PackRadius = 1.6f;

		private const float SpawnClearance = 0.5f;

		// 웨이포인트에 이만큼 다가가면 지난 것으로 친다
		private const float WaypointArrive = 1.2f;

		// 포탈 문에 이만큼 붙으면 보스 구역으로 넘어간다
		private const float PortalTouchGap = 0.4f;

		// 보물상자 — 히어로가 닿으면 바로 열린다. 가까이 오면 히어로 곁에 방향 화살표를 띄운다 (설계 3.2).
		private const float ChestOpenDistance = 0.9f;
		private const float ChestHintDistance = 12f;
		private const float ChestHintMinDistance = 2.5f;
		private const float ChestHintOffset = 1.4f;
		private const float ChestScale = 1.4f;
		private const float ChestHintScale = 0.6f;
		private const string ChestSprite = "ItemIcon_Chest_02";
		private const string ChestHintSprite = "PictoIcon_Arrow_Next";
		private const string ChestSortingLayer = "GamePlay";

		private const string FloorMapName = "Tilemap_Floor";
		private const string WallMapName = "Tilemap_Wall";

		private readonly RiftLayout _layout;
		private readonly int _level;
		private readonly List<Table_MonsterSpawn.Row> _normalRows = new List<Table_MonsterSpawn.Row>(8);
		private readonly List<Table_MonsterSpawn.Row> _eliteRows = new List<Table_MonsterSpawn.Row>(4);
		private readonly List<Vector2> _waypoints = new List<Vector2>(16);
		private readonly System.Random _rng;

		private GameObject _instance;
		private TilemapGrid _grid;
		private FieldDoor _portal;
		private bool[] _packSpawned;

		// 무리 중심(월드) — 매 프레임 거리를 재므로 만들 때 한 번 바꿔 둔다
		private Vector2[] _packCenters;

		// 아직 나오지 않은(Addressables 로드 중인) 몬스터 수
		private int _pendingSpawns;

		private readonly List<GameObject> _chests = new List<GameObject>(2);
		private GameObject _chestHint;

		// 다음에 갈 웨이포인트 / 마지막으로 지난 웨이포인트
		private int _next = 1;
		private int _passed;
		private bool _wasManual;

		private RiftCorridor(RiftLayout layout, int level, int seed)
		{
			_layout = layout;
			_level = level;
			_rng = new System.Random(seed);
		}

		// 통로 시작 지점(월드)
		public Vector2 StartPosition
		{
			get { return _waypoints[0]; }
		}

		// 연 보물상자 수 — 정산 요청에 싣는다
		public int ChestsOpened { get; private set; }

		// 소환을 요청했지만 아직 나오지 않은 몬스터가 있다
		public bool IsSpawning
		{
			get { return _pendingSpawns > 0; }
		}

		// 쓰러졌다 다시 시작할 자리 — 마지막으로 지난 웨이포인트 (설계 4.3)
		public Vector2 RespawnPosition
		{
			get { return _waypoints[_passed]; }
		}

		// 통로를 만든다. 템플릿 방이 없으면 null.
		public static async UniTask<RiftCorridor> CreateAsync(Table_WorldBoss.Row boss, int seed, int eliteMultiplier, int chests, CancellationToken ct)
		{
			Table_FieldRoom.Row template = findTemplateRoom(boss.WorldID);
			if (template == null)
			{
				Debug.LogError($"[RiftCorridor] 월드 {boss.WorldID} 의 시작 방이 없습니다.");
				return null;
			}

			GameObject go = await AddressableHelper.TryInstantiateAsync(template.Prefab, MapManager.Instance.ContainerRoot, false, ct);
			if (go == null)
			{
				return null;
			}

			RiftCorridor corridor = new RiftCorridor(RiftLayout.Build(seed, eliteMultiplier), boss.MonsterLevel, seed);
			corridor._instance = go;
			if (corridor.build(go) == false)
			{
				corridor.Release();
				return null;
			}

			corridor.collectSpawnRows(boss.WorldID);
			corridor.placeChests(chests);
			return corridor;
		}

		// 통로를 걷어 낸다 — 보스 구역으로 넘어갈 때와 판이 끝날 때. 두 번 불려도 안전하다.
		public void Release()
		{
			HeroAutoMover.ClearAdvance();
			if (_grid != null && MapManager.HasInstance == true)
			{
				MapManager.Instance.RemoveGrid(_grid);
			}

			_grid = null;
			if (_instance != null)
			{
				AddressableHelper.ReleaseInstance(_instance);
				_instance = null;
			}
		}

		// 매 프레임 — 가까운 무리를 부르고 자동 전진 목표를 정한다. 보스 포탈에 닿았으면 true.
		public bool Tick(Hero hero)
		{
			if (hero == null || hero.IsDead == true)
			{
				return false;
			}

			Vector2 pos = hero.HitCenter;
			spawnNearPacks(pos);
			advanceWaypoint(hero, pos);
			tickChests(pos);

			return _portal != null && _portal.IsTouching(pos, hero.Radius + PortalTouchGap) == true;
		}

		// ── 만들기 ────────────────────────────────────────────────────

		// 그 월드 첫 층의 시작 방 — 통로 바닥 · 벽 타일과 보스 포탈 문을 빌린다.
		private static Table_FieldRoom.Row findTemplateRoom(int worldId)
		{
			Table_Field.Row first = FieldRoomRules.FindEdgeField(worldId, false);
			return (first != null) ? FieldRoomRules.FindStartRoom(first.ID) : null;
		}

		private bool build(GameObject go)
		{
			FieldRoom room = go.GetComponent<FieldRoom>();
			if (room == null || room.Grid == null)
			{
				Debug.LogError("[RiftCorridor] 템플릿 방에 FieldRoom · TilemapGrid 가 없습니다.");
				return false;
			}

			Tilemap floor = null;
			Tilemap wall = null;
			Tilemap[] maps = go.GetComponentsInChildren<Tilemap>(true);
			for (int i = 0; i < maps.Length; i++)
			{
				if (maps[i].name == FloorMapName)
				{
					floor = maps[i];
				}
				else if (maps[i].name == WallMapName)
				{
					wall = maps[i];
				}
			}

			TileBase floorTile = findAnyTile(floor);
			TileBase wallTile = findAnyTile(wall);
			if (floorTile == null || wallTile == null)
			{
				Debug.LogError("[RiftCorridor] 템플릿 방에서 바닥 · 벽 타일을 찾지 못했습니다.");
				return false;
			}

			for (int i = 0; i < maps.Length; i++)
			{
				maps[i].ClearAllTiles();
			}

			go.transform.position = Origin;
			paint(floor, wall, floorTile, wallTile);

			// 방에 따라 벽 타일맵을 충돌 전용으로 숨기고 다른 층(절벽 · 윗면)으로 테두리를 그린다.
			// 통로는 벽 타일(울타리 룰 타일)만 칠하므로 벽을 그대로 보인다 — 초원 방(Grass_*)과 같은 모습이다.
			TilemapRenderer wallRenderer = wall.GetComponent<TilemapRenderer>();
			if (wallRenderer != null)
			{
				wallRenderer.enabled = true;
			}

			_grid = room.Grid;
			MapManager.Instance.AddGrid(_grid);

			if (placePortal(room) == false)
			{
				return false;
			}

			buildWaypoints();
			_packSpawned = new bool[_layout.Packs.Count];
			_packCenters = new Vector2[_layout.Packs.Count];
			for (int i = 0; i < _packCenters.Length; i++)
			{
				_packCenters[i] = cellToWorld(_layout.Packs[i].cell);
			}

			return true;
		}

		private static TileBase findAnyTile(Tilemap map)
		{
			if (map == null)
			{
				return null;
			}

			BoundsInt bounds = map.cellBounds;
			for (int y = bounds.yMin; y < bounds.yMax; y++)
			{
				for (int x = bounds.xMin; x < bounds.xMax; x++)
				{
					TileBase tile = map.GetTile(new Vector3Int(x, y, 0));
					if (tile != null)
					{
						return tile;
					}
				}
			}

			return null;
		}

		// 바닥 사각형을 모두 칠하고, 바깥과 맞닿은 바닥 칸(8방향)을 벽으로 덮는다 — 필드 방과 같은 한 칸 테두리다.
		private void paint(Tilemap floor, Tilemap wall, TileBase floorTile, TileBase wallTile)
		{
			RectInt bounds = _layout.Rects[0];
			for (int i = 1; i < _layout.Rects.Count; i++)
			{
				RectInt r = _layout.Rects[i];
				int xMin = Mathf.Min(bounds.xMin, r.xMin);
				int yMin = Mathf.Min(bounds.yMin, r.yMin);
				int xMax = Mathf.Max(bounds.xMax, r.xMax);
				int yMax = Mathf.Max(bounds.yMax, r.yMax);
				bounds = new RectInt(xMin, yMin, xMax - xMin, yMax - yMin);
			}

			int width = bounds.width;
			int height = bounds.height;
			bool[] isFloor = new bool[width * height];
			int floorCount = 0;
			for (int i = 0; i < _layout.Rects.Count; i++)
			{
				RectInt r = _layout.Rects[i];
				for (int y = r.yMin; y < r.yMax; y++)
				{
					for (int x = r.xMin; x < r.xMax; x++)
					{
						int index = (y - bounds.yMin) * width + (x - bounds.xMin);
						if (isFloor[index] == false)
						{
							isFloor[index] = true;
							floorCount++;
						}
					}
				}
			}

			Vector3Int[] floorCells = new Vector3Int[floorCount];
			List<Vector3Int> wallCells = new List<Vector3Int>(floorCount / 4);
			int cursor = 0;
			for (int y = 0; y < height; y++)
			{
				for (int x = 0; x < width; x++)
				{
					if (isFloor[y * width + x] == false)
					{
						continue;
					}

					Vector3Int cell = new Vector3Int(x + bounds.xMin, y + bounds.yMin, 0);
					floorCells[cursor] = cell;
					cursor++;
					if (isEdge(isFloor, width, height, x, y) == true)
					{
						wallCells.Add(cell);
					}
				}
			}

			floor.SetTiles(floorCells, fill(floorTile, floorCells.Length));
			Vector3Int[] walls = wallCells.ToArray();
			wall.SetTiles(walls, fill(wallTile, walls.Length));
			floor.CompressBounds();
			wall.CompressBounds();
		}

		private static bool isEdge(bool[] isFloor, int width, int height, int x, int y)
		{
			for (int dy = -1; dy <= 1; dy++)
			{
				for (int dx = -1; dx <= 1; dx++)
				{
					int nx = x + dx;
					int ny = y + dy;
					if (nx < 0 || ny < 0 || nx >= width || ny >= height || isFloor[ny * width + nx] == false)
					{
						return true;
					}
				}
			}

			return false;
		}

		private static TileBase[] fill(TileBase tile, int count)
		{
			TileBase[] tiles = new TileBase[count];
			for (int i = 0; i < count; i++)
			{
				tiles[i] = tile;
			}

			return tiles;
		}

		// 통로 끝 벽을 향하는 문 하나를 그 벽 칸의 가운데(폭 방향으로는 통로 한가운데)로 옮겨 보스 포탈로 연다. 나머지 문은 숨긴다.
		// 쓸 문이 없으면 false — 통로 없이 아레나에서 바로 싸운다.
		private bool placePortal(FieldRoom room)
		{
			FieldDoorSide side = (_layout.PortalDir == Vector2Int.up) ? FieldDoorSide.North : FieldDoorSide.East;
			FieldDoor[] doors = room.Doors;
			for (int i = 0; i < doors.Length; i++)
			{
				if (doors[i] == null)
				{
					continue;
				}

				doors[i].SetState(FieldDoorState.Hidden);
				if (doors[i].Side == side)
				{
					_portal = doors[i];
				}
			}

			if (_portal == null)
			{
				Debug.LogError("[RiftCorridor] 템플릿 방에 보스 포탈로 쓸 문이 없습니다.");
				return false;
			}

			// cellToWorld 는 칸의 왼쪽 아래 모서리라, 진행 방향 반대로 반 칸 물러나면 벽 칸 가운데다.
			Vector2 wallEdge = cellToWorld(_layout.PortalWallCell);
			Vector2 dir = _layout.PortalDir;
			_portal.transform.position = wallEdge - dir * (FieldRoom.CellSize * 0.5f);
			_portal.SetState(FieldDoorState.Open);
			return true;
		}

		// 보스 구역의 나가는 포탈 — 보스 포탈 문을 복제해 숨겨 둔다. 통로를 걷어도 남으며, 받은 쪽(WorldBossMode)이 파괴한다.
		public FieldDoor CreateExitPortal()
		{
			if (_portal == null)
			{
				return null;
			}

			FieldDoor exit = Object.Instantiate(_portal);
			exit.SetState(FieldDoorState.Hidden);
			return exit;
		}

		// 마지막 웨이포인트는 보스 포탈 문 앞이다.
		private void buildWaypoints()
		{
			_waypoints.Clear();
			for (int i = 0; i < _layout.Waypoints.Count; i++)
			{
				_waypoints.Add(cellToWorld(_layout.Waypoints[i]));
			}

			if (_portal != null)
			{
				_waypoints.Add(_portal.Position + _portal.Inward * (FieldRoom.CellSize * 0.5f));
			}
		}

		// 칸 좌표 → 그 칸의 경계점(왼쪽 아래 모서리). 이음 칸은 폭 짝수 사각형의 가운데 선 위에 있다.
		private Vector2 cellToWorld(Vector2Int cell)
		{
			return _grid.CellToWorld(new Vector3Int(cell.x, cell.y, 0)) - new Vector2(FieldRoom.CellSize * 0.5f, FieldRoom.CellSize * 0.5f);
		}

		// 마지막 층의 방 스폰 그룹 — 월드의 몬스터 구성을 따른다 (설계 3.1).
		private void collectSpawnRows(int worldId)
		{
			Table_Field.Row last = FieldRoomRules.FindEdgeField(worldId, true);
			if (last == null)
			{
				return;
			}

			HashSet<int> normalGroups = new HashSet<int>();
			HashSet<int> eliteGroups = new HashSet<int>();
			Dictionary<int, Table_FieldRoom.Row>.Enumerator e = Table_FieldRoom.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_FieldRoom.Row row = e.Current.Value;
				if (row.FieldID != last.ID)
				{
					continue;
				}

				addGroups(row.NormalSpawnGroupIDs, normalGroups);
				addGroups(row.EliteSpawnGroupIDs, eliteGroups);
			}

			addRows(normalGroups, _normalRows);
			addRows(eliteGroups, _eliteRows);
		}

		private static void addGroups(int[] groups, HashSet<int> set)
		{
			if (groups == null)
			{
				return;
			}

			for (int i = 0; i < groups.Length; i++)
			{
				if (groups[i] > 0)
				{
					set.Add(groups[i]);
				}
			}
		}

		private static void addRows(HashSet<int> groups, List<Table_MonsterSpawn.Row> rows)
		{
			HashSet<int>.Enumerator e = groups.GetEnumerator();
			while (e.MoveNext() == true)
			{
				IReadOnlyList<Table_MonsterSpawn.Row> group = MonsterCatalog.GetSpawnGroup(e.Current);
				for (int i = 0; i < group.Count; i++)
				{
					if (group[i].MonsterID > 0)
					{
						rows.Add(group[i]);
					}
				}
			}
		}

		// 후보 자리 중 판 시드로 count 개를 골라 상자를 놓는다. 통로 인스턴스 아래에 두어 통로와 함께 걷힌다.
		private void placeChests(int count)
		{
			List<Vector2Int> cells = _layout.ChestCells;
			Sprite sprite = AtlasManager.Instance.Get(ChestSprite);
			int start = (cells.Count > 0) ? _rng.Next(cells.Count) : 0;
			for (int i = 0; i < count && i < cells.Count; i++)
			{
				Vector2Int cell = cells[(start + i * 2) % cells.Count];
				_chests.Add(createSprite("RiftChest", sprite, cellToWorld(cell), ChestScale));
			}

			_chestHint = createSprite("RiftChestHint", AtlasManager.Instance.Get(ChestHintSprite), Vector2.zero, ChestHintScale);
			_chestHint.SetActive(false);
		}

		private GameObject createSprite(string name, Sprite sprite, Vector2 pos, float scale)
		{
			GameObject go = new GameObject(name);
			go.transform.SetParent(_instance.transform, false);
			go.transform.position = pos;
			go.transform.localScale = new Vector3(scale, scale, 1f);
			SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
			renderer.sprite = sprite;
			renderer.sortingLayerName = ChestSortingLayer;
			return go;
		}

		// 닿은 상자를 열고, 남은 상자 중 가장 가까운 것이 가까우면 방향 화살표를 히어로 곁에 띄운다.
		private void tickChests(Vector2 heroPos)
		{
			GameObject nearest = null;
			float nearestDist = float.MaxValue;
			for (int i = 0; i < _chests.Count; i++)
			{
				GameObject chest = _chests[i];
				if (chest.activeSelf == false)
				{
					continue;
				}

				float dist = ((Vector2)chest.transform.position - heroPos).magnitude;
				if (dist <= ChestOpenDistance)
				{
					// 연 순서가 상자 번호다 — 상자 보상을 그 자리에 떨어뜨린다(RiftLoot).
					chest.SetActive(false);
					RiftLoot.OpenChest(ChestsOpened, chest.transform.position);
					ChestsOpened++;
					if (UIManager.HasInstance == true)
					{
						UIManager.Instance.ShowAlertMessage(Loc.Get(Localization.Rift_ChestOpened));
					}

					continue;
				}

				if (dist < nearestDist)
				{
					nearestDist = dist;
					nearest = chest;
				}
			}

			bool hint = nearest != null && nearestDist <= ChestHintDistance && nearestDist >= ChestHintMinDistance;
			if (_chestHint.activeSelf != hint)
			{
				_chestHint.SetActive(hint);
			}

			if (hint == false)
			{
				return;
			}

			Vector2 dir = ((Vector2)nearest.transform.position - heroPos) / nearestDist;
			_chestHint.transform.position = heroPos + dir * ChestHintOffset;
			_chestHint.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg);
		}

		// ── 진행 ──────────────────────────────────────────────────────

		private void spawnNearPacks(Vector2 heroPos)
		{
			float range = PackSpawnDistance * PackSpawnDistance;
			for (int i = 0; i < _packSpawned.Length; i++)
			{
				if (_packSpawned[i] == true)
				{
					continue;
				}

				Vector2 center = _packCenters[i];
				if ((center - heroPos).sqrMagnitude > range)
				{
					continue;
				}

				_packSpawned[i] = true;
				spawnPack(_layout.Packs[i], center);
			}
		}

		// 정예 무리는 정예 하나 + 일반 몇. 그 월드에 정예 스폰이 없으면 일반으로 채운다.
		private void spawnPack(RiftLayout.Pack pack, Vector2 center)
		{
			for (int i = 0; i < pack.count; i++)
			{
				bool elite = pack.elite == true && i == 0 && _eliteRows.Count > 0;
				Table_MonsterSpawn.Row row = pickRow(elite ? _eliteRows : _normalRows);
				if (row == null)
				{
					return;
				}

				float angle = (float)(_rng.NextDouble() * Mathf.PI * 2.0);
				float radius = (i == 0) ? 0f : PackRadius * (float)_rng.NextDouble();
				Vector2 desired = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
				Vector3 pos = MapManager.Instance.ResolveSpawnPosition(desired, SpawnClearance);
				spawnOneAsync(row, pos).Forget();
			}
		}

		private async UniTaskVoid spawnOneAsync(Table_MonsterSpawn.Row row, Vector3 pos)
		{
			_pendingSpawns++;
			await MonsterSpawnManager.Instance.SpawnOneShotAsync(row.MonsterID, _level, pos, row.RewardGroupID);
			_pendingSpawns--;
		}

		// 스폰 행 Count 를 가중치로 고른다.
		private Table_MonsterSpawn.Row pickRow(List<Table_MonsterSpawn.Row> rows)
		{
			int total = 0;
			for (int i = 0; i < rows.Count; i++)
			{
				total += Mathf.Max(rows[i].Count, 1);
			}

			if (total <= 0)
			{
				return null;
			}

			int roll = _rng.Next(total);
			for (int i = 0; i < rows.Count; i++)
			{
				roll -= Mathf.Max(rows[i].Count, 1);
				if (roll < 0)
				{
					return rows[i];
				}
			}

			return rows[rows.Count - 1];
		}

		// 웨이포인트를 차례로 따라간다. 조이스틱을 놓으면 남은 웨이포인트 중 가장 가까운 것부터 이어 간다 (설계 4.2).
		private void advanceWaypoint(Hero hero, Vector2 pos)
		{
			bool manual = hero.IsManualMoving;
			if (manual == false && _wasManual == true)
			{
				_next = findNearestAhead(pos);
			}

			_wasManual = manual;

			// 닿았거나, 다음 구간 쪽으로 이미 지나쳤으면(무리를 쫓다 앞서 간 경우) 지난 것으로 친다 — 되돌아가지 않게.
			while (_next < _waypoints.Count && isPassed(_next, pos) == true)
			{
				_passed = _next;
				_next++;
			}

			if (_next >= _waypoints.Count)
			{
				_next = _waypoints.Count - 1;
			}

			HeroAutoMover.SetAdvance(_waypoints[_next]);
		}

		// 웨이포인트 i 에 닿았거나, 히어로가 i 보다 다음 웨이포인트에 더 가까우면 지났다.
		private bool isPassed(int i, Vector2 pos)
		{
			if ((_waypoints[i] - pos).sqrMagnitude <= WaypointArrive * WaypointArrive)
			{
				return true;
			}

			if (i + 1 >= _waypoints.Count)
			{
				return false;
			}

			Vector2 next = _waypoints[i + 1];
			return (next - pos).sqrMagnitude < (next - _waypoints[i]).sqrMagnitude;
		}

		// 이미 지난 웨이포인트는 고르지 않는다 — 앞서 갔다 놓아도 뒤로 걷지 않게.
		private int findNearestAhead(Vector2 pos)
		{
			int best = Mathf.Min(_passed + 1, _waypoints.Count - 1);
			float bestDist = float.MaxValue;
			for (int i = best; i < _waypoints.Count; i++)
			{
				float dist = (_waypoints[i] - pos).sqrMagnitude;
				if (dist < bestDist)
				{
					bestDist = dist;
					best = i;
				}
			}

			return best;
		}
	}
}
