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
using ProjectOne.Resources;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.UI;
using ProjectOne.Unit;
using ProjectOne.UserData;

namespace ProjectOne.Field
{
	// 필드 씬의 오케스트레이터 — 층의 격자 방 (월드진행 설계 3~5·7·9장).
	//
	//   층       : 들어갈 때 그 층의 방을 모두 격자 자리에 띄운다. 지금 방과 문으로 이어진 방만 켜 둔다.
	//   방       : 머무는 동안 몬스터가 계속 보충된다. 처치로 방 게이지가 찬다.
	//              클리어 전 — 100% 에서 멈추고 [도전] 을 기다린다. 클리어 후 — 한 바퀴마다 바인딩 보상.
	//   이동     : 유저만 한다. 문 구역에 서면 이동 버튼(HUD) → MoveThroughDoor, 지도 → TeleportTo(방문한 방만).
	//   조우     : [도전] → StartChallenge. 이기면 클리어 + 연결된 방 열림, 지면 게이지 50%. 조우 중에는 문·순간이동이 잠긴다.
	//   사망     : 그 방 입구에서 부활, 방 게이지 -20%.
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

		// [도전] 을 누른 뒤 조우 몬스터가 나오기까지(초)
		private const float EncounterSpawnDelay = 1f;

		// 서버 요청이 실패하면 이만큼 뒤에 다시 시도한다
		private const float RetrySeconds = 3f;

		// 방 이동 페이드 시간(초) — MainHud.uss 의 .field-fade 전환 시간과 같아야 한다.
		private const float FadeSeconds = 0.25f;

		private static FieldDirector _instance;

		private Table_Field.Row _field;
		private Hero _hero;

		// 이 층의 방 — 방 ID 로
		private readonly Dictionary<int, FieldRoom> _rooms = new Dictionary<int, FieldRoom>(16);
		private FieldRoom _current;

		// 다음 층으로 가는 출구 문 — 최종 방에서 데이터에 없는 변 하나를 쓴다
		private FieldDoor _exitDoor;

		// 히어로가 서 있는 문 구역
		private FieldDoor _zoneDoor;

		// 히어로가 이 방에 들어선 자리 — 사망하면 여기서 부활한다
		private Vector2 _arrivalPos;

		private float _nextSpawnAt;

		// 지금 꺼내는 방 사냥 몬스터에 걸 방 변이 — updateSpawn 안에서만 값이 있다(조우 · 제단 스폰에는 걸지 않는다).
		private RoomMutation _spawnMutation;

		// 일반 스폰 후보 (몬스터 ID, 레벨 무관) — 방이 바뀔 때 다시 모은다
		private readonly List<Table_MonsterSpawn.Row> _normalRows = new List<Table_MonsterSpawn.Row>(8);
		private int _normalWeight;

		// ── 조우 ──
		private Table_FieldEncounter.Row _encounter;
		private bool _encounterRunning;
		private bool _encounterSpawned;
		private float _encounterSpawnAt;
		private float _encounterEndAt;
		private int _encounterWave;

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

			// 이전 씬(마을·던전)의 유닛을 먼저 걷어낸다 — 아래에서 히어로를 새로 스폰한다.
			GameplaySceneSetup.ClearGameplayUnits();

			// 카메라 리그는 씬과 함께 파괴된다. 없으면 vcam 이 없어 화면이 히어로를 따라가지 않는다.
			await GameplaySceneSetup.EnsureCameraAsync(ct);

