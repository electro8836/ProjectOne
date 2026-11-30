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
using ProjectOne.Reward;
using ProjectOne.UI;
using ProjectOne.Unit;

namespace ProjectOne.Field
{
	// 필드 씬의 오케스트레이터 — 방 하나씩 이어 가며 사냥한다 (월드진행 설계 3장).
	//
	// **지금 있는 방 하나만 존재한다.** 방에 들어서면 웨이브를 스폰하고, 전멸하면 클리어 보상을 주고
	// 미리 배치된 닫힌 문 중 1~3개를 연다. 열린 문으로 들어가면 페이드 뒤 방 모듈을 갈아끼운다.
	//
	// 클리어 보상은 들어올 때 그 문에 표시돼 있던 보상이다 — 문이 열릴 때 굴려 두고, 그 방을 클리어할 때 지급한다.
	// 첫 방에는 문이 없으므로 일반방 보상을 들어서는 순간 굴린다.
	//
	// 필드 보스 (설계 4.1) — 처치로 소환 재화를 모으고, 필드 정보 패널 버튼으로 소환을 예약하면(즉시 1,000 차감)
	// 이번 방을 클리어할 때 보스방 문 하나만 열린다. 보스방은 막다른 아레나라 처치 뒤 출구 문으로 직접 나가야 한다 —
	// 자동 모드여도 출구로는 걸어가지 않는다.
	//
	// 클리어 보상·소환 재화·보스 첫 처치는 아직 서버 정산이 없다(임시 로컬). 처치 드랍·경험치는 기존 필드 배치 정산(FieldKillLedger)을 그대로 탄다.
	public sealed class FieldDirector : MonoBehaviour
	{
		private const string ContinuePopupAddress = "UIPrefab_ContinuePopup";

		// 엘리트방 문이 나올 확률. 이벤트·보스방은 아직 없다.
		private const float EliteChance = 0.25f;

		// 클리어 시 열리는 문 수 상한 (설계 3.2)
		private const int MaxOpenDoors = 3;

		// 방에 들어선 뒤 첫 웨이브까지 / 웨이브 사이 지연(초)
		private const float FirstWaveDelay = 0.6f;
		private const float NextWaveDelay = 1f;

		// 방 교체 페이드 시간(초) — MainHud.uss 의 .field-fade 전환 시간과 같아야 한다.
		private const float FadeSeconds = 0.25f;

		private static FieldDirector _instance;

		private Table_Field.Row _field;
		private FieldRoom _room;
		private Hero _hero;

		// 이번 방에 들어온 면. 첫 방은 들어온 면이 없다.
		private bool _hasEntrySide;
		private FieldRoomSide _entrySide;

		// 이번 방의 종류와 클리어 시 지급할 보상
		private FieldRoomType _roomType = FieldRoomType.Normal;
		private readonly List<GrantedReward> _pendingRewards = new List<GrantedReward>(3);

		// 이번 입장에서 클리어한 방 수
		private int _clearedCount;

		// 보스 소환 예약 — 이번 방을 클리어하면 보스방 문 하나만 연다. 보스방에 들어가면 풀린다.
		private bool _bossReserved;

		// 클리어로 열린 문. 다음 방으로 넘어가면 비운다.
		private readonly List<FieldDoorOffer> _offers = new List<FieldDoorOffer>(MaxOpenDoors);
		private readonly List<FieldRoomDoor> _doorBuffer = new List<FieldRoomDoor>(4);

		// 사망 팝업이 떠 있는 동안 들어오는 사망 알림을 무시한다.
		private bool _handlingDeath;

		// 플로우필드 재베이크 임계값 — 히어로가 다른 셀로 이동했을 때만 다시 굽는다.
		private Vector3Int _lastHeroCell = new Vector3Int(int.MinValue, int.MinValue, 0);

		public static bool HasInstance => _instance != null;

		public static FieldDirector Instance => _instance;

