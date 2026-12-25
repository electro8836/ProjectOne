using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using ProjectOne.Audio;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Resources;
using ProjectOne.Reward;
using ProjectOne.Unit;
using ProjectOne.Utils;

namespace ProjectOne.Dungeon
{
	// 월드 오브젝트 매니저(전투씬 수명). 타입별 풀 생성/정리와 스폰을 담당한다.
	// 필드·던전 양쪽에서 쓴다 — Persistent 가 false 라 다음 씬으로 따라가지 않는다.
	//
	// 세 종류를 스폰한다.
	//   HealOrb  — 몬스터 사망 위치에 확률로
	//   Item     — 처치 보상(RewardGranter.Roll 결과)을 실어 사망 위치 주변에 산포
	//   CombatOrb — 히어로 주변에 랜덤 간격으로
	//
	// **보상 지급은 여기가 아니라 DropObject 가 한다.** 여기서는 굴려 둔 결과를 실어 보내기만 하고,
	// 히어로가 획득 범위에 들어온 순간 DropObject 가 인벤에 넣는다.
	public sealed class DropManager : MonoSingleton<DropManager>
	{
		// 드랍 산포 반경 (사망 위치 주변)
		private const float ScatterRadius = 0.5f;

		// 프리팹 주소 — 씬 직렬화로 숨는 것을 막기 위해 코드 상수로 고정한다.
		private const string HealOrbAddress = "Prefab_HealOrb";
		private const string CombatOrbAddress = "Prefab_CombatOrb";
		private const string DropItemAddress = "Prefab_DropItem";
		private const string BossGimmickAddress = "Prefab_BossGimmickCore";

		// 대박 보상 연출 — 빛기둥과 전용 효과음(FMOD event:/SFX/jackpot_drop).
		private const string JackpotVfxAddress = "PixelFx_jackpot-beam";
		private const string JackpotSfxName = "jackpot_drop";

		// 몬스터 처치 시 회복 오브가 등장할 확률
		private const float HealOrbChance = 0.15f;

		// 전투 오브 생성 간격 범위(초)
		private const float OrbIntervalMin = 5f;
		private const float OrbIntervalMax = 10f;

		// 전투 오브가 히어로로부터 떨어져 생성될 거리 범위(유닛)
		private const float OrbSpawnDistMin = 2f;
		private const float OrbSpawnDistMax = 4f;

		[Header("풀 용량")]
		[SerializeField] private int _defaultPoolCapacity = 16;

		protected override bool Persistent => false;

		// 타입별 풀 / 풀 프리팹 주소(해제용)
		private readonly Dictionary<DropObjectType, DropObjectPool> _pools = new Dictionary<DropObjectType, DropObjectPool>();
		private readonly Dictionary<DropObjectType, string> _poolPaths = new Dictionary<DropObjectType, string>();

		// 다음 전투 오브 생성까지 남은 시간. 풀이 준비되기 전에는 카운트다운하지 않는다.
		private float _orbTimer;

		// 보상 1건을 담아 넘기기 위한 재사용 버퍼 — 스폰은 메인 스레드 단일 경로다.
		private readonly List<GrantedReward> _single = new List<GrantedReward>(1);

		// 바닥에 떨군 보상 드랍 — 던전 종료 시 일괄 획득·삭제용. 반환된 것은 순회할 때 걷어낸다.
		private readonly List<RewardDrop> _rewardDrops = new List<RewardDrop>();

		// 재능 자석 맥동이 끌어오는 중인 드랍과 끌어가는 히어로.
		private readonly List<RewardDrop> _pulledDrops = new List<RewardDrop>();
		private UnitBase _pullTarget;

		protected override void Awake()
		{
			base.Awake();
			EventManager.Instance.Subscribe<UnitDiedEvent>(onUnitDied);
			EventManager.Instance.Subscribe<JackpotDropEvent>(onJackpotDrop);
		}

