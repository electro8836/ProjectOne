using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;
using ProjectOne.CameraSystem;
using ProjectOne.Dungeon;
using ProjectOne.Event;
using ProjectOne.Map;
using ProjectOne.Monsters;
using ProjectOne.Network;
using ProjectOne.Npcs;
using ProjectOne.Resources;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.UI;
using ProjectOne.Unit;
using ProjectOne.UserData;
using ProjectOne.Localizing;

namespace ProjectOne.Field
{
	// 필드 씬의 오케스트레이터 — 층의 격자 방 (월드진행 설계 3~5·7·9장).
	//
	//   층       : 들어갈 때 그 층의 방을 모두 격자 자리에 띄운다. 지금 방과 문으로 이어진 방만 켜 둔다.
	//   공략     : 클리어 전 방은 공략 처치 수(ClearKillCount)만큼만 나오고, 다 잡으면 수호자 조우가 이어서 시작된다.
	//              층 보스만 [도전] 을 기다리고, 기다리는 동안은 사냥처럼 보충된다. 방을 나가면 공략은 처음부터다.
	//   사냥     : 클리어한 방은 머무는 동안 몬스터가 계속 보충되고, 처치로 방 게이지가 차 한 바퀴마다 바인딩 보상.
	//              클리어 직후에는 조용한 시간(ClearQuietSeconds) 뒤에 시작한다.
	//   이동     : 유저만 한다. 문에 닿은 채 문 쪽으로 밀면 넘어간다(updateDoorPush), 통로 있는 문은 통로 끝까지 가면 넘어간다(updateCorridor),
	//              화살표(HUD) → WalkToDoor, 지도 → TeleportTo(방문한 방만).
	//   조우     : 공략 처치 수를 채우면 자동(층 보스는 [도전] → StartChallenge). 이기면 클리어 + 연결된 방 열림. 조우 중에는 문·순간이동이 잠긴다.
	//   사망     : 사냥 중이면 그 방 입구에서 부활, 방 게이지 -20%. 공략 · 조우 중이면 마지막 사냥터에서 부활하고 공략은 처음부터 (설계 4.5).
	//   제단     : 제단 방에서 [활성화] → 판 진행 → 정산 (FieldDirector.Altar.cs, 설계 10장).
	//   수배     : 받은 수배 의뢰가 걸린 방에서 출현 처치 수를 채우면 수배 몬스터 (FieldDirector.Bounty.cs, 계급 설계 4.6).
	//
	// 로그인 상태면 입장·보상·클리어·실패는 서버가 정산한다(게이지는 서버가 정산된 처치로 센다). 아니면 기기에서 처리한다.
	public sealed partial class FieldDirector : MonoBehaviour
	{
		// 방에 들어선 뒤 첫 몬스터가 나오기까지(초) — 들어오자마자 맞지 않게
		private const float FirstSpawnDelay = 0.5f;

		// 히어로에게서 이만큼 떨어진 스폰 지점을 먼저 고른다
		private const float SpawnMinHeroDistance = 4f;

		// 스폰 지점 둘레에 흩뿌리는 반경
		private const float SpawnScatter = 1.2f;

		// 스폰 위치 보정에 쓰는 몬스터 반지름
		private const float SpawnUnitRadius = 0.5f;

		// 조우가 시작된 뒤 조우 몬스터가 나오기까지(초)
		private const float EncounterSpawnDelay = 1f;

		// 서버 요청이 실패하면 이만큼 뒤에 다시 시도한다
		private const float RetrySeconds = 3f;
		private const int MaxRetryClaimTries = 2;	// 층 보스 재도전 정산을 다시 보내는 최대 횟수

		// 방 이동 조작감 값 — 플레이 중 인스펙터에서 바꿔 볼 수 있다.
		[SerializeField] private FieldMoveTuning _moveTuning = new FieldMoveTuning();

		private static FieldDirector _instance;

		private Table_Field.Row _field;
		private Hero _hero;

		// 이 층의 방 — 방 ID 로
		private readonly Dictionary<int, FieldRoom> _rooms = new Dictionary<int, FieldRoom>(16);
		private FieldRoom _current;

		// 다음 층으로 가는 출구 문 — 최종 방에서 데이터에 없는 변 하나를 쓴다
		private FieldDoor _exitDoor;

		// 유저가 밀고 있는 문과 민 시간(초)
		private FieldDoor _pushDoor;
		private float _pushTime;
		private bool _pushAlerted;

		// 히어로가 들어가 있는 문 통로 — 들어가면 끝까지 간다
		private FieldDoor _corridorDoor;

		// 화살표로 걸어가는 중인 문
		private FieldDoor _walkDoor;

		private NpcSpawner _npcs;
		private HeroController _heroController;

		// 히어로가 이 방에 들어선 자리 — 사망하면 여기서 부활한다
		private Vector2 _arrivalPos;

		private float _nextSpawnAt;

		// 지금 꺼내는 방 사냥 몬스터에 걸 방 변이 — updateSpawn 안에서만 값이 있다(조우 · 제단 스폰에는 걸지 않는다).
		private RoomMutation _spawnMutation;

		// 일반 스폰 후보 (몬스터 ID, 레벨 무관) — 방이 바뀔 때 다시 모은다
		private readonly List<Table_MonsterSpawn.Row> _normalRows = new List<Table_MonsterSpawn.Row>(8);
		private int _normalWeight;

		// 죽은 일반 몬스터의 종류 — 보충은 이것부터 꺼내 처음 비율을 지킨다(오래 버티는 원거리만 쌓이지 않게)
		private readonly Queue<Table_MonsterSpawn.Row> _refillRows = new Queue<Table_MonsterSpawn.Row>(16);

		// ── 조우 ──
		private Table_FieldEncounter.Row _encounter;
		private bool _encounterRunning;
		private bool _encounterSpawned;
		private float _encounterSpawnAt;
		private float _encounterEndAt;
		private int _encounterWave;
		private bool _bossRetry;		// 진행 중인 조우가 첫 처치한 층 보스의 재도전인가 (월드진행 설계 5.4)
		private bool _retryStarting;	// 재도전 시작 요청의 응답을 기다린다 — 그동안 방 이동 · 순간이동을 막는다
		private int _retryRoomId;		// 재도전 시작 · 승리 정산을 요청한 방
		private int _retryClaimTries;	// 재도전 승리 정산을 다시 보낸 횟수
		private bool _retryClaiming;	// 재도전 승리 정산 중 — 끝날 때까지 방 이동 · 순간이동을 막아 층을 옮기다 정산이 끊기지 않게 한다
		private float _retryStartedAt;	// 재도전 조우를 연 시각(realtime) — 최소 전투 시간이 지난 뒤에 승리를 정산한다

		private bool _transitioning;
		private bool _handlingDeath;

		private bool _clearRequesting;

		private readonly List<GrantedReward> _granted = new List<GrantedReward>(8);

		// 플로우필드 재베이크 임계값 — 히어로가 다른 셀로 이동했을 때만 다시 굽는다.
		private Vector3Int _lastHeroCell = new Vector3Int(int.MinValue, int.MinValue, 0);

		private CancellationToken _destroyCt;

		public static bool HasInstance => _instance != null;

		public static FieldDirector Instance => _instance;

		public int CurrentFieldId => (_field != null) ? _field.ID : 0;

		public FieldRoom CurrentRoom => _current;