		public int CurrentFieldId => (_field != null) ? _field.ID : 0;

		public int ClearedCount => _clearedCount;

		public IReadOnlyList<FieldDoorOffer> OpenOffers => _offers;

		public bool IsBossReserved => _bossReserved;

		public bool InBossRoom => _roomType == FieldRoomType.Boss;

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

			if (_instance == this)
			{
				_instance = null;
			}
		}

		// 필드 진입 — 씬은 WorldState 가 이미 로드했다. 첫 방을 띄우고 히어로를 세운 뒤 방 진행을 시작한다.
		public async UniTask Begin(int fieldId, CancellationToken ct)
		{
			_field = Table_Field.Get(fieldId);
			if (_field == null)
			{
				Debug.LogError($"[FieldDirector] Table_Field.Get({fieldId}) == null");
				return;
			}

			if (_field.RoomPrefabs.Length == 0)
			{
				Debug.LogError($"[FieldDirector] Field {fieldId} 의 RoomPrefabs 가 비어 있습니다.");
				return;
			}

			// 이전 씬(마을·던전)의 유닛을 먼저 걷어낸다 — 아래에서 히어로를 새로 스폰한다.
			GameplaySceneSetup.ClearGameplayUnits();

			// 카메라 리그는 씬과 함께 파괴된다. 없으면 vcam 이 없어 화면이 히어로를 따라가지 않는다.
			await GameplaySceneSetup.EnsureCameraAsync(ct);

			if (await loadRoomAsync(pickRoomAddress(), ct) == false)
			{
				return;
			}

			_hasEntrySide = false;
			_roomType = FieldRoomType.Normal;
			rollRoomRewards(_roomType, _pendingRewards);

			_hero = await UnitFactory.Instance.CreateHeroAsync(_room.EntryPosition, Faction.Player, true, ct);

			// 월드 오브젝트 풀은 첫 처치 전에 준비돼 있어야 한다 — 없으면 보상 드랍이 유실된다.
			await DropManager.Instance.PrepareAsync(ct);

			// 유닛 위에 뜨는 게이지(보스 캐스팅·상호작용 진행)를 Canvas_World 에 올린다.
			await UIManager.Instance.EnsureWorldGaugeAsync(ct);

			EventManager.Instance.Publish(new FieldEnteredEvent(fieldId));

			runRoomsAsync(this.GetCancellationTokenOnDestroy()).Forget();
		}

		// 보스 소환 예약 — 재화 1,000 을 바로 차감한다(취소 없음). 전투 중에도 누를 수 있고, 보스방 안에서는 못 누른다.
		public bool ReserveBoss()
		{
			if (_field == null || _bossReserved == true || InBossRoom == true)
			{
				return false;
			}

			if (FieldSummonWallet.TrySpend(_field.ID, FieldSummonWallet.SummonCost) == false)
			{
				return false;
			}

			_bossReserved = true;
			EventManager.Instance.Publish(new FieldSummonChangedEvent());
			return true;
		}

		// 자동 모드 이동 목표 — 가장 가까운 열린 문 (설계 3.5). 열린 문이 없으면 null.
		// 보스방 출구는 직접 나가야 하므로 보스방에서는 null 이다 (설계 4.1).
		public FieldRoomDoor FindNearestOpenDoor(Vector2 from)
		{
			if (InBossRoom == true)
			{
				return null;
			}

			FieldRoomDoor nearest = null;
			float best = float.MaxValue;
			for (int i = 0; i < _offers.Count; i++)
			{
				Vector2 pos = _offers[i].door.transform.position;
				float dist = (pos - from).sqrMagnitude;
				if (dist < best)
				{
					best = dist;
					nearest = _offers[i].door;
				}
			}

			return nearest;
		}

		// ── 방 진행 ───────────────────────────────────────────────────