		protected override void OnDestroy()
		{
			EventManager.Instance.Unsubscribe<UnitDiedEvent>(onUnitDied);
			EventManager.Instance.Unsubscribe<JackpotDropEvent>(onJackpotDrop);

			// 씬 언로드로 드랍이 통째로 사라지는 경로 — Clear 를 거치지 않아도 원장을 정리한다.
			FieldKillLedger.Instance.ResolveAll();
			base.OnDestroy();
		}

		// 전투씬 진입 시 1회 호출 — 이전 풀을 정리하고 세 종류를 미리 만들어 둔다.
		public async UniTask PrepareAsync(CancellationToken ct)
		{
			clearPools();

			await createPoolAsync(DropObjectType.HealOrb, HealOrbAddress, ct);
			await createPoolAsync(DropObjectType.CombatOrb, CombatOrbAddress, ct);
			await createPoolAsync(DropObjectType.Item, DropItemAddress, ct);
			await createPoolAsync(DropObjectType.BossGimmick, BossGimmickAddress, ct);

			resetOrbTimer();
		}

		// 던전 종료 시 호출 — 풀 일괄 정리.
		public void Clear()
		{
			_rewardDrops.Clear();
			_pulledDrops.Clear();
			clearPools();

			// 풀째 파괴된 드랍은 반환 콜백을 거치지 않는다 — 남은 처치 보상을 미획득으로 확정한다.
			FieldKillLedger.Instance.ResolveAll();
		}

		private void onJackpotDrop(JackpotDropEvent evt)
		{
			PlayJackpotBeam(evt.Position);
		}

		// 대박 빛기둥과 효과음 — 룬석 광산의 대박 광석도 쓴다.
		public static void PlayJackpotBeam(Vector2 pos)
		{
			VFXManager.Instance.PlayOneShot(JackpotVfxAddress, pos);
			AudioManager.Instance.PlaySFX(JackpotSfxName);
		}

		private void onUnitDied(UnitDiedEvent evt)
		{
			if (evt.UnitType != UnitType.Monster)
			{
				return;
			}

			// 회복 오브는 산포하지 않는다 — 쓰러진 자리에 그대로 뜬다.
			if (Random.value < HealOrbChance)
			{
				spawnDrop(DropObjectType.HealOrb, evt.Position);
			}
		}

		// 보스 전멸기 파훼용 코어를 center 주변 radius 원주에 균등 배치한다.
		// 스폰된 코어를 outSpawned 에 담아 돌려주므로, 파훼가 끝나면 호출자가 Recall 로 회수한다.
		// (코어는 수명이 없다 — 회수 책임이 전환 시퀀스에 있다)
		public void SpawnGimmicks(Vector2 center, float radius, int count,
			IBossGimmickListener listener, List<BossGimmickCore> outSpawned)
		{
			if (count <= 0 || outSpawned == null)
			{
				return;
			}

			DropObjectPool pool;
			if (_pools.TryGetValue(DropObjectType.BossGimmick, out pool) == false || pool == null)
			{
				Debug.LogError("[DropManager] BossGimmick 풀이 없어 파훼 기믹을 생성하지 못했다 — 전멸기를 막을 수단이 사라진다.");
				return;
			}

			// 시작 각도를 무작위로 돌려 매번 같은 자리에 뜨지 않게 한다.
			float startAngle = Random.value * Mathf.PI * 2f;
			float step = Mathf.PI * 2f / count;

			for (int i = 0; i < count; i++)
			{
				float angle = startAngle + step * i;
				Vector2 pos = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;

				BossGimmickCore core = pool.Spawn(pos) as BossGimmickCore;
				if (core == null)
				{
					Debug.LogError("[DropManager] BossGimmick 프리팹에 BossGimmickCore 컴포넌트가 없다.");
					return;
				}

				core.SetListener(listener);
				outSpawned.Add(core);
			}
		}

		// 굴려 둔 처치 보상을 사망 위치 주변에 흩뿌린다. 보상 1건당 오브젝트 1개다.
		// 지급은 히어로가 획득 범위에 들어왔을 때 DropObject 가 한다.
		// killIndex 가 0 이상이면 필드 배치 정산 대상이다 — 드랍마다 (killIndex, 보상 인덱스) 를 실어 원장에 결과를 남긴다.
		public void SpawnRewardDrops(Vector2 center, List<GrantedReward> rewards, int killIndex)
		{
			spawnDrops(center, rewards, killIndex, null);
		}