		public int CurrentRoomId => (_current != null) ? _current.Data.ID : 0;

		// 처치 게이지가 쌓이는 방 — 조우·제단 판 중이면 0 (그 몬스터는 게이지를 주지 않는다)
		public int GaugeRoomId => (_encounterRunning == true || _altarRunning == true) ? 0 : CurrentRoomId;

		public bool InEncounter => _encounterRunning;

		public bool InAltar => _altarRunning;

		public FieldMoveTuning MoveTuning => _moveTuning;

		// 아직 스폰 전이면 null
		public Hero Hero => _hero;

		public static FieldDirector EnsureInstance()
		{
			if (_instance != null)
			{
				return _instance;
			}

			GameObject go = new GameObject("FieldDirector");
			_instance = go.AddComponent<FieldDirector>();

			// 처치 경험치 지급기는 이벤트 구독형이라 킬이 나기 전에 살아 있어야 한다.
			MonsterKillReward.Instance.Touch();
			return _instance;
		}

		private void Awake()
		{
			_destroyCt = this.GetCancellationTokenOnDestroy();
			_npcs = new NpcSpawner(_destroyCt);
			EventManager.Instance.Subscribe<UnitDiedEvent>(onUnitDied);
			EventManager.Instance.Subscribe<MonsterKillEvent>(onMonsterKill);
			EventManager.Instance.Subscribe<FieldProgressChangedEvent>(onProgressChanged);
		}

		private void OnDestroy()
		{
			EventManager.Instance.Unsubscribe<UnitDiedEvent>(onUnitDied);
			EventManager.Instance.Unsubscribe<MonsterKillEvent>(onMonsterKill);
			EventManager.Instance.Unsubscribe<FieldProgressChangedEvent>(onProgressChanged);

			// 팝업 도중 씬이 바뀌면 정지된 채로 남는다.
			Time.timeScale = 1f;

			if (DropManager.HasInstance == true)
			{
				DropManager.Instance.Clear();
			}

			if (UIManager.HasInstance == true)
			{
				UIManager.Instance.ReleaseWorldGauge();
			}

			// 방 전환 도중 씬이 바뀌면 유닛이 멈춘 채로 남는다.
			setUnitsRunning(true);

			_npcs.Dispose();
			releaseRooms();
			releaseAltarObject();

			if (_instance == this)
			{
				_instance = null;
			}
		}

		// 필드 진입 — 씬은 WorldState 가 이미 로드했다. 층의 방을 깔고 히어로를 세운다.
		// entryRoomId 가 이 층의 잠기지 않은 방이면 거기서(월드 탭), 아니면 마지막으로 있던 방에서 시작한다.
		public async UniTask Begin(int fieldId, int entryRoomId, CancellationToken ct)
		{
			_field = Table_Field.Get(fieldId);
			if (_field == null)
			{
				Debug.LogError($"[FieldDirector] Table_Field.Get({fieldId}) == null");
				return;
			}

			// 이전 씬(다른 층·던전)의 유닛을 먼저 걷어낸다 — 아래에서 히어로를 새로 스폰한다.
			GameplaySceneSetup.ClearGameplayUnits();

			// 카메라 리그는 씬과 함께 파괴된다. 없으면 vcam 이 없어 화면이 히어로를 따라가지 않는다.
			await GameplaySceneSetup.EnsureCameraAsync(ct);

			await buildFloorAsync(ct);
			_npcs.Begin(_rooms);

			FieldRoom room;
			if (entryRoomId <= 0 || FieldProgress.GetState(entryRoomId) == FieldRoomState.Locked || _rooms.TryGetValue(entryRoomId, out room) == false)
			{
				_rooms.TryGetValue(FieldProgress.GetCurrentRoomId(fieldId), out room);
			}

			if (room == null)
			{
				Debug.LogError($"[FieldDirector] 층 {fieldId} 에 들어갈 방이 없습니다.");
				return;
			}

			setCurrent(room, room.Center);
			Hero hero = await UnitFactory.Instance.CreateHeroAsync(room.Center, Faction.Player, true, ct);

			// 월드 오브젝트 풀은 첫 처치 전에 준비돼 있어야 한다 — 없으면 보상 드랍이 유실된다.
			await DropManager.Instance.PrepareAsync(ct);

			// 유닛 위에 뜨는 게이지(보스 캐스팅·상호작용 진행)를 Canvas_World 에 올린다.
			await UIManager.Instance.EnsureWorldGaugeAsync(ct);

			// 첫 몬스터는 히어로가 등록된 뒤 Update 에서 나온다 — 위 준비가 끝난 뒤에 등록한다.
			_hero = hero;
			_heroController = hero.GetComponent<HeroController>();
			enterRoom(room);
		}

		// ── 외부 진입점 (HUD) ─────────────────────────────────────────

		// [도전] 을 누를 수 있는가 — 층 보스 방에서 공략 처치 수를 채웠거나, 첫 처치한 층 보스를 오늘 다시 잡을 수 있고, 조우·이동 중 아님 (설계 4.2 · 5.4)
		public bool CanChallenge
		{
			get { return (canStartEncounter() == true && IsFloorBossRoom(_current.Data) == true) || canStartBossRetry() == true; }
		}

		// [도전] — 층 보스 조우 시작 (설계 4.2·5.1). 첫 처치한 방이면 재도전이다 — 누를 때 그날의 횟수를 쓴다 (설계 5.4).
		public void StartChallenge()
		{
			if (CanChallenge == false)
			{
				return;
			}

			if (FieldProgress.GetState(_current.Data.ID) != FieldRoomState.Cleared)
			{
				beginEncounter();
				return;
			}

			if (NetworkManager.Instance.IsLoggedIn == false)
			{
				FieldProgress.StartBossRetry(_current.Data, ProjectOne.Utils.DailyReset.GetResetDay());
				_bossRetry = true;
				_retryStartedAt = Time.realtimeSinceStartup;
				beginEncounter();
				return;
			}

			_retryStarting = true;
			_retryRoomId = _current.Data.ID;
			NetworkManager.Instance.RequestFieldBossRetryStart(_retryRoomId, onBossRetryStartResponse);
		}

		private void onBossRetryStartResponse(bool success, FieldBossRetryStartResponse data, string error)
		{
			if (this == null)
			{
				return;
			}

			_retryStarting = false;
			if (success == false || data == null)
			{
				// 서버가 이미 쓴 횟수라고 거절하면(앞 요청의 응답만 잃은 경우 등) 기기에도 오늘 쓴 것으로 남겨 [도전] 을 거둔다.
				Debug.LogWarning($"[FieldDirector] 층 보스 재도전 시작 실패: {error}");
				if (error != null && error.Contains(FieldRoomRules.BossRetryUnavailableError) == true)
				{
					FieldProgress.StartBossRetry(Table_FieldRoom.Get(_retryRoomId), ProjectOne.Utils.DailyReset.GetResetDay());
				}

				return;
			}

			// 횟수는 서버가 이미 썼다. 응답을 기다리는 사이 쓰러졌거나 방을 벗어났으면 조우를 열지 않는다.
			Table_FieldRoom.Row room = Table_FieldRoom.Get(_retryRoomId);
			FieldProgress.StartBossRetry(room, data.resetDay);
			if (_current == null || _current.Data.ID != _retryRoomId || _handlingDeath == true || _transitioning == true || isLockedDown() == true)
			{
				return;
			}

			_bossRetry = true;
			_retryStartedAt = Time.realtimeSinceStartup;
			beginEncounter();
		}

