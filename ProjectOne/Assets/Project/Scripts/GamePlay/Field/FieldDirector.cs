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

namespace ProjectOne.Field
{
	// 필드 씬의 오케스트레이터 — 길 조각 행군 (월드진행 설계 3~5장).
	//
	//   길       : 조각(방)을 이어 붙인다. 이전 · 현재 · 다음 방만 남긴다.
	//              다음 방 방향은 원점 근처(±CoordLimit 칸)에 머무는 쪽을 골라, 좌표가 끝없이 커지지 않게 제자리에서 맴돈다.
	//   방       : 들어서면 입구·출구가 장막으로 닫히고 무리(PathPack)가 한꺼번에 나온다. 다 잡으면 출구가 열린다.
	//              다음 방은 들어설 때 미리 깔아 둔다 — 장막 너머에 이미 있다.
	//   갈림길   : 큰길 / 이벤트 출구 너머 방을 둘 다 깔아 두고, 히어로가 들어선 쪽을 남기고 반대쪽을 치운다.
	//   게이지   : 처치로 차고, 한 바퀴마다 단계 보상 상자. 최고 단계면 다음 단계로 올라간다.
	//   관문     : 10단계 게이지 첫 100% 때 관문 조각이 한 번 붙고, 이후 [도전] 버튼으로 남는다. 첫 처치 1회.
	//   사망     : 이전 단계로 후퇴. 관문 보스전 패배는 10단계로 돌아온다.
	//
	// 로그인 상태면 상자·보물상자·관문은 서버가 정산한다(게이지는 서버가 정산된 처치로 센다). 아니면 기기에서 처리한다.
	public sealed class FieldDirector : MonoBehaviour
	{
		private const string ContinuePopupAddress = "UIPrefab_ContinuePopup";

		// 뒤쪽에 남기는 조각 수 (설계 3.2)
		private const int KeepBehind = 1;

		// 갈림길이 나오는 확률과, 갈림길 사이 최소 일반 조각 수
		private const float ForkChance = 0.35f;
		private const int ForkMinGap = 2;

		// 방 좌표가 머무는 범위(원점에서 칸 수) — 밖으로 나가는 출구는 다른 출구가 없을 때만 고른다.
		private const int CoordLimit = 2;

		// 축복의 제단 버프 시간(초)
		private const float AltarBuffSeconds = 60f;

		// 상자 요청이 실패하면 이만큼 뒤에 다시 시도한다 (서버 게이지가 아직 못 따라왔을 수 있다).
		private const float BoxRetrySeconds = 5f;

		// 관문 처치 정산 재시도 간격
		private const float GateRetrySeconds = 3f;

		// 관문 첫 처치 뒤 다음 지역으로 넘어가기 전 여운(초)
		private const float GateVictoryDelay = 2f;

		// 단계 교체 페이드 시간(초) — MainHud.uss 의 .field-fade 전환 시간과 같아야 한다.
		private const float FadeSeconds = 0.25f;

		private static FieldDirector _instance;

		private Table_Field.Row _field;
		private Table_FieldStage.Row _stage;
		private Hero _hero;

		// 조각 주소를 종류별로 나눈 목록 — 입장 때 한 번씩 띄워 종류를 읽는다.
		private readonly List<string> _normalAddresses = new List<string>(4);
		private readonly List<string> _forkAddresses = new List<string>(2);
		private readonly List<string> _eventAddresses = new List<string>(4);
		private readonly List<string> _gateAddresses = new List<string>(1);

		// 주소별 쉬는 조각
		private readonly Dictionary<string, Stack<PathChunk>> _pool = new Dictionary<string, Stack<PathChunk>>();

		// 지금 깔린 조각 — 오래된 것부터
		private readonly List<PathChunk> _chunks = new List<PathChunk>(6);
		private int _heroChunk = -1;

		// 갈림길 두 출구 너머에 깔아 둔 방 — 히어로가 들어선 쪽만 길(_chunks)에 넣는다
		private PathChunk _forkMainNext;
		private PathChunk _forkEventNext;

		// 길을 새로 깔 때마다 올린다 — 다음 방을 기다리던 비동기 작업이 옛 길에 붙지 않게 한다.
		private int _pathVersion;

		// 마지막 갈림길 이후 붙은 조각 수
		private int _sinceFork;

		// 관문이 막 열렸다 — 다음에 붙는 조각 하나가 관문 조각이다 (설계 5.1 의 "한 번").
		private bool _gatePending;

		private bool _inArena;
		private bool _arenaBossSpawned;
		private bool _transitioning;
		private bool _handlingDeath;

		private bool _boxRequesting;
		private float _boxRetryAt;
		private bool _chestRequesting;

		// 응답을 기다리는 상자 요청 — 요청 시점의 단계와 진행
		private Table_FieldStage.Row _pendingBoxStage;
		private int _pendingHighestBefore;
		private bool _pendingGateBefore;

		// 관문 첫 처치 정산 중 / 실패 후 재시도 시각
		private bool _gateClearing;
		private float _gateRetryAt;

		private readonly List<GrantedReward> _granted = new List<GrantedReward>(8);

		// 플로우필드 재베이크 임계값 — 히어로가 다른 셀로 이동했을 때만 다시 굽는다.
		private Vector3Int _lastHeroCell = new Vector3Int(int.MinValue, int.MinValue, 0);