			await buildFloorAsync(ct);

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
			enterRoom(room);
		}

		// ── 외부 진입점 (HUD) ─────────────────────────────────────────

		// [도전] 을 누를 수 있는가 — 클리어 전 + 게이지 100% + 조우·이동 중 아님 (설계 4.2)
		public bool CanChallenge
		{
			get
			{
				if (_current == null || isLockedDown() == true || _transitioning == true || _handlingDeath == true)
				{
					return false;
				}

				return FieldProgress.GetState(_current.Data.ID) == FieldRoomState.Open && FieldProgress.IsGaugeFull(_current.Data) == true;
			}
		}

		// [도전] — 수호자 조우 시작 (설계 5.1)
		public void StartChallenge()
		{
			if (CanChallenge == false)
			{
				return;
			}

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

		// 문 구역의 이동 버튼 (설계 7.1)
		public void MoveThroughDoor()
		{
			FieldDoor door = _zoneDoor;
			if (door == null || door.State != FieldDoorState.Open || isLockedDown() == true || _transitioning == true || _handlingDeath == true)
			{
				return;
			}

			if (door == _exitDoor)
			{
				Table_Field.Row next = FieldRoomRules.FindNextField(_field);
				if (next != null && FieldProgress.IsOpen(next) == true)
				{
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

		// 문 구역의 목적지 — 0 이면 문 구역 밖, -1 이면 다음 층 출구
		public int ZoneTargetRoomId
		{
			get
			{
				if (_zoneDoor == null)
				{
					return 0;
				}

				if (_zoneDoor == _exitDoor)
				{
					return -1;
				}

				Table_FieldRoom.Row target = FieldRoomRules.GetNeighbor(_current.Data, _zoneDoor.Bit);
				return (target != null) ? target.ID : 0;
			}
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

		// 씬이 내려갈 때 — Addressable 인스턴스 핸들을 직접 해제한다.
		private void releaseRooms()
		{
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

			// 문 구역에서 넘어왔으면 이동 버튼을 내린다.
			if (_zoneDoor != null)
			{
				_zoneDoor = null;
				publishZone();
			}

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

		// 문 표시 — 이웃이 잠겼거나 조우 중이면 잠김. 출구는 최종 방을 클리어해야 열린다.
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
					bool cleared = FieldProgress.GetState(_current.Data.ID) == FieldRoomState.Cleared;
					door.SetState((cleared == true && isLockedDown() == false) ? FieldDoorState.Open : FieldDoorState.Locked);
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

			// 문 상태가 바뀌면 같은 문 구역이어도 버튼(이동/잠김)을 다시 그린다.
			if (_zoneDoor != null)
			{
				publishZone();
			}
		}

		// 방에 섰다 — 방문 기록(서버) + 첫 스폰 대기 + HUD 갱신
		private void enterRoom(FieldRoom room)
		{
			FieldProgress.Enter(room.Data);
			if (NetworkManager.Instance.IsLoggedIn == true)
			{
				NetworkManager.Instance.RequestFieldRoomEnter(room.Data.ID, onEnterResponse);
			}

			_nextSpawnAt = Time.time + FirstSpawnDelay;
			EventManager.Instance.Publish(new FieldRoomEnteredEvent(_field.ID, room.Data.ID));
		}

		private void onEnterResponse(bool success, FieldRoomEnterResponse data, string error)
		{
			if (success == false || data == null)
			{
				Debug.LogWarning($"[FieldDirector] 방 입장 기록 실패: {error}");
				return;
			}

			FieldProgress.SetRoomEntered(data.room);
		}

		// 페이드 → 방을 바꾸고 히어로를 세운다 → 페이드 해제.
		private async UniTaskVoid changeRoomAsync(FieldRoom room, Vector2 arrival, CancellationToken ct)
		{
			_transitioning = true;
			EventManager.Instance.Publish(new FieldFadeEvent(true));
			await UniTask.Delay(TimeSpan.FromSeconds(FadeSeconds), DelayType.DeltaTime, PlayerLoopTiming.Update, ct);

			DropManager.Instance.CollectAllRewardDrops();
			MonsterSpawnManager.Instance.ClearAlive();

			setCurrent(room, arrival);
			moveHero(arrival);
			enterRoom(room);

			EventManager.Instance.Publish(new FieldFadeEvent(false));
			_transitioning = false;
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
			updateDoorZone(pos);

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

			updateAltarZone(pos);
			updateSpawn(pos);
			updateBounty(pos);
			tryClaimBox();
		}

		private void updateDoorZone(Vector2 pos)
		{
			FieldDoor found = null;
			FieldDoor[] doors = _current.Doors;
			for (int i = 0; i < doors.Length; i++)
			{
				if (doors[i].ZoneContains(pos) == true)
				{
					found = doors[i];
					break;
				}
			}

			if (found == _zoneDoor)
			{
				return;
			}

			_zoneDoor = found;
			publishZone();
		}

		private void publishZone()
		{
			bool locked = _zoneDoor != null && _zoneDoor.State != FieldDoorState.Open;
			EventManager.Instance.Publish(new FieldDoorZoneEvent(ZoneTargetRoomId, locked));
		}

		// ── 몬스터 보충 (설계 9장) ────────────────────────────────────

		// 보충 후보를 모은다 — 방의 일반 스폰 그룹, 제단 판 중에는 제단 스폰 그룹.
		private void collectSpawnRows(int[] groups)
		{
			_normalRows.Clear();
			_normalWeight = 0;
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
		private void updateSpawn(Vector2 heroPos)
		{
			Table_FieldRoom.Row data = _current.Data;
			if (Time.time < _nextSpawnAt || MonsterSpawnManager.Instance.ActiveCount >= data.MaxAlive)
			{
				return;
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

			if (eliteGroups != null && eliteGroups.Length > 0 && UnityEngine.Random.Range(0, 100) < eliteChance)
			{
				spawnGroup(eliteGroups[UnityEngine.Random.Range(0, eliteGroups.Length)], point);
				_spawnMutation = null;
				return;
			}

			Table_MonsterSpawn.Row row = pickNormalRow();
			if (row != null)
			{
				spawnOne(row, point);
			}

			_spawnMutation = null;
		}

		private Table_MonsterSpawn.Row pickNormalRow()
		{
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

			// 배율은 저장된 재능과 오늘의 방 변이로 정한다 — 게이지와 무관하다.
			int permille = TalentRules.ApplyBoxReward(Account.Instance.Talent.Settled, RoomMutationRules.GetRewardPermille(FieldProgress.GetActiveMutation(room)));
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

			endEncounter();
		}

		private async UniTaskVoid retryClearAsync(CancellationToken ct)
		{
			await UniTask.Delay(TimeSpan.FromSeconds(RetrySeconds), DelayType.DeltaTime, PlayerLoopTiming.Update, ct);
			if (_encounterRunning == true && _current != null)
			{
				NetworkManager.Instance.RequestFieldRoomClear(_current.Data.ID, onClearResponse);
			}
		}

		private void endEncounter()
		{
			_clearRequesting = false;
			_encounterRunning = false;
			_encounter = null;
			_nextSpawnAt = Time.time + FirstSpawnDelay;
			refreshDoors();
			EventManager.Instance.Publish(new FieldEncounterChangedEvent(false));
		}

		// ── 사망 (설계 4.5) ───────────────────────────────────────────

		private void onUnitDied(UnitDiedEvent evt)
		{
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

		// 방치 중 사망은 게이지 -20%, 조우 패배는 게이지 50%. 둘 다 같은 방 입구에서 부활한다.
		private async UniTaskVoid handleDeathAsync(CancellationToken ct)
		{
			bool encounter = _encounterRunning;
			Table_FieldRoom.Row room = _current.Data;

			FieldProgress.ApplyFail(room, encounter);
			if (NetworkManager.Instance.IsLoggedIn == true)
			{
				NetworkManager.Instance.RequestFieldRoomFail(room.ID, encounter, onFailResponse);
			}

			// 연출은 timeScale 1 에서 돈다 — 0 이면 사망 애니메이션도 카메라 줌도 멈춘다.
			await DeathSequence.PlayAsync(ct);

			// 방치 모드에서는 누를 사람이 없다 — 묻지 않고 부활해 사냥을 이어 간다.
			if (UIManager.Instance.IsIdleMode == false)
			{
				ContinuePopupData data = (encounter == true) ? ContinuePopupData.ForEncounterDefeat() : ContinuePopupData.ForFieldDeath();
				await ContinuePopup.ShowPausedAsync(data, ct);
			}

			MonsterSpawnManager.Instance.ClearAlive();
			if (encounter == true)
			{
				_clearRequesting = false;
				_encounterRunning = false;
				_encounter = null;
				EventManager.Instance.Publish(new FieldEncounterChangedEvent(false));
			}

			moveHero(_arrivalPos);
			revive();
			DeathSequence.ResetZoom();
			refreshDoors();
			_nextSpawnAt = Time.time + FirstSpawnDelay;
			_handlingDeath = false;
		}

		private void onFailResponse(bool success, FieldRoomFailResponse data, string error)
		{
			if (success == false || data == null)
			{
				Debug.LogWarning($"[FieldDirector] 실패 기록 거절: {error}");
				return;
			}

			FieldProgress.SetRoom(data.room);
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