		// 재도전을 시작할 수 있는가 — 첫 처치한 층 보스 방에서 오늘 횟수가 남았고 조우·이동·사망 처리 중이 아니며 통로에 들어가 있지 않다
		private bool canStartBossRetry()
		{
			if (_current == null || isLockedDown() == true || _transitioning == true || _handlingDeath == true || _corridorDoor != null)
			{
				return false;
			}

			return IsFloorBossRoom(_current.Data) == true && FieldProgress.CanRetryBoss(_current.Data) == true;
		}

		// 공략 중인 방인가 — 클리어 전 방(제단 방 제외)
		private static bool isClearing(Table_FieldRoom.Row room)
		{
			return FieldRoomRules.HasClear(room) == true && FieldProgress.GetState(room.ID) == FieldRoomState.Open;
		}

		public static bool IsFloorBossRoom(Table_FieldRoom.Row room)
		{
			Table_FieldEncounter.Row encounter = Table_FieldEncounter.Get(room.EncounterID);
			return encounter != null && encounter.Type == FieldEncounterType.FloorBoss;
		}

		// 조우를 시작할 수 있는가 — 공략 처치 수를 채웠고 조우·이동·사망 처리 중이 아니며 통로에 들어가 있지 않다
		private bool canStartEncounter()
		{
			if (_current == null || isLockedDown() == true || _transitioning == true || _handlingDeath == true || _corridorDoor != null)
			{
				return false;
			}

			return isClearing(_current.Data) == true && FieldProgress.IsClearKillsDone(_current.Data) == true;
		}

		// 수호자 조우 시작 (설계 5.1)
		private void beginEncounter()
		{
			_encounter = Table_FieldEncounter.Get(_current.Data.EncounterID);
			if (_encounter == null)
			{
				Debug.LogError($"[FieldDirector] 방 {_current.Data.ID} 의 조우({_current.Data.EncounterID})가 없습니다.");
				return;
			}

			// 일반 몬스터를 걷어내고 조우 몬스터만 남긴다.
			MonsterSpawnManager.Instance.ClearAlive();
			_encounterRunning = true;
			_encounterSpawned = false;
			_encounterWave = 0;
			_encounterSpawnAt = Time.time + EncounterSpawnDelay;
			_encounterEndAt = 0f;
			refreshDoors();
			EventManager.Instance.Publish(new FieldEncounterChangedEvent(true));
		}

		// 화살표 — 그 문까지 걸어가서 민다. 넘어가는 규칙은 직접 걷는 것과 같다 (설계 7.1·8장).
		public void WalkToDoor(FieldDoor door)
		{
			if (CanLeave == false || _heroController == null || door == null || door.State != FieldDoorState.Open)
			{
				return;
			}

			_walkDoor = door;
			_heroController.WalkTo(door.Position + door.Inward * _hero.Radius, -door.Inward);
		}

		private void cancelWalk()
		{
			_walkDoor = null;
			if (_heroController != null)
			{
				_heroController.CancelWalk();
			}
		}

		private void passDoor(FieldDoor door)
		{
			if (door.State != FieldDoorState.Open)
			{
				return;
			}

			if (door == _exitDoor)
			{
				Table_Field.Row next = FieldRoomRules.FindNextField(_field);
				if (next != null && FieldProgress.IsOpen(next) == true)
				{
					// 씬이 내려갈 때까지 문을 다시 밀어도 반복하지 않는다.
					_transitioning = true;
					MapNavigator.EnterField(next.ID);
				}

				return;
			}

			Table_FieldRoom.Row target = FieldRoomRules.GetNeighbor(_current.Data, door.Bit);
			FieldRoom room;
			if (target == null || _rooms.TryGetValue(target.ID, out room) == false)
			{
				return;
			}

			FieldDoor arrival = room.GetDoor(FieldRoomRules.Opposite(door.Bit));
			changeRoomAsync(room, (arrival != null) ? arrival.ArrivalPosition : room.Center, _destroyCt).Forget();
		}

		// 이 층을 떠날 수 있는가 — 조우 · 제단 판 · 방 이동 · 사망 처리 중이면 불가 (월드 탭 이동, 설계 7.4)
		public bool CanLeave
		{
			get { return _current != null && isLockedDown() == false && _transitioning == false && _handlingDeath == false; }
		}

		// 지도 순간이동 — 방문한 방만, 조우·제단 판 중 불가 (설계 7.2)
		public bool CanTeleport(int roomId)
		{
			if (_current == null || isLockedDown() == true || _transitioning == true || _handlingDeath == true)
			{
				return false;
			}

			return roomId != _current.Data.ID && _rooms.ContainsKey(roomId) == true && FieldProgress.IsVisited(roomId) == true;
		}

		public void TeleportTo(int roomId)
		{
			if (CanTeleport(roomId) == false)
			{
				return;
			}

			FieldRoom room = _rooms[roomId];
			changeRoomAsync(room, room.Center, _destroyCt).Forget();
		}

		// 다음 층으로 가는 출구 문인가 (미니맵 색)
		public bool IsExitDoor(FieldDoor door)
		{
			return door != null && door == _exitDoor;
		}

		// ── 층 · 방 배치 ──────────────────────────────────────────────

		// 층의 방을 모두 띄워 격자 자리에 놓는다. 꺼 둔 채로 둔다.
		private async UniTask buildFloorAsync(CancellationToken ct)
		{
			releaseRooms();

			int spacing = Mathf.Max(_field.RoomSpacing, 1);
			Dictionary<int, Table_FieldRoom.Row>.Enumerator e = Table_FieldRoom.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_FieldRoom.Row row = e.Current.Value;
				if (row.FieldID != _field.ID)
				{
					continue;
				}

				GameObject go = await AddressableHelper.TryInstantiateAsync(row.Prefab, MapManager.Instance.ContainerRoot, false, ct);
				if (go == null)
				{
					Debug.LogWarning($"[FieldDirector] 방 프리펩을 찾지 못했습니다: {row.Prefab}");
					continue;
				}

				FieldRoom room = go.GetComponent<FieldRoom>();
				if (room == null)
				{
					Debug.LogError($"[FieldDirector] 방 프리펩에 FieldRoom 이 없습니다: {row.Prefab}");
					AddressableHelper.ReleaseInstance(go);
					continue;
				}

				// 격자 한 칸 안 가운데에 놓는다 — 칸 단위로 맞춰 타일 셀이 어긋나지 않게 한다.
				int offset = Mathf.Max(spacing - room.SizeCells, 0) / 2;
				Vector3 origin = new Vector3((row.X * spacing + offset) * FieldRoom.CellSize, (row.Y * spacing + offset) * FieldRoom.CellSize, 0f);
				room.Place(row, origin);
				go.SetActive(false);
				_rooms[row.ID] = room;
			}
		}

		// 씬이 내려갈 때 — Addressable 인스턴스 핸들을 직접 해제한다. 방의 자식인 NPC 를 먼저 걷는다.
		private void releaseRooms()
		{
			_npcs.Clear();

			Dictionary<int, FieldRoom>.Enumerator e = _rooms.GetEnumerator();
			while (e.MoveNext() == true)
			{
				FieldRoom room = e.Current.Value;
				if (room == null)
				{
					continue;
				}

				if (room == _current && MapManager.HasInstance == true)
				{
					MapManager.Instance.RemoveGrid(room.Grid);
				}

				AddressableHelper.ReleaseInstance(room.gameObject);
			}

			_rooms.Clear();
			_current = null;
		}