		private CancellationToken _destroyCt;

		public static bool HasInstance => _instance != null;

		public static FieldDirector Instance => _instance;

		public int CurrentFieldId => (_field != null) ? _field.ID : 0;

		public int CurrentStage => (_stage != null) ? _stage.Stage : 0;

		public int CurrentStageId => (_stage != null) ? _stage.ID : 0;

		public bool InGateArena => _inArena;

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
		}

		private void OnDestroy()
		{
			EventManager.Instance.Unsubscribe<UnitDiedEvent>(onUnitDied);
			EventManager.Instance.Unsubscribe<MonsterKillEvent>(onMonsterKill);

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

			releaseAllChunks();

			if (_instance == this)
			{
				_instance = null;
			}
		}

		// 필드 진입 — 씬은 WorldState 가 이미 로드했다. 마지막으로 고른 단계의 길을 깔고 히어로를 세운다.
		public async UniTask Begin(int fieldId, CancellationToken ct)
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

			if (await prewarmAsync(ct) == false)
			{
				return;
			}

			int stage = FieldProgress.GetSelectedStage(fieldId);
			if (buildPath(stage) == false)
			{
				return;
			}

			Hero hero = await UnitFactory.Instance.CreateHeroAsync(_chunks[0].Center, Faction.Player, true, ct);

			// 월드 오브젝트 풀은 첫 처치 전에 준비돼 있어야 한다 — 없으면 보상 드랍이 유실된다.
			await DropManager.Instance.PrepareAsync(ct);

			// 유닛 위에 뜨는 게이지(보스 캐스팅·상호작용 진행)를 Canvas_World 에 올린다.
			await UIManager.Instance.EnsureWorldGaugeAsync(ct);

			// 첫 방의 무리는 히어로가 등록된 뒤 Update 에서 나온다 — 위 준비가 끝난 뒤에 등록한다.
			_hero = hero;