		private async UniTaskVoid runRoomsAsync(CancellationToken ct)
		{
			while (ct.IsCancellationRequested == false)
			{
				await fightAsync(ct);
				onRoomCleared();

				FieldDoorOffer offer = await waitDoorEnteredAsync(ct);
				await moveToNextRoomAsync(offer, ct);
			}
		}

		// 방 종류의 스폰 그룹을 배열 순서대로 웨이브로 소환하고 전멸할 때까지 기다린다 (골드 던전과 같은 규칙).
		private async UniTask fightAsync(CancellationToken ct)
		{
			int[] groups = getSpawnGroups();
			for (int wave = 0; wave < groups.Length; wave++)
			{
				float delay = (wave == 0) ? FirstWaveDelay : NextWaveDelay;
				await UniTask.Delay(TimeSpan.FromSeconds(delay), DelayType.DeltaTime, PlayerLoopTiming.Update, ct);

				SpawnGroupRunner.SpawnGroup(groups[wave], _field.MonsterLevel);

				// ActiveCount 는 스폰 요청 즉시 오르므로 소환 직후 조기 참이 되지 않는다.
				await UniTask.WaitUntil(areMonstersCleared, PlayerLoopTiming.Update, ct);
			}
		}

		private int[] getSpawnGroups()
		{
			if (_roomType == FieldRoomType.Boss)
			{
				return new int[] { _field.BossSpawnGroupID };
			}

			return (_roomType == FieldRoomType.Elite) ? _field.EliteSpawnGroupIDs : _field.NormalSpawnGroupIDs;
		}

		private static bool areMonstersCleared()
		{
			return MonsterSpawnManager.Instance.ActiveCount <= 0;
		}

		// 클리어 — 남은 드랍 자동 획득 + 클리어 보상 지급(시스템 로그) + 문 개방 (설계 3.1·3.2).
		private void onRoomCleared()
		{
			DropManager.Instance.CollectAllRewardDrops();

			RewardGranter.ApplyAll(_pendingRewards, true);
			_pendingRewards.Clear();

			_clearedCount++;
			EventManager.Instance.Publish(new FieldRoomClearedEvent(_clearedCount));

			if (InBossRoom == true)
			{
				FieldProgress.MarkBossKilled(_field.ID);
			}

			openDoors();
		}

		// 들어온 면을 뺀 문 중 1~3개를 골라 열고, 문 너머 방의 종류와 보상을 정한다.
		// 보스를 예약했으면 하나만 열고 그 문이 보스방이다.
		private void openDoors()
		{
			_doorBuffer.Clear();
			FieldRoomDoor[] doors = _room.Doors;
			for (int i = 0; i < doors.Length; i++)
			{
				if (doors[i] == null)
				{
					continue;
				}

				if (_hasEntrySide == true && doors[i].Side == _entrySide)
				{
					continue;
				}

				_doorBuffer.Add(doors[i]);
			}

			if (_doorBuffer.Count == 0)
			{
				Debug.LogError($"[FieldDirector] 방 {_room.name} 에 열 수 있는 문이 없습니다.");
				return;
			}

			// 앞에서부터 고르도록 섞는다.
			for (int i = _doorBuffer.Count - 1; i > 0; i--)
			{
				int j = UnityEngine.Random.Range(0, i + 1);
				FieldRoomDoor temp = _doorBuffer[i];
				_doorBuffer[i] = _doorBuffer[j];
				_doorBuffer[j] = temp;
			}

			int count = (_bossReserved == true) ? 1 : UnityEngine.Random.Range(1, Mathf.Min(MaxOpenDoors, _doorBuffer.Count) + 1);
			_offers.Clear();
			for (int i = 0; i < count; i++)
			{
				FieldDoorOffer offer = new FieldDoorOffer();
				offer.door = _doorBuffer[i];
				offer.roomType = pickRoomType();
				rollRoomRewards(offer.roomType, offer.rewards);
				offer.door.SetOpen(true);
				_offers.Add(offer);
			}

			EventManager.Instance.Publish(new FieldDoorsChangedEvent());
		}