		// 지금 방을 바꾼다 — 지금 방과 이어진 방만 켜고, 셀 캐시에는 지금 방만 올린다.
		private void setCurrent(FieldRoom room, Vector2 arrival)
		{
			if (_current != null && _current != room)
			{
				MapManager.Instance.RemoveGrid(_current.Grid);
			}

			_current = room;
			_arrivalPos = arrival;

			Dictionary<int, FieldRoom>.Enumerator e = _rooms.GetEnumerator();
			while (e.MoveNext() == true)
			{
				FieldRoom other = e.Current.Value;
				bool on = other == room || FieldRoomRules.IsConnected(room.Data, other.Data) == true;
				other.gameObject.SetActive(on);
			}

			MapManager.Instance.AddGrid(room.Grid);
			_exitDoor = findExitDoor(room);

			// 들어온 문은 다시 그쪽으로 밀기 전까지 반응하지 않는다.
			_pushDoor = null;
			cancelWalk();

			_lastHeroCell = new Vector3Int(int.MinValue, int.MinValue, 0);
			resetBounty();
			collectSpawnRows(room.Data.NormalSpawnGroupIDs);
			refreshDoors();
			placeAltar(room);
		}

		// 최종 방에 다음 층이 있으면 데이터에 없는 변 하나를 출구로 쓴다 (설계 3.1).
		private FieldDoor findExitDoor(FieldRoom room)
		{
			if (room.Data.RoomType != FieldRoomType.Final || FieldRoomRules.FindNextField(_field) == null)
			{
				return null;
			}

			int[] order = { FieldRoomRules.DoorNorth, FieldRoomRules.DoorEast, FieldRoomRules.DoorWest, FieldRoomRules.DoorSouth };
			for (int i = 0; i < order.Length; i++)
			{
				if ((room.Data.Doors & order[i]) == 0)
				{
					FieldDoor door = room.GetDoor(order[i]);
					if (door != null)
					{
						return door;
					}
				}
			}

			return null;
		}

		// 문 표시 — 이웃이 잠겼거나 조우 중이면 잠김. 출구는 최종 방을 클리어하고 다음 층이 열려야 열린다.
		private void refreshDoors()
		{
			if (_current == null)
			{
				return;
			}

			FieldDoor[] doors = _current.Doors;
			for (int i = 0; i < doors.Length; i++)
			{
				FieldDoor door = doors[i];
				if (door == _exitDoor)
				{
					// 다음 층이 아직 열리지 않았으면 잠김 — 화살표로 걸어가다 벽을 계속 미는 일이 없게
					bool cleared = FieldProgress.GetState(_current.Data.ID) == FieldRoomState.Cleared;
					Table_Field.Row next = FieldRoomRules.FindNextField(_field);
					bool nextOpen = next != null && FieldProgress.IsOpen(next) == true;
					door.SetState((cleared == true && nextOpen == true && isLockedDown() == false) ? FieldDoorState.Open : FieldDoorState.Locked);
					continue;
				}

				Table_FieldRoom.Row neighbor = FieldRoomRules.GetNeighbor(_current.Data, door.Bit);
				if (neighbor == null)
				{
					door.SetState(FieldDoorState.Hidden);
				}
				else if (isLockedDown() == true || FieldProgress.GetState(neighbor.ID) == FieldRoomState.Locked)
				{
					door.SetState(FieldDoorState.Locked);
				}
				else
				{
					door.SetState(FieldDoorState.Open);
				}
			}

			// 걸어가던 문이 잠기면(조우 · 제단 시작) 그만 걷는다.
			if (_walkDoor != null && _walkDoor.State != FieldDoorState.Open)
			{
				cancelWalk();
			}
		}

		// 방에 섰다 — 방문 기록(서버에는 다음 정산에 실린다) + 첫 스폰 대기 + HUD 갱신
		private void enterRoom(FieldRoom room)
		{
			FieldProgress.Enter(room.Data);
			_nextSpawnAt = Time.time + FirstSpawnDelay;
			EventManager.Instance.Publish(new FieldRoomEnteredEvent(_field.ID, room.Data.ID));
		}

		// 페이드(그동안 유닛 정지) → 방을 바꾸고 히어로를 세운다 → 페이드 해제.
		private async UniTaskVoid changeRoomAsync(FieldRoom room, Vector2 arrival, CancellationToken ct)
		{
			_transitioning = true;
			float fade = _moveTuning.FadeSeconds * 0.5f;
			setUnitsRunning(false);
			EventManager.Instance.Publish(new FieldFadeEvent(true, fade));
			await UniTask.Delay(TimeSpan.FromSeconds(fade), DelayType.DeltaTime, PlayerLoopTiming.Update, ct);

			DropManager.Instance.CollectAllRewardDrops();
			MonsterSpawnManager.Instance.ClearAlive();

			setCurrent(room, arrival);
			moveHero(arrival);
			enterRoom(room);

			setUnitsRunning(true);
			EventManager.Instance.Publish(new FieldFadeEvent(false, fade));
			_transitioning = false;
		}

		// 유닛 이동·AI 를 멈추거나 다시 돌린다 — timeScale 은 팝업·재연결 처리와 겹치므로 쓰지 않는다.
		private static void setUnitsRunning(bool running)
		{
			if (UnitManager.HasInstance == true)
			{
				UnitManager.Instance.enabled = running;
			}
		}

		private void moveHero(Vector2 pos)
		{
			if (_hero == null)
			{
				return;
			}

			_hero.transform.position = pos;
			_lastHeroCell = new Vector3Int(int.MinValue, int.MinValue, 0);

			// 자리가 바뀌어 카메라가 이전 자리에서 끌려오지 않게 즉시 붙인다.
			CameraManager.Instance.SetFollowTarget(_hero.transform);
		}

		private void onProgressChanged(FieldProgressChangedEvent e)
		{
			refreshDoors();
		}

		// ── 매 프레임 ─────────────────────────────────────────────────

		private void Update()
		{
			if (_field == null || _current == null || _hero == null || _hero.IsDead == true || _transitioning == true)
			{
				return;
			}

			Vector2 pos = _hero.transform.position;
			bakeHeroCell(_current.Grid, pos);
			updateDoorPush();
			updateCorridor();
			if (_transitioning == true)
			{
				return;
			}

			if (_encounterRunning == true)
			{
				updateEncounter();
				return;
			}

			if (_altarRunning == true)
			{
				updateAltar();
				return;
			}

			// 공략 처치 수를 채우면 수호자 조우가 이어서 시작된다. 층 보스는 [도전] 을 기다린다 (설계 4.2).
			if (canStartEncounter() == true && IsFloorBossRoom(_current.Data) == false)
			{
				beginEncounter();
				return;
			}

			updateAltarZone();
			updateSpawn(pos);
			updateBounty(pos);
			tryClaimBox();
		}