		// 균열 드랍(통로 처치 · 보물상자 · 보스)을 떨어뜨린다 — codes 는 보상마다 드랍 번호다. 주운 것만 판 정산이 지급한다.
		public void SpawnRunDrops(Vector2 center, List<GrantedReward> rewards, List<int> codes)
		{
			spawnDrops(center, rewards, -1, codes);
		}

		// 도전 콘텐츠 드랍을 튀어나오게 하고 바로 히어로에게 끌어온다 — 보여 주기만 하고 지급하지 않는다(지급은 클리어 정산).
		public void SpawnShowDrops(Vector2 center, List<GrantedReward> rewards)
		{
			int spawned = spawnDrops(center, rewards, -1, null);
			_pullTarget = findAliveHero();

			// spawnDrops 가 반환된 드랍을 걷어내 자리가 당겨질 수 있다 — 뒤에서부터 이번에 떨어뜨린 수만큼 본다.
			for (int i = _rewardDrops.Count - spawned; i < _rewardDrops.Count; i++)
			{
				_rewardDrops[i].SetShowOnly();
				_pulledDrops.Add(_rewardDrops[i]);
			}
		}

		// 바닥에 남은 보상 드랍을 모두 획득한다 — 필드 방 종료 시점.
		public void CollectAllRewardDrops()
		{
			for (int i = 0; i < _rewardDrops.Count; i++)
			{
				_rewardDrops[i].CollectNow();
			}

			_rewardDrops.Clear();
		}

		// 지금 주울 수 있는 보상 드랍을 모두 획득한다. 인벤토리가 가득 차 못 줍는 장비는 바닥에 둔다.
		public void CollectPickableRewardDrops()
		{
			for (int i = 0; i < _rewardDrops.Count; i++)
			{
				if (_rewardDrops[i] != null && _rewardDrops[i].IsPickupBlocked == false)
				{
					_rewardDrops[i].CollectNow();
				}
			}

			pruneReleasedDrops();
		}

		// 바닥에 남은 보상 드랍을 줍지 않은 채 거둔다 — 원장에 미획득으로 남아 그 뒤 처치를 보낼 수 있게 된다.
		public void DiscardRewardDrops()
		{
			for (int i = 0; i < _rewardDrops.Count; i++)
			{
				if (_rewardDrops[i] != null)
				{
					_rewardDrops[i].DespawnNow();
				}
			}

			_rewardDrops.Clear();
		}

		// 바닥의 보상 드랍을 모두 히어로에게 끌어온다 — 재능 자석 맥동. 지금 주울 수 없는 것(인벤토리 가득)은 두고 간다.
		public void PullAllRewardDrops(UnitBase target)
		{
			pruneReleasedDrops();
			_pullTarget = target;
			_pulledDrops.Clear();
			for (int i = 0; i < _rewardDrops.Count; i++)
			{
				if (_rewardDrops[i].IsPickupBlocked == false && _rewardDrops[i].IsPetOwned == false)
				{
					_pulledDrops.Add(_rewardDrops[i]);
				}
			}
		}

		private void FixedUpdate()
		{
			for (int i = _pulledDrops.Count - 1; i >= 0; i--)
			{
				RewardDrop drop = _pulledDrops[i];
				if (_pullTarget == null || _pullTarget.IsDead == true || drop == null || drop.IsGone == true || drop.IsPetOwned == true)
				{
					_pulledDrops.RemoveAt(i);
					continue;
				}

				drop.MagnetTick(_pullTarget.HitCenter);
			}
		}