		private FieldRoomType pickRoomType()
		{
			if (_bossReserved == true)
			{
				return FieldRoomType.Boss;
			}

			return (UnityEngine.Random.value < EliteChance) ? FieldRoomType.Elite : FieldRoomType.Normal;
		}

		// 클리어 보상을 굴리기만 한다 — 지급은 그 방을 클리어할 때다.
		private void rollRoomRewards(FieldRoomType roomType, List<GrantedReward> buffer)
		{
			buffer.Clear();
			RewardGranter.Roll(getRewardGroupId(roomType), RewardContext.DungeonClear, buffer);
		}

		private int getRewardGroupId(FieldRoomType roomType)
		{
			if (roomType == FieldRoomType.Boss)
			{
				return _field.BossRewardGroupID;
			}

			return (roomType == FieldRoomType.Elite) ? _field.EliteRewardGroupID : _field.NormalRewardGroupID;
		}

		// 처치마다 소환 재화를 모은다 (설계 4.1). 보스방에서는 모으지 않는다.
		private void onMonsterKill(MonsterKillEvent e)
		{
			if (_field == null || InBossRoom == true)
			{
				return;
			}

			Table_Monster.Row monster = Table_Monster.Get(e.MonsterID);
			if (monster == null)
			{
				return;
			}

			if (monster.MonsterType == MonsterType.Normal)
			{
				FieldSummonWallet.Add(_field.ID, _field.SummonPerNormalKill);
			}
			else if (monster.MonsterType == MonsterType.Elite)
			{
				FieldSummonWallet.Add(_field.ID, _field.SummonPerEliteKill);
			}
		}

		private async UniTask<FieldDoorOffer> waitDoorEnteredAsync(CancellationToken ct)
		{
			while (true)
			{
				if (_hero != null && _hero.IsDead == false)
				{
					Vector2 pos = _hero.transform.position;
					for (int i = 0; i < _offers.Count; i++)
					{
						if (_offers[i].door.Contains(pos) == true)
						{
							return _offers[i];
						}
					}
				}

				await UniTask.Yield(PlayerLoopTiming.Update, ct);
			}
		}

		// 페이드 → 현재 방을 지우고 다음 방 모듈 조립 → 들어온 면의 문 앞에 히어로를 세운다 → 페이드 해제.
		private async UniTask moveToNextRoomAsync(FieldDoorOffer offer, CancellationToken ct)
		{
			bool wasBossRoom = InBossRoom;
			_roomType = offer.roomType;
			if (_roomType == FieldRoomType.Boss)
			{
				_bossReserved = false;
			}

			_pendingRewards.Clear();
			_pendingRewards.AddRange(offer.rewards);
			_hasEntrySide = true;
			_entrySide = FieldRoomSides.Opposite(offer.door.Side);

			_offers.Clear();
			EventManager.Instance.Publish(new FieldDoorsChangedEvent());

			EventManager.Instance.Publish(new FieldFadeEvent(true));
			await UniTask.Delay(TimeSpan.FromSeconds(FadeSeconds), DelayType.DeltaTime, PlayerLoopTiming.Update, ct);

			string address = (_roomType == FieldRoomType.Boss) ? _field.BossRoomPrefab : pickRoomAddress();
			if (await loadRoomAsync(address, ct) == false)
			{
				return;
			}

			// 보스방에 들어가거나 나오면 소환 버튼 상태가 바뀐다.
			if (wasBossRoom == true || InBossRoom == true)
			{
				EventManager.Instance.Publish(new FieldSummonChangedEvent());
			}

			FieldRoomDoor entryDoor = _room.GetDoor(_entrySide);
			Vector3 spawnPos = (entryDoor != null) ? entryDoor.ArrivalPosition : _room.EntryPosition;
			_hero.transform.position = spawnPos;
			_lastHeroCell = new Vector3Int(int.MinValue, int.MinValue, 0);

			// 방이 바뀌어 카메라가 이전 자리에서 끌려오지 않게 즉시 붙인다.
			CameraManager.Instance.SetFollowTarget(_hero.transform);

			EventManager.Instance.Publish(new FieldFadeEvent(false));
		}