			EventManager.Instance.Publish(new FieldStageEnteredEvent(fieldId, stage));
		}

		// ── 외부 진입점 (HUD) ─────────────────────────────────────────

		// 단계 고르기 — 도달한 최고 단계 이하만 (설계 2.1).
		public void SelectStage(int stage)
		{
			if (_field == null || _inArena == true || _transitioning == true || _handlingDeath == true)
			{
				return;
			}

			if (stage < 1 || stage > FieldProgress.GetHighestStage(_field.ID) || stage == CurrentStage)
			{
				return;
			}

			FieldProgress.SetSelectedStage(_field.ID, stage);
			restartPathAsync(stage, _destroyCt).Forget();
		}

		// [도전] 버튼 또는 관문 조각 입구 — 관문 보스 아레나로 간다 (설계 5.1).
		public void EnterGate()
		{
			if (_field == null || _inArena == true || _transitioning == true || _handlingDeath == true)
			{
				return;
			}

			if (FieldProgress.IsGateOpen(_field.ID) == false)
			{
				return;
			}

			enterArenaAsync(_destroyCt).Forget();
		}

		// 자동 이동 경유지 — 목표가 다른 조각에 있으면 그쪽으로 가는 소켓을 돌려준다 (설계 3.7).
		// direct 면 길찾기 없이 곧장 밀고 간다(소켓을 넘어가는 마지막 걸음).
		public Vector2 GetWaypoint(Vector2 from, Vector2 to, out bool direct)
		{
			direct = false;
			int fromIndex = findChunkIndex(from);
			int toIndex = findChunkIndex(to);
			if (_inArena == true || fromIndex < 0 || toIndex < 0 || fromIndex == toIndex)
			{
				return to;
			}

			PathChunk chunk = _chunks[fromIndex];
			PathSide side = (toIndex > fromIndex) ? chunk.TakenExit : chunk.Entry;
			return socketWaypoint(chunk, side, from, to, out direct);
		}

		// 적이 없을 때 자동 이동 목표 (설계 3.7). 아레나·전환 중이면 false.
		// 방에 막 들어섰으면 입구 판정선 안쪽까지 들어가고, 출구가 열렸으면 큰길 출구로 간다.
		public bool TryGetAutoDestination(Vector2 from, out Vector2 destination, out bool direct)
		{
			destination = from;
			direct = false;
			if (_inArena == true || _transitioning == true)
			{
				return false;
			}

			int index = findChunkIndex(from);
			if (index < 0)
			{
				return false;
			}

			PathChunk chunk = _chunks[index];
			if (chunk.Entered == false)
			{
				PathSocket entry = chunk.GetSocket(chunk.Entry);
				if (entry == null)
				{
					return false;
				}

				destination = entry.InnerPosition;
				direct = true;
				return true;
			}

			if (chunk.ExitsOpen == false)
			{
				return false;
			}

			PathSide side = (chunk.TakenExit != PathSide.None) ? chunk.TakenExit : chunk.MainExit;
			destination = socketWaypoint(chunk, side, from, from, out direct);
			return true;
		}

		private static Vector2 socketWaypoint(PathChunk chunk, PathSide side, Vector2 from, Vector2 fallback, out bool direct)
		{
			direct = false;
			PathSocket socket = chunk.GetSocket(side);
			if (socket == null)
			{
				return fallback;
			}

			Vector2 inner = socket.InnerPosition;
			if ((inner - from).sqrMagnitude <= 0.36f || socket.IsCrossing(from) == true)
			{
				direct = true;
				return socket.OuterPosition;
			}

			return inner;
		}

		// ── 조각 풀 ───────────────────────────────────────────────────

		// 지역의 조각을 하나씩 띄워 종류를 읽고 풀에 넣는다. 일반 조각은 동시에 여러 개가 깔리므로 더 띄운다.
		private async UniTask<bool> prewarmAsync(CancellationToken ct)
		{
			string[] addresses = _field.ChunkPrefabs;
			for (int i = 0; i < addresses.Length; i++)
			{
				PathChunk chunk = await instantiateAsync(addresses[i], ct);
				if (chunk == null)
				{
					continue;
				}

				List<string> list = listFor(chunk.Kind);
				if (list.Contains(addresses[i]) == false)
				{
					list.Add(addresses[i]);
				}

				releaseChunk(chunk);

				if (chunk.Kind == PathChunkKind.Normal)
				{
					for (int n = 0; n < 2; n++)
					{
						PathChunk extra = await instantiateAsync(addresses[i], ct);
						if (extra != null)
						{
							releaseChunk(extra);
						}
					}
				}
			}

			if (_normalAddresses.Count == 0)
			{
				Debug.LogError($"[FieldDirector] Field {_field.ID} 에 일반 길 조각이 없습니다.");
				return false;
			}

			return true;
		}

		private List<string> listFor(PathChunkKind kind)
		{
			if (kind == PathChunkKind.Fork)
			{
				return _forkAddresses;
			}

			if (kind == PathChunkKind.Event)
			{
				return _eventAddresses;
			}

			if (kind == PathChunkKind.Gate)
			{
				return _gateAddresses;
			}

			return _normalAddresses;
		}

		private async UniTask<PathChunk> instantiateAsync(string address, CancellationToken ct)
		{
			GameObject go = await AddressableHelper.TryInstantiateAsync(address, MapManager.Instance.ContainerRoot, false, ct);
			if (go == null)
			{
				Debug.LogWarning($"[FieldDirector] 길 조각 프리펩을 찾지 못했습니다: {address}");
				return null;
			}

			PathChunk chunk = go.GetComponent<PathChunk>();
			if (chunk == null)
			{
				Debug.LogError($"[FieldDirector] 길 조각 프리펩에 PathChunk 가 없습니다: {address}");
				AddressableHelper.ReleaseInstance(go);
				return null;
			}

			chunk.SetAddress(address);
			go.SetActive(false);
			return chunk;
		}

		// 풀에 있으면 바로, 없으면 새로 띄운다. 꺼진 상태로 돌려준다.
		private PathChunk takeFromPool(string address)
		{
			Stack<PathChunk> stack;
			if (_pool.TryGetValue(address, out stack) == true && stack.Count > 0)
			{
				return stack.Pop();
			}

			return null;
		}

		private async UniTask<PathChunk> acquireAsync(string address, CancellationToken ct)
		{
			PathChunk chunk = takeFromPool(address);
			if (chunk != null)
			{
				return chunk;
			}

			return await instantiateAsync(address, ct);
		}

		private void releaseChunk(PathChunk chunk)
		{
			if (chunk == null)
			{
				return;
			}

			chunk.gameObject.SetActive(false);

			Stack<PathChunk> stack;
			if (_pool.TryGetValue(chunk.Address, out stack) == false)
			{
				stack = new Stack<PathChunk>(4);
				_pool.Add(chunk.Address, stack);
			}

			stack.Push(chunk);
		}

		// 씬이 내려갈 때 — Addressable 인스턴스 핸들을 직접 해제한다.
		private void releaseAllChunks()
		{
			Dictionary<string, Stack<PathChunk>>.Enumerator e = _pool.GetEnumerator();
			while (e.MoveNext() == true)
			{
				Stack<PathChunk> stack = e.Current.Value;
				while (stack.Count > 0)
				{
					releaseInstance(stack.Pop());
				}
			}

			_pool.Clear();

			for (int i = 0; i < _chunks.Count; i++)
			{
				unregister(_chunks[i]);
				releaseInstance(_chunks[i]);
			}

			_chunks.Clear();
			releaseInstance(_forkMainNext);
			releaseInstance(_forkEventNext);
			_forkMainNext = null;
			_forkEventNext = null;
		}

		private static void releaseInstance(PathChunk chunk)
		{
			if (chunk != null)
			{
				AddressableHelper.ReleaseInstance(chunk.gameObject);
			}
		}

		private static void unregister(PathChunk chunk)
		{
			if (MapManager.HasInstance == true && chunk != null)
			{
				MapManager.Instance.RemoveGrid(chunk.Grid);
			}
		}

		// ── 길 깔기 ───────────────────────────────────────────────────

		// 단계의 길을 처음부터 다시 깐다 — 좌표는 원점으로 돌아간다 (설계 3.2).
		private bool buildPath(int stage)
		{
			_stage = FieldStageRules.FindStage(_field.ID, stage);
			if (_stage == null)
			{
				Debug.LogError($"[FieldDirector] FieldStage 행이 없습니다: field {_field.ID} stage {stage}");
				return false;
			}

			teardownPath();

			PathChunk first = takeFromPool(pickAddress(_normalAddresses));
			if (first == null)
			{
				Debug.LogError("[FieldDirector] 첫 길 조각을 꺼내지 못했습니다.");
				return false;
			}

			placeChunk(first, Vector2Int.zero, PathSide.None);
			_chunks.Add(first);
			_heroChunk = 0;
			_sinceFork = 0;
			_lastHeroCell = new Vector3Int(int.MinValue, int.MinValue, 0);
			bakeNeighbors();
			return true;
		}

		private void teardownPath()
		{
			for (int i = 0; i < _chunks.Count; i++)
			{
				unregister(_chunks[i]);
				releaseChunk(_chunks[i]);
			}

			_chunks.Clear();
			unregister(_forkMainNext);
			unregister(_forkEventNext);
			releaseChunk(_forkMainNext);
			releaseChunk(_forkEventNext);
			_forkMainNext = null;
			_forkEventNext = null;
			_heroChunk = -1;
			_pathVersion++;

			if (MonsterSpawnManager.HasInstance == true)
			{
				MonsterSpawnManager.Instance.ClearAlive();
			}
		}

		// 조각을 좌표에 놓고 켠 뒤 셀 캐시에 등록한다. 입구가 None 이면 길의 첫 조각이다.
		// 길(_chunks)에 넣는 것은 호출자가 한다 — 갈림길 후보는 히어로가 들어설 때 넣는다.
		private void placeChunk(PathChunk chunk, Vector2Int coord, PathSide entry)
		{
			PathSide mainExit;
			PathSide eventExit;
			pickExits(coord, entry, chunk.Kind == PathChunkKind.Fork, out mainExit, out eventExit);

			chunk.Place(coord, entry, mainExit, eventExit);
			chunk.gameObject.SetActive(true);
			MapManager.Instance.AddGrid(chunk.Grid);
		}

		private static readonly PathSide[] AllSides = { PathSide.Up, PathSide.Down, PathSide.Left, PathSide.Right };
		private static readonly PathSide[] _exitSides = new PathSide[4];
		private static readonly float[] _exitScores = new float[4];

		// 출구 방향 — 입구를 뺀 변 중 원점 범위(±CoordLimit) 안에 머무는 쪽을 무작위로, 없으면 원점에 가까운 쪽.
		// 동시에 있는 방은 이전·현재·다음뿐이고 다음 방은 입구(이전 방) 쪽이 아니므로, 같은 좌표를 다시 써도 겹치지 않는다.
		private static void pickExits(Vector2Int coord, PathSide entry, bool fork, out PathSide mainExit, out PathSide eventExit)
		{
			PathSide[] sides = _exitSides;
			float[] scores = _exitScores;
			int count = 0;
			for (int i = 0; i < AllSides.Length; i++)
			{
				if (AllSides[i] == entry)
				{
					continue;
				}

				Vector2Int next = coord + PathSides.ToOffset(AllSides[i]);
				bool inside = Mathf.Abs(next.x) <= CoordLimit && Mathf.Abs(next.y) <= CoordLimit;
				sides[count] = AllSides[i];
				scores[count] = (inside == true) ? UnityEngine.Random.value : 10f + next.sqrMagnitude;
				count++;
			}

			// 점수 낮은 순으로 정렬 (최대 4개)
			for (int i = 1; i < count; i++)
			{
				for (int j = i; j > 0 && scores[j] < scores[j - 1]; j--)
				{
					float score = scores[j];
					scores[j] = scores[j - 1];
					scores[j - 1] = score;

					PathSide side = sides[j];
					sides[j] = sides[j - 1];
					sides[j - 1] = side;
				}
			}

			mainExit = sides[0];
			eventExit = (fork == true && count > 1) ? sides[1] : PathSide.None;
		}

		private static string pickAddress(List<string> list)
		{
			return list[UnityEngine.Random.Range(0, list.Count)];
		}

		// 마지막 조각 다음에 붙을 조각의 주소 — 갈림길 이벤트 출구가 아닌 경우.
		private string pickNextMainAddress(PathChunk prev)
		{
			if (_gatePending == true && _gateAddresses.Count > 0)
			{
				return pickAddress(_gateAddresses);
			}

			bool forkAllowed = prev.Kind == PathChunkKind.Normal && _sinceFork >= ForkMinGap && _forkAddresses.Count > 0 && _eventAddresses.Count > 0;
			if (forkAllowed == true && UnityEngine.Random.value < ForkChance)
			{
				return pickAddress(_forkAddresses);
			}

			return pickAddress(_normalAddresses);
		}

		// 히어로가 다른 조각으로 옮겼다 — 뒤 조각을 지운다. 다음 방은 방에 들어설 때(enterRoom) 깐다.
		private void onHeroChunkChanged()
		{
			trimBehind();
			bakeNeighbors();
		}

		// 입구 판정선을 지났다 — 입구를 닫고, 무리를 한꺼번에 꺼내고, 장막 너머에 다음 방을 깐다.
		private void enterRoom(PathChunk room)
		{
			room.MarkEntered();

			PathPack[] packs = room.Packs;
			for (int i = 0; i < packs.Length; i++)
			{
				PathPack pack = packs[i];
				if (pack.Spawned == true)
				{
					continue;
				}

				pack.MarkSpawned();
				bool elite = pack.ForceElite == true || UnityEngine.Random.Range(0, 100) < _field.ElitePackChance;
				int[] groups = (elite == true) ? _field.EliteSpawnGroupIDs : _field.NormalSpawnGroupIDs;
				spawnGroup(groups, pack.Position, pack.Radius);
			}

			if (_chunks.Count > 0 && _chunks[_chunks.Count - 1] == room)
			{
				prepareNextAsync(room, _pathVersion, _destroyCt).Forget();
			}
		}

		// 다음 방이 깔렸는가 — 깔리기 전에는 출구를 열지 않는다(빈 곳으로 나가지 않게).
		private bool isNextReady(PathChunk room)
		{
			if (room.TakenExit != PathSide.None)
			{
				return true;
			}

			return room.Kind == PathChunkKind.Fork && _forkMainNext != null && _chunks[_chunks.Count - 1] == room;
		}

		// 다음 방을 꺼내 출구 너머에 깐다. 갈림길이면 두 출구 너머에 하나씩 깐다.
		private async UniTaskVoid prepareNextAsync(PathChunk room, int version, CancellationToken ct)
		{
			PathChunk main = await acquireAsync(pickNextMainAddress(room), ct);
			PathChunk evt = null;
			if (room.Kind == PathChunkKind.Fork && room.EventExit != PathSide.None)
			{
				evt = await acquireAsync(pickAddress(_eventAddresses), ct);
			}

			// 기다리는 사이 길이 새로 깔렸으면 버린다.
			if (version != _pathVersion || main == null || _chunks.Count == 0 || _chunks[_chunks.Count - 1] != room)
			{
				releaseChunk(main);
				releaseChunk(evt);
				return;
			}

			if (evt != null)
			{
				placeChunk(main, room.Coord + PathSides.ToOffset(room.MainExit), PathSides.Opposite(room.MainExit));
				placeChunk(evt, room.Coord + PathSides.ToOffset(room.EventExit), PathSides.Opposite(room.EventExit));
				_forkMainNext = main;
				_forkEventNext = evt;
			}
			else
			{
				room.TakeExit(room.MainExit);
				placeChunk(main, room.Coord + PathSides.ToOffset(room.MainExit), PathSides.Opposite(room.MainExit));
				addToPath(main);
			}

			bakeNeighbors();
		}

		// 갈림길 너머 방 중 히어로가 들어선 쪽을 길에 넣고, 반대쪽 출구를 닫고 그 방을 치운다 (설계 3.4).
		private void commitForkChoice(Vector2 pos)
		{
			if (_forkMainNext == null || _chunks.Count == 0)
			{
				return;
			}

			bool eventExit = _forkEventNext != null && _forkEventNext.Contains(pos) == true;
			if (eventExit == false && _forkMainNext.Contains(pos) == false)
			{
				return;
			}

			PathChunk fork = _chunks[_chunks.Count - 1];
			PathChunk chosen = (eventExit == true) ? _forkEventNext : _forkMainNext;
			PathChunk other = (eventExit == true) ? _forkMainNext : _forkEventNext;
			_forkMainNext = null;
			_forkEventNext = null;

			fork.TakeExit((eventExit == true) ? fork.EventExit : fork.MainExit);
			unregister(other);
			releaseChunk(other);
			addToPath(chosen);
		}

		private void addToPath(PathChunk chunk)
		{
			if (chunk.Kind == PathChunkKind.Gate)
			{
				_gatePending = false;
			}

			_sinceFork = (chunk.Kind == PathChunkKind.Fork) ? 0 : _sinceFork + 1;
			_chunks.Add(chunk);
		}

		// 뒤로 KeepBehind 보다 먼 조각을 지우고, 남은 맨 뒤 조각의 입구를 막는다.
		private void trimBehind()
		{
			int removeCount = _heroChunk - KeepBehind;
			if (removeCount <= 0)
			{
				return;
			}

			for (int i = 0; i < removeCount; i++)
			{
				PathChunk old = _chunks[i];
				MonsterSpawnManager.Instance.DespawnInRect(old.WorldMin, old.WorldMax);
				DropManager.Instance.ClearInRect(old.WorldMin, old.WorldMax);
				unregister(old);
				releaseChunk(old);
			}

			_chunks.RemoveRange(0, removeCount);
			_heroChunk -= removeCount;
			_chunks[0].SealEntry();
		}

		private int findChunkIndex(Vector2 pos)
		{
			if (_heroChunk >= 0 && _heroChunk < _chunks.Count && _chunks[_heroChunk].Contains(pos) == true)
			{
				return _heroChunk;
			}

			for (int i = 0; i < _chunks.Count; i++)
			{
				if (_chunks[i].Contains(pos) == true)
				{
					return i;
				}
			}

			return -1;
		}

		// ── 매 프레임 ─────────────────────────────────────────────────

		private void Update()
		{
			if (_field == null || _hero == null || _hero.IsDead == true || _transitioning == true)
			{
				return;
			}

			Vector2 pos = _hero.transform.position;
			if (_inArena == true)
			{
				updateArena();
				bakeHeroCell(MapManager.Instance.Current, pos);
				return;
			}

			commitForkChoice(pos);

			int index = findChunkIndex(pos);
			if (index < 0)
			{
				return;
			}

			if (index != _heroChunk)
			{
				_heroChunk = index;
				onHeroChunkChanged();
			}

			PathChunk chunk = _chunks[_heroChunk];
			bakeHeroCell(chunk.Grid, pos);
			updateRoom(chunk, pos);
			checkPockets(chunk, pos);

			if (chunk.IsAtGate(pos) == true)
			{
				EnterGate();
			}

			tryClaimBox();
		}

		// 방 진행 — 들어섬 → 무리를 다 잡음 → (다음 방이 깔렸으면) 출구 개방.
		private void updateRoom(PathChunk room, Vector2 pos)
		{
			if (room.Entered == false)
			{
				if (room.IsPastEntry(pos) == true)
				{
					enterRoom(room);
				}

				return;
			}

			if (room.Cleared == false && MonsterSpawnManager.Instance.ActiveCount == 0)
			{
				room.MarkCleared();
			}

			if (room.Cleared == true && room.ExitsOpen == false && isNextReady(room) == true)
			{
				room.OpenExits();
			}
		}

		private void spawnGroup(int[] groups, Vector2 center, float radius)
		{
			if (groups == null || groups.Length == 0)
			{
				return;
			}

			int groupId = groups[UnityEngine.Random.Range(0, groups.Length)];
			IReadOnlyList<Table_MonsterSpawn.Row> rows = MonsterCatalog.GetSpawnGroup(groupId);
			for (int i = 0; i < rows.Count; i++)
			{
				Table_MonsterSpawn.Row row = rows[i];
				if (row.MonsterID <= 0)
				{
					continue;
				}

				int count = (row.Count > 0) ? row.Count : 1;
				for (int n = 0; n < count; n++)
				{
					Vector2 offset = UnityEngine.Random.insideUnitCircle * radius;
					Vector3 desired = new Vector3(center.x + offset.x, center.y + offset.y, 0f);
					Vector3 spawnPos = MapManager.Instance.ResolveSpawnPosition(desired, 0.5f);
					MonsterSpawnManager.Instance.SpawnOneShot(row.MonsterID, _stage.MonsterLevel, spawnPos, row.RewardGroupID);
				}
			}
		}

		// 샛길 끝·이벤트 조각의 목적물 (설계 3.4·3.5)
		private void checkPockets(PathChunk chunk, Vector2 pos)
		{
			PathPocket[] pockets = chunk.Pockets;
			for (int i = 0; i < pockets.Length; i++)
			{
				PathPocket pocket = pockets[i];
				if (pocket.Used == true || pocket.IsInRange(pos) == false)
				{
					continue;
				}

				if (pocket.Kind == PathPocketKind.Chest)
				{
					if (_chestRequesting == true)
					{
						continue;
					}

					pocket.MarkUsed();
					openChest();
				}
				else if (pocket.Kind == PathPocketKind.Altar)
				{
					pocket.MarkUsed();
					if (_field.AltarBuff != EDT.Buff.None)
					{
						_hero.BuffContainer.Apply(_field.AltarBuff, AltarBuffSeconds, 1, _hero, EDT.Skill.None);
					}
				}
				else if (pocket.Kind == PathPocketKind.ElitePack)
				{
					pocket.MarkUsed();
					spawnGroup(_field.EliteSpawnGroupIDs, pocket.Position, 1.6f);
				}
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

		// 히어로가 없는 조각은 히어로 쪽 소켓을 향해 굽는다 — 이웃 조각의 몬스터가 구멍을 지나 쫓아온다.
		private void bakeNeighbors()
		{
			for (int i = 0; i < _chunks.Count; i++)
			{
				if (i == _heroChunk)
				{
					continue;
				}

				PathChunk chunk = _chunks[i];
				PathSide side = (i < _heroChunk) ? chunk.TakenExit : chunk.Entry;
				PathSocket socket = chunk.GetSocket(side);
				if (socket != null)
				{
					chunk.Grid.BakeFlowField(socket.InnerPosition);
				}
			}

			// 히어로 조각도 다음 프레임에 다시 굽는다.
			_lastHeroCell = new Vector3Int(int.MinValue, int.MinValue, 0);
		}

		// ── 단계 게이지 / 상자 (설계 4장) ──────────────────────────────

		private void onMonsterKill(MonsterKillEvent e)
		{
			if (_stage == null || _inArena == true)
			{
				return;
			}

			Table_Monster.Row monster = Table_Monster.Get(e.MonsterID);
			if (monster == null)
			{
				return;
			}

			FieldProgress.AddGauge(_stage.ID, FieldStageRules.GaugeFor(_stage, monster.MonsterType));
		}

		private void tryClaimBox()
		{
			if (_boxRequesting == true || Time.time < _boxRetryAt || _stage.GaugeMax <= 0)
			{
				return;
			}

			if (FieldProgress.GetGauge(_stage.ID) < _stage.GaugeMax)
			{
				return;
			}

			Table_FieldStage.Row stage = _stage;
			int highestBefore = FieldProgress.GetHighestStage(_field.ID);
			bool gateBefore = FieldProgress.IsGateOpen(_field.ID) || FieldProgress.IsGateCleared(_field.ID);

			if (NetworkManager.Instance.IsLoggedIn == false)
			{
				if (FieldProgress.TryClaimBoxLocal(stage) == false)
				{
					_boxRetryAt = Time.time + BoxRetrySeconds;
					return;
				}

				_granted.Clear();
				RewardGranter.Grant(stage.RewardGroupID, RewardContext.DungeonClear, _granted);
				onBoxClaimed(stage, highestBefore, gateBefore);
				return;
			}

			_boxRequesting = true;
			_pendingBoxStage = stage;
			_pendingHighestBefore = highestBefore;
			_pendingGateBefore = gateBefore;
			NetworkManager.Instance.RequestFieldStageBox(stage.ID, onBoxResponse);
		}

		private void onBoxResponse(bool success, FieldStageBoxResponse data, string error)
		{
			_boxRequesting = false;
			if (this == null)
			{
				return;
			}

			if (success == false || data == null)
			{
				Debug.LogWarning($"[FieldDirector] 단계 상자 거절 — {BoxRetrySeconds}초 뒤 재시도: {error}");
				_boxRetryAt = Time.time + BoxRetrySeconds;
				return;
			}

			_granted.Clear();
			RewardGranter.FromServer(data.rewards, data.equipments, _granted);
			RewardGranter.ApplyAll(_granted, true);
			FieldProgress.SetGauge(data.gauge);
			FieldProgress.SetRegion(data.region);
			onBoxClaimed(_pendingBoxStage, _pendingHighestBefore, _pendingGateBefore);
		}

		// 최고 단계에서 받았으면 다음 단계로 올라간다. 10단계에서 관문이 처음 열렸으면 관문 조각을 한 번 붙인다.
		private void onBoxClaimed(Table_FieldStage.Row stage, int highestBefore, bool gateBefore)
		{
			int highest = FieldProgress.GetHighestStage(_field.ID);
			bool gateNow = FieldProgress.IsGateOpen(_field.ID);

			if (gateBefore == false && gateNow == true && _stage == stage && _inArena == false)
			{
				_gatePending = true;
			}

			if (highest > highestBefore && stage.Stage == highestBefore && _stage == stage && _inArena == false)
			{
				FieldProgress.SetSelectedStage(_field.ID, highest);
				restartPathAsync(highest, _destroyCt).Forget();
			}
		}

		// 샛길·이벤트 보물상자 — 게이지 + 재화 (설계 4장).
		private void openChest()
		{
			Table_FieldStage.Row stage = _stage;
			if (NetworkManager.Instance.IsLoggedIn == false)
			{
				FieldProgress.AddGauge(stage.ID, _field.ChestGauge);
				_granted.Clear();
				RewardGranter.Grant(_field.ChestRewardGroupID, RewardContext.DungeonClear, _granted);
				return;
			}

			_chestRequesting = true;
			NetworkManager.Instance.RequestFieldChest(stage.ID, onChestResponse);
		}

		private void onChestResponse(bool success, FieldChestResponse data, string error)
		{
			_chestRequesting = false;
			if (success == false || data == null)
			{
				Debug.LogWarning($"[FieldDirector] 보물상자 거절: {error}");
				return;
			}

			_granted.Clear();
			RewardGranter.FromServer(data.rewards, data.equipments, _granted);
			RewardGranter.ApplyAll(_granted, true);
			FieldProgress.SetGauge(data.gauge);
		}

		// ── 단계 이동 ─────────────────────────────────────────────────

		// 페이드 → 길을 새로 깔고 히어로를 첫 조각에 세운다 → 페이드 해제.
		private async UniTaskVoid restartPathAsync(int stage, CancellationToken ct)
		{
			if (_transitioning == true)
			{
				return;
			}

			_transitioning = true;
			EventManager.Instance.Publish(new FieldFadeEvent(true));
			await UniTask.Delay(TimeSpan.FromSeconds(FadeSeconds), DelayType.DeltaTime, PlayerLoopTiming.Update, ct);

			DropManager.Instance.CollectAllRewardDrops();
			leaveArena();

			if (buildPath(stage) == true)
			{
				moveHero(_chunks[0].Center);
				EventManager.Instance.Publish(new FieldStageEnteredEvent(_field.ID, stage));
			}

			EventManager.Instance.Publish(new FieldFadeEvent(false));
			_transitioning = false;
		}

		private void moveHero(Vector3 pos)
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

		// ── 관문 보스 (설계 5장) ───────────────────────────────────────

		private async UniTaskVoid enterArenaAsync(CancellationToken ct)
		{
			_transitioning = true;
			EventManager.Instance.Publish(new FieldFadeEvent(true));
			await UniTask.Delay(TimeSpan.FromSeconds(FadeSeconds), DelayType.DeltaTime, PlayerLoopTiming.Update, ct);

			DropManager.Instance.CollectAllRewardDrops();
			_gatePending = false;
			teardownPath();

			if (await MapManager.Instance.LoadMapByAddressAsync(_field.GateArenaPrefab, ct) == false)
			{
				Debug.LogError($"[FieldDirector] 관문 아레나를 띄우지 못했습니다: {_field.GateArenaPrefab}");
				_transitioning = false;
				restartPathAsync(FieldStageRules.MaxStage, ct).Forget();
				return;
			}

			TilemapGrid arena = MapManager.Instance.Current;
			Transform entry = arena.transform.Find("SpawnPoints/Entry");
			moveHero((entry != null) ? entry.position : (Vector3)arena.WorldCenter);

			_inArena = true;
			_arenaBossSpawned = false;
			_gateClearing = false;
			EventManager.Instance.Publish(new FieldArenaChangedEvent(true));
			EventManager.Instance.Publish(new FieldFadeEvent(false));
			_transitioning = false;

			await UniTask.Delay(TimeSpan.FromSeconds(1f), DelayType.DeltaTime, PlayerLoopTiming.Update, ct);
			if (_inArena == false)
			{
				return;
			}

			Table_FieldStage.Row last = FieldStageRules.FindStage(_field.ID, FieldStageRules.MaxStage);
			SpawnGroupRunner.SpawnGroup(_field.GateSpawnGroupID, (last != null) ? last.MonsterLevel : _stage.MonsterLevel);
			_arenaBossSpawned = true;
		}

		// 보스를 다 잡으면 첫 처치를 정산한다.
		private void updateArena()
		{
			if (_arenaBossSpawned == false || _gateClearing == true || Time.time < _gateRetryAt)
			{
				return;
			}

			if (MonsterSpawnManager.Instance.ActiveCount > 0)
			{
				return;
			}

			_gateClearing = true;
			DropManager.Instance.CollectAllRewardDrops();

			if (NetworkManager.Instance.IsLoggedIn == false)
			{
				if (FieldProgress.TryClearGateLocal(_field) == true)
				{
					_granted.Clear();
					RewardGranter.Grant(_field.GateRewardGroupID, RewardContext.DungeonClear, _granted);
				}

				onGateCleared();
				return;
			}

			NetworkManager.Instance.RequestFieldGateClear(_field.ID, onGateClearResponse);
		}

		private void onGateClearResponse(bool success, FieldGateClearResponse data, string error)
		{
			if (success == false || data == null)
			{
				Debug.LogWarning($"[FieldDirector] 관문 처치 정산 실패 — {GateRetrySeconds}초 뒤 재시도: {error}");
				_gateClearing = false;
				_gateRetryAt = Time.time + GateRetrySeconds;
				return;
			}

			_granted.Clear();
			RewardGranter.FromServer(data.rewards, data.equipments, _granted);
			RewardGranter.ApplyAll(_granted, true);
			if (data.regions != null)
			{
				for (int i = 0; i < data.regions.Length; i++)
				{
					FieldProgress.SetRegion(data.regions[i]);
				}
			}

			onGateCleared();
		}

		// 다음 지역 1단계로 자동 이동 — 지역 이동은 씬째 다시 띄운다. 다음 지역이 없으면 10단계로 돌아간다.
		private void onGateCleared()
		{
			gateVictoryAsync(_destroyCt).Forget();
		}

		private async UniTaskVoid gateVictoryAsync(CancellationToken ct)
		{
			await UniTask.Delay(TimeSpan.FromSeconds(GateVictoryDelay), DelayType.DeltaTime, PlayerLoopTiming.Update, ct);

			Table_Field.Row next = FieldStageRules.FindNextField(_field);
			if (next != null && FieldProgress.IsOpen(next) == true)
			{
				FieldProgress.SetSelectedStage(next.ID, 1);
				MapNavigator.EnterField(next.ID);
				return;
			}

			restartPathAsync(FieldStageRules.MaxStage, ct).Forget();
		}

		// 아레나 맵을 내린다 — 길 조각은 MapManager 가 아니라 이 디렉터가 소유하므로 UnloadAll 이 건드리지 않는다.
		private void leaveArena()
		{
			if (_inArena == false)
			{
				return;
			}

			_inArena = false;
			_arenaBossSpawned = false;
			MonsterSpawnManager.Instance.ClearAlive();
			MapManager.Instance.UnloadAll();
			EventManager.Instance.Publish(new FieldArenaChangedEvent(false));
		}

		// ── 사망 (설계 4.1 · 5.1) ──────────────────────────────────────

		private void onUnitDied(UnitDiedEvent evt)
		{
			if (evt.UnitType != UnitType.Hero || _handlingDeath == true)
			{
				return;
			}

			_handlingDeath = true;
			handleDeathAsync(_destroyCt).Forget();
		}

		// 사냥 중 사망은 이전 단계로 후퇴, 관문 보스전 패배는 10단계로 돌아간다.
		private async UniTaskVoid handleDeathAsync(CancellationToken ct)
		{
			bool gate = _inArena;
			int targetStage = (gate == true) ? FieldStageRules.MaxStage : Mathf.Max(1, CurrentStage - 1);

			// 연출은 timeScale 1 에서 돈다 — 0 이면 사망 애니메이션도 카메라 줌도 멈춘다.
			await DeathSequence.PlayAsync(ct);

			Time.timeScale = 0f;

			ContinuePopup popup = await UIManager.Instance.OpenWindowAsync<ContinuePopup>(ContinuePopupAddress, ct);
			if (popup != null)
			{
				ContinuePopupData data = (gate == true) ? ContinuePopupData.ForGateDefeat() : ContinuePopupData.ForFieldDeath(targetStage);
				await popup.ShowAsync(data, ct);
				await UIManager.Instance.CloseWindowAsync(false);
			}

			Time.timeScale = 1f;

			revive();
			DeathSequence.ResetZoom();
			FieldProgress.SetSelectedStage(_field.ID, targetStage);
			_handlingDeath = false;

			// 같은 단계(1단계 사망)여도 길을 처음부터 다시 깐다.
			restartPathAsync(targetStage, ct).Forget();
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