		// 필드에서 방이 지워질 때 — 그 영역에 남은 드랍을 정리한다.
		// 보상 드랍은 이미 번 것이라 획득 처리하고, 회복 오브·전투 오브는 그냥 거둔다. 파훼 코어는 보스전 전용이라 건드리지 않는다.
		public void ClearInRect(Vector2 min, Vector2 max)
		{
			Dictionary<DropObjectType, DropObjectPool>.Enumerator e = _pools.GetEnumerator();
			while (e.MoveNext() == true)
			{
				if (e.Current.Key == DropObjectType.BossGimmick || e.Current.Value == null)
				{
					continue;
				}

				// 활성 드랍은 풀 오브젝트의 자식이다. 반환되면 꺼지므로 켜진 것만 본다.
				Transform root = e.Current.Value.transform;
				for (int i = 0; i < root.childCount; i++)
				{
					Transform child = root.GetChild(i);
					if (child.gameObject.activeSelf == false)
					{
						continue;
					}

					Vector3 pos = child.position;
					if (pos.x < min.x || pos.x > max.x || pos.y < min.y || pos.y > max.y)
					{
						continue;
					}

					DropObject drop = child.GetComponent<DropObject>();
					RewardDrop reward = drop as RewardDrop;
					if (reward != null)
					{
						reward.CollectNow();
					}
					else if (drop != null)
					{
						drop.DespawnNow();
					}
				}
			}
		}

		// 떨어뜨린 수를 돌려준다.
		private int spawnDrops(Vector2 center, List<GrantedReward> rewards, int killIndex, List<int> runCodes)
		{
			if (rewards == null || rewards.Count == 0)
			{
				return 0;
			}

			DropObjectPool pool;
			if (_pools.TryGetValue(DropObjectType.Item, out pool) == false || pool == null)
			{
				Debug.LogError("[DropManager] Item 풀이 없어 보상을 떨어뜨리지 못했다 — 보상이 유실된다.");
				return 0;
			}

			pruneReleasedDrops();
			int before = _rewardDrops.Count;

			for (int i = 0; i < rewards.Count; i++)
			{
				// 필드 대박 보상은 이미 지급됐다(MonsterKillReward) — 빛기둥만 띄운다.
				// 균열 대박 보상은 다른 드랍처럼 바닥에 떨어뜨리고 그 자리에 빛기둥을 세운다 — 주워야 받는다.
				bool runJackpot = rewards[i].isJackpot == true && runCodes != null;
				if (rewards[i].isJackpot == true && runJackpot == false)
				{
					continue;
				}

				Vector2 dropPos = randomAround(center);
				RewardDrop drop = pool.Spawn(dropPos) as RewardDrop;
				if (drop == null)
				{
					Debug.LogError("[DropManager] Item 풀의 프리팹이 RewardDrop 이 아니다 — 보상이 유실된다.");
					continue;
				}

				_single.Clear();
				_single.Add(rewards[i]);
				drop.SetPayload(_single);

				drop.SetLedgerTag(killIndex, i);
				if (runCodes != null)
				{
					drop.SetRunCode(runCodes[i]);
				}

				_rewardDrops.Add(drop);
				if (runJackpot == true)
				{
					PlayJackpotBeam(dropPos);
				}
			}

			_single.Clear();
			return _rewardDrops.Count - before;
		}

		// 이미 주웠거나 수명이 다해 반환된 드랍을 목록에서 걷어낸다 — 목록이 판 내내 자라지 않게 스폰 때마다 정리한다.
		private void pruneReleasedDrops()
		{
			for (int i = _rewardDrops.Count - 1; i >= 0; i--)
			{
				if (_rewardDrops[i] == null || _rewardDrops[i].IsGone == true)
				{
					_rewardDrops.RemoveAt(i);
				}
			}
		}

		private void Update()
		{
			tickOrbSpawn();
		}

		// 히어로 주변에 랜덤 간격으로 전투 오브를 놓는다. 풀이 없으면 아무 일도 하지 않는다.
		private void tickOrbSpawn()
		{
			if (_pools.ContainsKey(DropObjectType.CombatOrb) == false)
			{
				return;
			}

			_orbTimer -= Time.deltaTime;
			if (_orbTimer > 0f)
			{
				return;
			}

			resetOrbTimer();

			UnitBase hero = findAliveHero();
			if (hero == null)
			{
				return;		// 히어로가 없거나 죽은 동안은 건너뛴다 — 다음 간격에 다시 시도한다
			}

			spawnDrop(DropObjectType.CombatOrb, randomNear(hero.HitCenter));
		}