		// 열린 문에 닿은 채 유저가 그쪽으로 계속 밀면 넘어간다 (설계 7.1). 잠긴 문이면 미는 동안 한 번 안내한다.
		private void updateDoorPush()
		{
			FieldDoor door = findPushedDoor();
			if (door != _pushDoor)
			{
				_pushDoor = door;
				_pushTime = 0f;
				_pushAlerted = false;
			}

			// 움직일 수 없는 동안(기절 · 돌진)은 시간을 세지 않는다.
			if (door == null || _hero.Mover.MoveEnabled == false)
			{
				return;
			}

			_pushTime += Time.deltaTime;
			if (_pushTime < _moveTuning.DoorPushSeconds)
			{
				return;
			}

			_pushTime = 0f;
			if (door.State == FieldDoorState.Open)
			{
				passDoor(door);
				return;
			}

			if (_pushAlerted == false)
			{
				_pushAlerted = true;
				UIManager.Instance.ShowAlertMessage(Loc.Get(Localization.Hud_LockedRoom));
			}
		}

		private FieldDoor findPushedDoor()
		{
			if (_hero.IsManualMoving == false)
			{
				return null;
			}

			Vector2 pos = _hero.HitCenter;
			float depth = _hero.Radius + _moveTuning.DoorTouchGap;
			FieldDoor[] doors = _current.Doors;
			for (int i = 0; i < doors.Length; i++)
			{
				FieldDoor door = doors[i];
				// 통로 있는 열린 문은 updateCorridor 가 넘긴다.
				bool target = door.State == FieldDoorState.Locked || (door.State == FieldDoorState.Open && door.HasCorridor == false);
				if (target == true && isPushing(door, pos, depth) == true)
				{
					return door;
				}
			}

			return null;
		}

		private bool isPushing(FieldDoor door, Vector2 pos, float depth)
		{
			return door.IsTouching(pos, depth) == true && Vector2.Angle(_hero.ManualMove, -door.Inward) <= _moveTuning.DoorPushAngle;
		}

		// 문 통로 — 유저가 열린 문 쪽으로 밀 때만 통로 셀에 들어갈 수 있다. 들어가면 손을 떼도 끝까지 걸어가 넘어간다.
		private void updateCorridor()
		{
			if (_transitioning == true)
			{
				return;
			}

			Vector2 pos = _hero.HitCenter;
			float outward = 0f;
			FieldDoor inside = null;
			FieldDoor[] doors = _current.Doors;
			for (int i = 0; i < doors.Length; i++)
			{
				if (doors[i].InCorridor(pos, out outward) == true)
				{
					inside = doors[i];
					break;
				}
			}

			_corridorDoor = inside;
			bool pass = inside != null;
			if (pass == false && _hero.IsManualMoving == true)
			{
				float depth = _hero.Radius + _moveTuning.DoorTouchGap;
				for (int i = 0; i < doors.Length; i++)
				{
					if (doors[i].HasCorridor == true && doors[i].State == FieldDoorState.Open && isPushing(doors[i], pos, depth) == true)
					{
						pass = true;
						break;
					}
				}
			}

			_hero.Mover.SetPassGate(pass);
			if (inside == null)
			{
				return;
			}

			if (outward >= inside.CorridorLength - _hero.Radius - FieldRoom.CellSize * 0.25f)
			{
				passDoor(inside);
				return;
			}

			// 손을 뗐으면 끝까지 대신 걷는다. 반대쪽으로 밀면 직접 조작이 이겨 되돌아 나온다.
			if (_hero.IsManualMoving == false && _heroController != null)
			{
				_heroController.WalkTo(inside.Position - inside.Inward * inside.CorridorLength, -inside.Inward);
			}
		}

		// ── 몬스터 보충 (설계 9장) ────────────────────────────────────

		// 보충 후보를 모은다 — 방의 일반 스폰 그룹, 제단 판 중에는 제단 스폰 그룹.
		private void collectSpawnRows(int[] groups)
		{
			_normalRows.Clear();
			_normalWeight = 0;
			_refillRows.Clear();
			for (int g = 0; g < groups.Length; g++)
			{
				IReadOnlyList<Table_MonsterSpawn.Row> rows = MonsterCatalog.GetSpawnGroup(groups[g]);
				for (int i = 0; i < rows.Count; i++)
				{
					if (rows[i].MonsterID <= 0)
					{
						continue;
					}

					_normalRows.Add(rows[i]);
					_normalWeight += Mathf.Max(rows[i].Count, 1);
				}
			}
		}

		// 동시 수가 모자라면 보충 간격마다 하나씩 꺼낸다. 가끔 정예 무리가 통째로 나온다.
		// 공략 중에는 남은 처치 수만큼만 나온다(보충 없음). 층 보스를 기다리는 동안은 사냥처럼 보충한다 (설계 9장).
		private void updateSpawn(Vector2 heroPos)
		{
			Table_FieldRoom.Row data = _current.Data;
			if (Time.time < _nextSpawnAt || MonsterSpawnManager.Instance.ActiveCount >= data.MaxAlive)
			{
				return;
			}

			// 공략 중 더 내보낼 수 있는 수 — 공략이 아니면 제한 없음
			int remaining = int.MaxValue;
			if (isClearing(data) == true && FieldProgress.IsClearKillsDone(data) == false)
			{
				remaining = data.ClearKillCount - FieldProgress.GetClearKills(data.ID) - MonsterSpawnManager.Instance.ActiveCount;
				if (remaining <= 0)
				{
					return;
				}
			}

			_nextSpawnAt = Time.time + Mathf.Max(data.RefillSeconds, 0.1f);
			Vector2 point = pickSpawnPoint(heroPos, -1);

			// 방 변이 — 클리어한 변이 방에서만 건다. 날짜가 바뀌거나 방을 클리어하면 다음 스폰부터 반영된다(설계 4.7).
			_spawnMutation = FieldProgress.GetActiveMutation(data);
			int[] eliteGroups = data.EliteSpawnGroupIDs;
			int eliteChance = data.EliteChance;
			Table_RoomMutation.Row eliteEffect = RoomMutationRules.FindEffect(_spawnMutation, RoomMutationEffect.EliteRate);
			if (eliteEffect != null)
			{
				RoomMutationRules.TryGetEliteSpawn(data, eliteEffect, out eliteGroups, out eliteChance);
			}

			// 정예 무리는 통째로 나온다 — 공략 중 남은 수를 넘으면 이번에는 일반 몬스터로 대신한다.
			if (eliteGroups != null && eliteGroups.Length > 0 && UnityEngine.Random.Range(0, 100) < eliteChance)
			{
				int eliteGroup = eliteGroups[UnityEngine.Random.Range(0, eliteGroups.Length)];
				if (countGroup(eliteGroup) <= remaining)
				{
					spawnGroup(eliteGroup, point);
					_spawnMutation = null;
					return;
				}
			}

			Table_MonsterSpawn.Row row = pickNormalRow();
			if (row != null)
			{
				spawnOne(row, point);
			}

			_spawnMutation = null;
		}

		// 죽은 종류가 있으면 그것으로 채우고, 없으면(처음 채울 때) 비율대로 굴린다.
		private Table_MonsterSpawn.Row pickNormalRow()
		{
			if (_refillRows.Count > 0)
			{
				return _refillRows.Dequeue();
			}

			if (_normalWeight <= 0)
			{
				return null;
			}

			int roll = UnityEngine.Random.Range(0, _normalWeight);
			for (int i = 0; i < _normalRows.Count; i++)
			{
				roll -= Mathf.Max(_normalRows[i].Count, 1);
				if (roll < 0)
				{
					return _normalRows[i];
				}
			}

			return _normalRows[_normalRows.Count - 1];
		}