		private string pickRoomAddress()
		{
			return _field.RoomPrefabs[UnityEngine.Random.Range(0, _field.RoomPrefabs.Length)];
		}

		// 방 모듈을 띄운다. 기존 방은 MapManager 가 언로드한다.
		private async UniTask<bool> loadRoomAsync(string address, CancellationToken ct)
		{
			if (await MapManager.Instance.LoadMapByAddressAsync(address, ct) == false)
			{
				return false;
			}

			_room = MapManager.Instance.Current.GetComponent<FieldRoom>();
			if (_room == null)
			{
				Debug.LogError($"[FieldDirector] 방 프리팹에 FieldRoom 이 없습니다: {address}");
				return false;
			}

			_room.CloseAllDoors();
			return true;
		}

		private void Update()
		{
			updateHeroCell();
		}

		// 히어로의 셀이 바뀌었을 때만 플로우필드를 다시 굽는다.
		private void updateHeroCell()
		{
			if (MapManager.HasInstance == false || MapManager.Instance.HasMap == false)
			{
				return;
			}

			if (_hero == null || _hero.IsDead == true)
			{
				return;
			}

			Vector3Int currentCell = MapManager.Instance.WorldToCell(_hero.transform.position);
			if (currentCell == _lastHeroCell)
			{
				return;
			}

			_lastHeroCell = currentCell;
			MapManager.Instance.BakeFlowField(_hero.transform.position);
		}

		// ── 사망 / 부활 ───────────────────────────────────────────────

		private void onUnitDied(UnitDiedEvent evt)
		{
			if (evt.UnitType != UnitType.Hero || _handlingDeath == true)
			{
				return;
			}

			_handlingDeath = true;
			handleDeathAsync(this.GetCancellationTokenOnDestroy()).Forget();
		}

		// 필드 사망은 되돌릴 수 없는 실패가 아니다 — 지금 방의 들어온 자리에서 다시 시작한다. 남은 몬스터는 그대로다.
		private async UniTaskVoid handleDeathAsync(CancellationToken ct)
		{
			// 연출은 timeScale 1 에서 돈다 — 0 이면 사망 애니메이션도 카메라 줌도 멈춘다.
			await DeathSequence.PlayAsync(ct);

			Time.timeScale = 0f;

			ContinuePopup popup = await UIManager.Instance.OpenWindowAsync<ContinuePopup>(ContinuePopupAddress, ct);
			if (popup != null)
			{
				await popup.ShowAsync(ContinuePopupData.ForFieldDeath(), ct);
				await UIManager.Instance.CloseWindowAsync(false);
			}

			Time.timeScale = 1f;

			revive();
			DeathSequence.ResetZoom();
			_handlingDeath = false;
		}

		// UnitSpawnedEvent 를 다시 발행해야 카메라·조이스틱이 대상을 새로 잡는다 (DungeonDirector.reviveHeroes 와 같은 규약).
		private void revive()
		{
			if (_hero == null || _room == null)
			{
				return;
			}

			FieldRoomDoor entryDoor = (_hasEntrySide == true) ? _room.GetDoor(_entrySide) : null;
			Vector3 spawnPos = (entryDoor != null) ? entryDoor.ArrivalPosition : _room.EntryPosition;

			_hero.OnSpawnReset(spawnPos);
			_hero.transform.position = spawnPos;
			_lastHeroCell = new Vector3Int(int.MinValue, int.MinValue, 0);

			EventManager.Instance.Publish(new UnitSpawnedEvent(_hero, UnitType.Hero, _hero.GetID(), 0));
		}
	}
}