		private void resetOrbTimer()
		{
			_orbTimer = Random.Range(OrbIntervalMin, OrbIntervalMax);
		}

		private static UnitBase findAliveHero()
		{
			if (UnitManager.HasInstance == false)
			{
				return null;
			}

			IReadOnlyList<UnitBase> heroes = UnitManager.Instance.GetByType(UnitType.Hero);
			for (int i = 0; i < heroes.Count; i++)
			{
				if (heroes[i] != null && heroes[i].IsDead == false)
				{
					return heroes[i];
				}
			}

			return null;
		}

		// 지정 타입 드랍을 해당 위치에 그대로 스폰한다. 풀이 없으면 아무 일도 하지 않는다.
		private void spawnDrop(DropObjectType type, Vector2 pos)
		{
			DropObjectPool pool;
			if (_pools.TryGetValue(type, out pool) == false || pool == null)
			{
				return;
			}

			pool.Spawn(new Vector3(pos.x, pos.y, 0f));
		}

		private async UniTask createPoolAsync(DropObjectType type, string path, CancellationToken ct)
		{
			(bool canceled, GameObject prefab) = await ResourceManager.Instance.AcquireAsync<GameObject>(path, ct).SuppressCancellationThrow();
			if (canceled == true)
			{
				ct.ThrowIfCancellationRequested();
				return;
			}

			if (prefab == null)
			{
				Debug.LogError($"[DropManager] 드랍 프리팹 로드 실패: {path} (type={type})");
				return;
			}

			// await 사이 중복 생성 방지 가드 — 이미 만들어졌으면 방금 획득한 핸들만 해제
			if (_pools.ContainsKey(type) == true)
			{
				ResourceManager.Instance.Release(path);
				return;
			}

			GameObject go = new GameObject($"DropObjectPool_{type}");
			go.transform.SetParent(transform, false);
			go.SetActive(false);
			DropObjectPool pool = go.AddComponent<DropObjectPool>();
			pool.Setup(prefab, type, capacityFor(type));
			go.SetActive(true);

			_pools[type] = pool;
			_poolPaths[type] = path;
		}

		// 풀 GameObject 파괴(활성 드랍은 풀의 자식이라 함께 파괴됨) + 프리팹 Addressable 핸들 해제.
		private void clearPools()
		{
			Dictionary<DropObjectType, DropObjectPool>.Enumerator e = _pools.GetEnumerator();
			while (e.MoveNext())
			{
				DropObjectPool pool = e.Current.Value;
				if (pool != null)
				{
					Destroy(pool.gameObject);
				}
			}

			Dictionary<DropObjectType, string>.Enumerator pe = _poolPaths.GetEnumerator();
			while (pe.MoveNext())
			{
				ResourceManager.Instance.Release(pe.Current.Value);
			}

			_pools.Clear();
			_poolPaths.Clear();
		}

		private int capacityFor(DropObjectType type)
		{
			return _defaultPoolCapacity;
		}

		// 중심에서 OrbSpawnDist 범위의 랜덤 방향/거리 — 히어로 발밑에 겹쳐 뜨지 않게 한다.
		private static Vector2 randomNear(Vector2 center)
		{
			float angle = Random.Range(0f, Mathf.PI * 2f);
			float dist = Random.Range(OrbSpawnDistMin, OrbSpawnDistMax);
			return new Vector2(center.x + Mathf.Cos(angle) * dist, center.y + Mathf.Sin(angle) * dist);
		}

		private static Vector3 randomAround(Vector2 center)
		{
			Vector2 offset = Random.insideUnitCircle * ScatterRadius;
			return new Vector3(center.x + offset.x, center.y + offset.y, 0f);
		}
	}
}