		// 죽은 몬스터가 보충 후보에 있으면 그 종류를 보충 대기열에 넣는다. 같은 몬스터 행이 여럿이면 비율대로 고른다.
		private void queueRefill(int monsterId)
		{
			int weight = 0;
			for (int i = 0; i < _normalRows.Count; i++)
			{
				if (_normalRows[i].MonsterID == monsterId)
				{
					weight += Mathf.Max(_normalRows[i].Count, 1);
				}
			}

			if (weight <= 0)
			{
				return;
			}

			int roll = UnityEngine.Random.Range(0, weight);
			for (int i = 0; i < _normalRows.Count; i++)
			{
				if (_normalRows[i].MonsterID != monsterId)
				{
					continue;
				}

				roll -= Mathf.Max(_normalRows[i].Count, 1);
				if (roll < 0)
				{
					// 동시 수보다 많이 쌓일 일은 없지만, 조우 처치까지 들어오므로 오래된 것부터 버린다. 제단 판 중에는 제단 동시 수가 기준이다.
					int limit = 1;
					if (_altarRunning == true && _altar != null)
					{
						limit = Mathf.Max(_altar.MaxAlive, 1);
					}
					else if (_current != null)
					{
						limit = Mathf.Max(_current.Data.MaxAlive, 1);
					}

					while (_refillRows.Count >= limit)
					{
						_refillRows.Dequeue();
					}

					_refillRows.Enqueue(_normalRows[i]);
					return;
				}
			}
		}

		// 스폰 지점 — index 가 0 이상이면 그 순번(매복 방향), 아니면 히어로에게서 떨어진 지점 중 무작위.
		private Vector2 pickSpawnPoint(Vector2 heroPos, int index)
		{
			Transform[] points = _current.SpawnPoints;
			if (points == null || points.Length == 0)
			{
				return _current.Center;
			}

			if (index >= 0)
			{
				return points[index % points.Length].position;
			}

			int start = UnityEngine.Random.Range(0, points.Length);
			for (int i = 0; i < points.Length; i++)
			{
				Vector2 p = points[(start + i) % points.Length].position;
				if ((p - heroPos).sqrMagnitude >= SpawnMinHeroDistance * SpawnMinHeroDistance)
				{
					return p;
				}
			}

			return points[start].position;
		}

		private void spawnGroup(int groupId, Vector2 center)
		{
			IReadOnlyList<Table_MonsterSpawn.Row> rows = MonsterCatalog.GetSpawnGroup(groupId);
			for (int i = 0; i < rows.Count; i++)
			{
				if (rows[i].MonsterID <= 0)
				{
					continue;
				}

				int count = Mathf.Max(rows[i].Count, 1);
				for (int n = 0; n < count; n++)
				{
					spawnOne(rows[i], center);
				}
			}
		}

		// 무리 하나가 내보내는 마릿수 (spawnGroup 과 같은 셈)
		private static int countGroup(int groupId)
		{
			IReadOnlyList<Table_MonsterSpawn.Row> rows = MonsterCatalog.GetSpawnGroup(groupId);
			int total = 0;
			for (int i = 0; i < rows.Count; i++)
			{
				if (rows[i].MonsterID > 0)
				{
					total += Mathf.Max(rows[i].Count, 1);
				}
			}

			return total;
		}

		private void spawnOne(Table_MonsterSpawn.Row row, Vector2 center)
		{
			Vector2 offset = UnityEngine.Random.insideUnitCircle * SpawnScatter;
			Vector2 scattered = clampInsideRoom(center + offset, SpawnUnitRadius);
			Vector3 desired = new Vector3(scattered.x, scattered.y, 0f);
			Vector3 spawnPos = MapManager.Instance.ResolveSpawnPosition(desired, SpawnUnitRadius);
			spawnChaserAsync(row.MonsterID, spawnLevel(), spawnPos, row.RewardGroupID, _spawnMutation).Forget();
		}

		// 흩뿌린 지점을 테두리 벽 한 칸 안쪽으로 자른다 — 방 밖 좌표는 어느 격자에도 속하지 않아 벽 보정을 받지 못한다
		private Vector2 clampInsideRoom(Vector2 pos, float radius)
		{
			if (_current == null)
			{
				return pos;
			}

			float inset = FieldRoom.CellSize + radius;
			Vector2 min = _current.WorldMin + new Vector2(inset, inset);
			Vector2 max = _current.WorldMax - new Vector2(inset, inset);
			return new Vector2(Mathf.Clamp(pos.x, min.x, max.x), Mathf.Clamp(pos.y, min.y, max.y));
		}

		// 방 몬스터는 스폰 위치·감지 거리와 무관하게 히어로를 찾아온다 — 넓은 방에서 멀리 나온 몬스터가 서 있지 않게
		private async UniTaskVoid spawnChaserAsync(int monsterId, int level, Vector3 pos, int rewardGroupId, RoomMutation mutation)
		{
			Monster monster = await MonsterSpawnManager.Instance.SpawnOneShotAsync(monsterId, level, pos, rewardGroupId);
			if (monster != null && mutation != null)
			{
				monster.SetMutation(mutation);
			}

			if (monster != null && monster.Brain != null)
			{
				monster.Brain.Blackboard.ChaseAnywhere = true;
			}
		}

		// ── 플로우필드 ────────────────────────────────────────────────

		private void bakeHeroCell(TilemapGrid grid, Vector2 pos)
		{
			if (grid == null)
			{
				return;
			}

			Vector3Int cell = grid.WorldToCell(pos);
			if (cell == _lastHeroCell)
			{
				return;
			}

			_lastHeroCell = cell;
			grid.BakeFlowField(pos);
		}

		// ── 방 게이지 / 바인딩 보상 (설계 4장) ─────────────────────────

		private void onMonsterKill(MonsterKillEvent e)
		{
			// 수배 몬스터는 방 게이지를 주지 않는다 — 처치는 수배 정산으로 보낸다.
			if (e.IsBounty == true)
			{
				onBountyKilled();
				return;
			}

			if (_altarRunning == true)
			{
				onAltarKill(e);
				return;
			}

			// 로딩 화면 뒤의 처치는 서버에 정산되지 않는다(MonsterKillReward 와 같은 규칙).
			if (_current == null || _encounterRunning == true || FieldSessionRotation.IsWaiting == true)
			{
				return;
			}

			Table_Monster.Row monster = Table_Monster.Get(e.MonsterID);
			if (monster == null)
			{
				return;
			}

			FieldProgress.AddGauge(_current.Data, FieldRoomRules.GaugeFor(_current.Data, monster.MonsterType));
		}

		// 클리어한 방의 게이지가 차면 바인딩 보상 상자를 연다.
		// 서버 정산 중이면 상자를 마지막 처치에 실어 시드로 굴린다 — 서버가 그 처치를 정산할 때 같은 보상을 준다.
		private void tryClaimBox()
		{
			Table_FieldRoom.Row room = _current.Data;
			if (FieldProgress.GetState(room.ID) != FieldRoomState.Cleared || FieldProgress.IsGaugeFull(room) == false)
			{
				return;
			}

			FieldKillLedger ledger = FieldKillLedger.Instance;
			IRandomSource rng = ProjectOne.Utils.UnityRandomSource.Instance;
			int killIndex = -1;
			int firstRewardIndex = 0;
			if (ledger.IsActive == true)
			{
				// 실을 처치가 없으면(방금 전송했거나 막 들어온 방) 다음 처치까지 기다린다.
				if (ledger.TryOpenBox(room.ID, ProjectOne.Utils.DailyReset.GetResetDay(), out killIndex, out int ordinal, out firstRewardIndex) == false)
				{
					return;
				}

				rng = FieldBoxRules.CreateRandom(ledger.Seed, killIndex, room.ID, ordinal);
			}

			// 배율은 오늘의 방 변이로 정한다 — 게이지와 무관하다.
			int permille = RoomMutationRules.GetRewardPermille(FieldProgress.GetActiveMutation(room));
			FieldProgress.TryClaimBound(room);

			_granted.Clear();
			RewardGranter.RollWith(room.BoundRewardGroupID, 0, permille, rng, _granted);
			if (killIndex >= 0)
			{
				for (int i = 0; i < _granted.Count; i++)
				{
					if (_granted[i].equipment != null)
					{
						_granted[i].equipment.uid = EquipmentUid.ForFieldDrop(ledger.Epoch, killIndex, firstRewardIndex + i);
					}
				}

				ledger.AddBoxRewards(killIndex, _granted.Count);
			}

			for (int i = 0; i < _granted.Count; i++)
			{
				if (_granted[i].isJackpot == true)
				{
					EventManager.Instance.Publish(new JackpotDropEvent(_granted[i], _hero.CachedPos));
					ledger.MarkUrgent(killIndex);
				}
			}

			// 저장은 지급한 뒤에 한다 — 저장 공간이 없어 실패해도 보상은 받는다.
			RewardGranter.ApplyAll(_granted, true);
			ledger.SaveIfDirty();
		}

		// ── 수호자 조우 (설계 5장) ─────────────────────────────────────

		private void updateEncounter()
		{
			if (_clearRequesting == true || Time.time < _encounterSpawnAt)
			{
				return;
			}

			FieldEncounterType type = _encounter.Type;
			int[] groups = _encounter.SpawnGroupIDs;

			if (_encounterSpawned == false)
			{
				_encounterSpawned = true;
				if (type == FieldEncounterType.Survival)
				{
					_encounterEndAt = Time.time + Mathf.Max(_encounter.TimeLimit, 1f);
				}
				else if (type == FieldEncounterType.Ambush)
				{
					spawnWave(0);
				}
				else
				{
					for (int i = 0; i < groups.Length; i++)
					{
						spawnGroup(groups[i], pickSpawnPoint(_hero.CachedPos, -1));
					}
				}

				return;
			}

			if (type == FieldEncounterType.Survival)
			{
				// 제한 시간 동안 버틴다 — 몬스터는 방의 동시 수까지 계속 보충된다.
				if (Time.time >= _encounterEndAt)
				{
					MonsterSpawnManager.Instance.ClearAlive();
					winEncounter();
					return;
				}

				if (Time.time >= _nextSpawnAt && MonsterSpawnManager.Instance.ActiveCount < _current.Data.MaxAlive && groups.Length > 0)
				{
					_nextSpawnAt = Time.time + Mathf.Max(_current.Data.RefillSeconds, 0.1f);
					spawnGroup(groups[UnityEngine.Random.Range(0, groups.Length)], pickSpawnPoint(_hero.CachedPos, -1));
				}

				return;
			}

			if (MonsterSpawnManager.Instance.ActiveCount > 0)
			{
				return;
			}

			// 매복 — 웨이브마다 다른 방향에서 나온다.
			if (type == FieldEncounterType.Ambush && _encounterWave + 1 < groups.Length)
			{
				spawnWave(_encounterWave + 1);
				return;
			}

			winEncounter();
		}

		private void spawnWave(int wave)
		{
			_encounterWave = wave;
			int[] groups = _encounter.SpawnGroupIDs;
			if (wave < groups.Length)
			{
				spawnGroup(groups[wave], pickSpawnPoint(_hero.CachedPos, wave * 2));
			}
		}

		private void winEncounter()
		{
			_clearRequesting = true;
			DropManager.Instance.CollectAllRewardDrops();

			if (_bossRetry == true)
			{
				winBossRetry();
				return;
			}

			if (NetworkManager.Instance.IsLoggedIn == false)
			{
				Table_FieldRoom.Row room = _current.Data;
				if (FieldProgress.TryClearLocal(room) == true)
				{
					_granted.Clear();
					RewardGranter.Grant(room.FirstRewardGroupID, RewardContext.DungeonClear, _granted);
				}

				endEncounter();
				return;
			}

			NetworkManager.Instance.RequestFieldRoomClear(_current.Data.ID, onClearResponse);
		}

		private void onClearResponse(bool success, FieldRoomClearResponse data, string error)
		{
			if (this == null)
			{
				return;
			}

			if (success == false || data == null)
			{
				Debug.LogWarning($"[FieldDirector] 최초 클리어 정산 실패 — {RetrySeconds}초 뒤 재시도: {error}");
				retryClearAsync(_destroyCt).Forget();
				return;
			}

			_granted.Clear();
			RewardGranter.FromServer(data.rewards, data.equipments, _granted);
			RewardGranter.ApplyAll(_granted, true);
			if (data.rooms != null)
			{
				for (int i = 0; i < data.rooms.Length; i++)
				{
					FieldProgress.SetRoom(data.rooms[i]);
				}
			}

			FieldProgress.SetHuntRoom(_current.Data.ID);
			endEncounter();
		}

		// 재도전 승리 — 조우는 바로 끝내고 정산은 따로 보낸다. 정산을 기다리는 동안 쓰러져도 이긴 판의 보상은 받는다.
		private void winBossRetry()
		{
			_retryRoomId = _current.Data.ID;
			_retryClaimTries = 0;
			_retryClaiming = true;
			endEncounter();
			claimBossRetryAsync(_destroyCt).Forget();
		}

		// 서버는 시작하고 최소 전투 시간이 지나지 않은 승리를 받지 않는다 — 빨리 잡았으면 남은 시간만큼 기다렸다가 정산한다.
		// 로그인하지 않았으면 기기에서 바로 준다.
		private async UniTaskVoid claimBossRetryAsync(CancellationToken ct)
		{
			float wait = _retryStartedAt + FieldRoomRules.MinBossRetrySeconds + 1f - Time.realtimeSinceStartup;
			if (wait > 0f)
			{
				await UniTask.Delay(TimeSpan.FromSeconds(wait), DelayType.Realtime, PlayerLoopTiming.Update, ct);
			}

			Table_FieldRoom.Row room = Table_FieldRoom.Get(_retryRoomId);
			if (NetworkManager.Instance.IsLoggedIn == false)
			{
				if (FieldProgress.ClaimBossRetry(room) == true)
				{
					_granted.Clear();
					RewardGranter.Grant(room.RetryRewardGroupID, RewardContext.DungeonClear, _granted);
				}

				endBossRetryClaim();
				return;
			}

			NetworkManager.Instance.RequestFieldBossRetry(_retryRoomId, onBossRetryResponse);
		}

		private void endBossRetryClaim()
		{
			_retryClaiming = false;
			refreshDoors();
		}

		// 재도전 정산이 실패하면 몇 번만 다시 보낸다 — 횟수는 시작 때 이미 썼으니 통신 실패로 보상을 잃지 않게 한다.
		// 서버가 보상 수령을 기록하므로 다시 보내도 두 번 받지 않는다. 보상을 이미 받았거나 이틀이 지난 판이면 계속 실패하므로 그만둔다.
		private void onBossRetryResponse(bool success, FieldBossRetryResponse data, string error)
		{
			if (this == null)
			{
				return;
			}

			if (success == false || data == null)
			{
				Debug.LogWarning($"[FieldDirector] 층 보스 재도전 정산 실패: {error}");
				if (_retryClaimTries < MaxRetryClaimTries)
				{
					_retryClaimTries++;
					resendBossRetryAsync(_destroyCt).Forget();
					return;
				}

				endBossRetryClaim();
				return;
			}

			_granted.Clear();
			RewardGranter.FromServer(data.rewards, data.equipments, _granted);
			RewardGranter.ApplyAll(_granted, true);
			FieldProgress.ClaimBossRetry(Table_FieldRoom.Get(_retryRoomId));
			endBossRetryClaim();
		}

		private async UniTaskVoid resendBossRetryAsync(CancellationToken ct)
		{
			await UniTask.Delay(TimeSpan.FromSeconds(RetrySeconds), DelayType.DeltaTime, PlayerLoopTiming.Update, ct);
			NetworkManager.Instance.RequestFieldBossRetry(_retryRoomId, onBossRetryResponse);
		}

		private async UniTaskVoid retryClearAsync(CancellationToken ct)
		{
			await UniTask.Delay(TimeSpan.FromSeconds(RetrySeconds), DelayType.DeltaTime, PlayerLoopTiming.Update, ct);
			if (_encounterRunning == true && _current != null)
			{
				NetworkManager.Instance.RequestFieldRoomClear(_current.Data.ID, onClearResponse);
			}
		}

		// 클리어 뒤 조용한 시간이 지나면 그 방에서 사냥이 시작된다 (설계 4.2).
		private void endEncounter()
		{
			_clearRequesting = false;
			_encounterRunning = false;
			_bossRetry = false;
			_encounter = null;
			_nextSpawnAt = Time.time + _moveTuning.ClearQuietSeconds;
			refreshDoors();
			EventManager.Instance.Publish(new FieldEncounterChangedEvent(false));
		}

		// ── 사망 (설계 4.5) ───────────────────────────────────────────

		private void onUnitDied(UnitDiedEvent evt)
		{
			if (evt.UnitType == UnitType.Monster)
			{
				queueRefill(evt.TableID);
				return;
			}

			if (evt.UnitType != UnitType.Hero || _handlingDeath == true || _current == null)
			{
				return;
			}

			_handlingDeath = true;
			if (_altarRunning == true)
			{
				handleAltarDeathAsync(_destroyCt).Forget();
				return;
			}

			handleDeathAsync(_destroyCt).Forget();
		}

		// 사냥 중 사망은 게이지 -20% 후 같은 방 입구에서 부활한다.
		// 공략 중 사망 · 수호자 · 층 보스 패배는 그 방의 공략을 처음부터로 돌리고 마지막 사냥터에서 부활한다 (설계 4.5).
		private async UniTaskVoid handleDeathAsync(CancellationToken ct)
		{
			bool encounter = _encounterRunning;
			bool bossRetry = _bossRetry;
			Table_FieldRoom.Row room = _current.Data;
			bool clearing = isClearing(room);

			// 공략을 처음부터 하는 것은 클라만 한다. 사냥 중 사망(게이지 -20%)은 다음 정산에 실어 서버도 깎는다.
			// 층 보스 재도전 패배는 사냥 중 사망이 아니다 — 게이지를 깎지 않고 그 방에서 부활한다 (설계 4.5).
			if (bossRetry == false)
			{
				FieldProgress.ApplyFail(room);
				if (clearing == false && NetworkManager.Instance.IsLoggedIn == true)
				{
					FieldKillLedger.Instance.RecordDeath(room.ID);
				}
			}

			// 연출은 timeScale 1 에서 돈다 — 0 이면 사망 애니메이션도 카메라 줌도 멈춘다.
			await DeathSequence.PlayAsync(ct);

			// 방치 모드에서는 누를 사람이 없다 — 묻지 않고 부활해 사냥을 이어 간다.
			if (UIManager.Instance.IsIdleMode == false)
			{
				ContinuePopupData data;
				if (bossRetry == true)
				{
					data = ContinuePopupData.ForBossRetryDefeat();
				}
				else if (clearing == true)
				{
					data = ContinuePopupData.ForClearDefeat(encounter);
				}
				else
				{
					data = ContinuePopupData.ForFieldDeath();
				}

				await ContinuePopup.ShowPausedAsync(data, ct);
			}

			MonsterSpawnManager.Instance.ClearAlive();
			if (encounter == true)
			{
				_clearRequesting = false;
				_encounterRunning = false;
				_bossRetry = false;
				_encounter = null;
				EventManager.Instance.Publish(new FieldEncounterChangedEvent(false));
			}

			if (clearing == true)
			{
				revive();
				DeathSequence.ResetZoom();
				_handlingDeath = false;
				returnToHuntRoom();
				return;
			}

			moveHero(_arrivalPos);
			revive();
			DeathSequence.ResetZoom();
			refreshDoors();
			_nextSpawnAt = Time.time + FirstSpawnDelay;
			_handlingDeath = false;
		}

		// 마지막 사냥터 가운데로 간다. 사냥터가 없으면 이 층 시작 방이다. 다른 층이면 로딩을 거친다 (설계 4.5·7.5).
		private void returnToHuntRoom()
		{
			Table_FieldRoom.Row hunt = Table_FieldRoom.Get(FieldProgress.GetHuntRoomId());
			if (hunt == null)
			{
				hunt = FieldRoomRules.FindStartRoom(_field.ID);
			}

			if (hunt != null && hunt.FieldID != _field.ID)
			{
				_transitioning = true;
				MapNavigator.EnterField(hunt.FieldID, hunt.ID);
				return;
			}

			FieldRoom target;
			if (hunt == null || _rooms.TryGetValue(hunt.ID, out target) == false)
			{
				Debug.LogError($"[FieldDirector] 층 {_field.ID} 에 돌아갈 방이 없습니다.");
				target = _current;
			}

			if (target != _current)
			{
				changeRoomAsync(target, target.Center, _destroyCt).Forget();
				return;
			}

			// 사냥터가 없는 첫 방 — 가운데에서 공략을 다시 한다.
			_arrivalPos = target.Center;
			moveHero(target.Center);
			refreshDoors();
			enterRoom(target);
		}

		// UnitSpawnedEvent 를 다시 발행해야 카메라·조이스틱이 대상을 새로 잡는다 (DungeonDirector.reviveHeroes 와 같은 규약).
		private void revive()
		{
			if (_hero == null)
			{
				return;
			}

			Vector3 pos = _hero.transform.position;
			_hero.OnSpawnReset(pos);
			_lastHeroCell = new Vector3Int(int.MinValue, int.MinValue, 0);

			EventManager.Instance.Publish(new UnitSpawnedEvent(_hero, UnitType.Hero, _hero.GetID(), 0));
		}
	}
}
