using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;
using ProjectOne.Event;
using ProjectOne.Flow;
using ProjectOne.Map;
using ProjectOne.UI;
using ProjectOne.Unit;
using ProjectOne.Projectile;
using ProjectOne.Audio;
using ProjectOne.Utils;
using ProjectOne.UserData;
using ProjectOne.Network;
using ProjectOne.Shared;
using ProjectOne.Summons;

namespace ProjectOne.Dungeon
{
	// 던전 한 판의 오케스트레이터(씬 배치). 지금 던전은 승급 시험 하나다.
	//
	// 맵 로드 → 히어로 스폰 → 모드 실행 → 서버 승급 판정 → 마을. 부활·결과창은 없다.
	public sealed class DungeonDirector : MonoBehaviour
	{
		// 히어로 배치 기준 위치
		private static readonly Vector3 HeroBasePos = new Vector3(0f, 0f, 0f);

		// UI 프리팹 주소(Addressable) — 씬 직렬화로 숨는 것을 막기 위해 코드 상수로 고정
		private const string ContinuePopupAddress = "UIPrefab_ContinuePopup";

		// 종료 메시지(통과·승급)를 띄워 두는 최소 시간(초).
		// 서버 응답이 이보다 늦으면 응답이 올 때까지 메시지를 띄운 채 기다린다.
		private const float ResultDelaySeconds = 3f;

		private DungeonContext _ctx;

		// 이번 판의 맵(MercenaryTrial.MapID).
		private int _mapId;

		// 전투 수명 토큰 — 종료(클리어/패배/강제퇴장) 시 취소해 진행 루프를 결정적으로 중단한다.
		private CancellationTokenSource _cts;

		private IStageMode _currentMode;
		private bool _ending;

		// 승급 시험 정산 응답 — 통신 실패면 null 로 끝난다.
		private UniTaskCompletionSource<MercenaryTrialSettleResponse> _trialTcs;

		// HUD 나가기를 눌렀는지 — true 면 통과로 치지 않는다.
		private bool _forcedLobbyReturn;

		// 남은 제한시간(초). 0 이하로 떨어지면 실패다.
		//
		// 제한시간은 웨이브 진행 규칙이 아니라 던전 한 판의 성격이므로 모드가 아니라 여기가 소유한다.
		// HUD 도 여기서 읽는다 — 모드와 UI 가 각자 타이머를 돌리면 조용히 어긋난다.
		private float _remainTime;

		// TimeLimit 이 0(무제한)인 단계에서는 시간을 세지 않는다.
		private bool _hasTimeLimit;

		private bool _timedOut;

		// 사망 연출·팝업 동안 남은시간을 멈춘다.
		//
		// timeScale 0 만으로 멈추던 것을 플래그로 바꾼 이유 — 사망 연출 3초는 timeScale 이 1이어야
		// 사망 애니메이션과 카메라 줌이 돈다. 그 구간에도 타이머는 멈춰 있어야 한다.
		private bool _timerPaused;

		// 플로우필드 재베이크 임계값 — 기준 히어로가 다른 셀로 이동했을 때만 재계산
		private Vector3Int _lastHeroCell = new Vector3Int(int.MinValue, int.MinValue, 0);

		private static DungeonDirector _instance;

		public static bool HasInstance => _instance != null;

		public static DungeonDirector Instance => _instance;

		// 남은 제한시간(초). 무제한 단계면 0 이다.
		public float RemainTime => _remainTime;

		// 진행 중인 던전 종류. 아직 Begin 전이면 None 이다.
		public EDT.Dungeon DungeonType => (_ctx != null) ? _ctx.DungeonType : EDT.Dungeon.None;

		// 진행 중인 단계. 아직 Begin 전이면 0 이다.
		public int Stage => (_ctx != null) ? _ctx.Stage : 0;

		// 진행 중인 모드. 모드별 HUD 가 진행 상태를 읽는다. 없으면 null.
		public IStageMode CurrentMode => _currentMode;

		// 던전 씬은 비어 있으므로 코드가 직접 생성한다.
		public static DungeonDirector EnsureInstance()
		{
			if (_instance != null)
			{
				return _instance;
			}

			GameObject go = new GameObject("DungeonDirector");
			_instance = go.AddComponent<DungeonDirector>();

			// 처치 경험치 지급기는 이벤트 구독형이라 킬이 나기 전에 살아 있어야 한다.
			ProjectOne.Monsters.MonsterKillReward.Instance.Touch();
			return _instance;
		}

		// 진입점 — DungeonState 가 씬 로드 후 호출한다. 맵 로드·히어로 스폰까지 await.
		public async UniTask Begin(DungeonContext ctx)
		{
			if (ctx == null)
			{
				Debug.LogError("[DungeonDirector] DungeonContext 가 null");
				return;
			}

			Table_MercenaryTrial.Row trial = Table_MercenaryTrial.Get(ctx.Stage);
			if (trial == null || trial.MapID <= 0)
			{
				Debug.LogError($"[DungeonDirector] 승급 시험 행 없음 — 계급 {ctx.Stage}");
				return;
			}

			_mapId = trial.MapID;
			_ctx = ctx;
			_cts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());

			// 이전 씬(마을·필드)의 유닛과 풀을 걷어낸다 — 세 디렉터가 같은 규약을 쓴다.
			// 풀 오브젝트는 씬 컨테이너 아래에 살아 씬과 함께 파괴되므로, 비우지 않으면
			// MonsterPoolHub 가 죽은 풀을 재사용해 스폰이 조용히 실패한다.
			Map.GameplaySceneSetup.ClearGameplayUnits();

			// 카메라 리그는 씬과 함께 파괴된다. 없으면 vcam 이 없어 화면이 히어로를 따라가지 않는다.
			await Map.GameplaySceneSetup.EnsureCameraAsync(_cts.Token);

			await loadMapAsync(_cts.Token);
			await spawnHeroAsync(_cts.Token);

			// 월드 오브젝트 풀(보스 파훼 기믹 등)은 보스가 나오기 전에 준비돼 있어야 한다.
			await DropManager.Instance.PrepareAsync(_cts.Token);

			// 유닛 위에 뜨는 게이지(보스 캐스팅·상호작용 진행)를 Canvas_World 에 올린다.
			await UIManager.Instance.EnsureWorldGaugeAsync(_cts.Token);

			// 던전 전용 HUD 는 startStage 앞에 세운다 — 시작 이벤트를 받아 첫 표시를 그린다.
			await UIManager.Instance.EnsureDungeonHudAsync(_ctx.DungeonType, _cts.Token);

			// 던전 입장은 항상 완전한 상태에서 시작한다 (기반테이블 5.3)
			healAllHeroes();

			startStage(trial.TimeLimit);

			// 진행 감시는 백그라운드로 — 여기서 await 를 끝내야 로딩 화면이 걷힌다.
			runGuardedAsync(_cts.Token).Forget();
		}

		// HUD 나가기 버튼 → 즉시 종료(승급 없음)
		public void RequestExit()
		{
			_forcedLobbyReturn = true;
			endDungeonAsync(false).Forget();
		}

		private void Update()
		{
			updateRemainTime();
			updateFlowFieldBake();
		}

		// 제한시간 카운트다운. 0 에 닿으면 진행 루프가 다음 프레임에 실패로 종료한다.
		private void updateRemainTime()
		{
			if (_hasTimeLimit == false || _timedOut == true || _ending == true || _timerPaused == true)
			{
				return;
			}

			_remainTime -= Time.deltaTime;
			if (_remainTime > 0f)
			{
				return;
			}

			_remainTime = 0f;
			_timedOut = true;
			Debug.Log($"[DungeonDirector] 제한시간 초과 — {_ctx.DungeonType} Stage {_ctx.Stage}");
		}

		private void OnDestroy()
		{
			if (_instance == this)
			{
				_instance = null;
			}

			if (_cts != null)
			{
				_cts.Cancel();
				_cts.Dispose();
				_cts = null;
			}

			// 정상 종료(cleanupAll)를 거치지 않고 씬이 바뀌는 경로(전투 중 마을 이동 등)에서도 던전 HUD 를 걷는다.
			// UIManager 가 영속이라 여기서 놓치면 마을까지 따라간다. 이미 걷혔으면 아무것도 하지 않는다.
			if (UIManager.HasInstance == true)
			{
				UIManager.Instance.ReleaseDungeonHud();
			}
		}

		// ── 진행 ──────────────────────────────────────────────────────

		private async UniTaskVoid runGuardedAsync(CancellationToken ct)
		{
			(bool cancelled, bool victory) = await runStageAsync(ct).SuppressCancellationThrow();
			if (cancelled == true)
			{
				return;
			}

			endDungeonAsync(victory).Forget();
		}

		private async UniTask<bool> runStageAsync(CancellationToken ct)
		{
			while (true)
			{
				DungeonResult result = _currentMode != null ? _currentMode.CheckResult() : DungeonResult.InProgress;
				if (result == DungeonResult.Cleared)
				{
					return true;
				}

				// 제한시간 초과는 되돌릴 수 없다 — 왜 끝났는지만 알리고 마을로 보낸다.
				if (_timedOut == true)
				{
					await showContinueAsync(ContinuePopupData.ForTimeout(), ct);
					return false;
				}

				// 승급 시험은 부활이 없다 — 패배를 알리고 마을로 보낸다(잃는 것은 없다).
				if (result == DungeonResult.Defeat)
				{
					_timerPaused = true;
					await DeathSequence.PlayAsync(ct);
					await showContinueAsync(ContinuePopupData.ForTrialDefeat(), ct);
					return false;
				}

				await UniTask.Yield(PlayerLoopTiming.Update, ct);
			}
		}

		private void startStage(int timeLimit)
		{
			_hasTimeLimit = timeLimit > 0;
			_remainTime = _hasTimeLimit ? timeLimit : 0f;
			_timedOut = false;
			_timerPaused = false;

			EventManager.Instance.Publish(new DungeonStageStartedEvent(_ctx.DungeonType, _ctx.Stage));

			_currentMode = StageModeFactory.Create(_ctx.DungeonType);
			if (_currentMode == null)
			{
				return;
			}

			_currentMode.SetupAsync(_ctx, _cts.Token).Forget();
		}

		private async UniTask loadMapAsync(CancellationToken ct)
		{
			await MapManager.Instance.LoadMapAsync(_mapId, ct);
			_lastHeroCell = new Vector3Int(int.MinValue, int.MinValue, 0);
		}

		private static async UniTask spawnHeroAsync(CancellationToken ct)
		{
			await UnitFactory.Instance.CreateHeroAsync(HeroBasePos, Faction.Player, true, ct);
		}

		private static void healAllHeroes()
		{
			if (UnitManager.HasInstance == false)
			{
				return;
			}

			IReadOnlyList<UnitBase> heroes = UnitManager.Instance.GetByType(UnitType.Hero);
			for (int i = 0; i < heroes.Count; i++)
			{
				UnitBase hero = heroes[i];
				if (hero != null && hero.Vitals != null)
				{
					hero.Vitals.FullHeal();
				}
			}
		}

		// 팝업이 떠 있는 동안 게임을 멈춘다.
		//
		// 남은 제한시간은 updateRemainTime 이 Time.deltaTime 으로 깎으므로 timeScale 0 만으로 함께 멈춘다 —
		// 정지 플래그를 따로 두면 두 벌이 되어 한쪽만 풀리는 사고가 난다.
		private async UniTask showContinueAsync(ContinuePopupData data, CancellationToken ct)
		{
			Time.timeScale = 0f;

			ContinuePopup popup = await UIManager.Instance.OpenWindowAsync<ContinuePopup>(ContinuePopupAddress, ct);
			if (popup != null)
			{
				await popup.ShowAsync(data, ct);
				await UIManager.Instance.CloseWindowAsync(false);
			}

			Time.timeScale = 1f;
		}

		// ── 종료 ──────────────────────────────────────────────────────

		// 서버 승급 판정만 받고 마을로 간다.
		private async UniTaskVoid endDungeonAsync(bool victory)
		{
			if (_ending == true)
			{
				return;
			}

			_ending = true;
			Debug.Log($"[DungeonDirector] 던전 종료 victory={victory} — {_ctx.DungeonType} Stage {_ctx.Stage}");

			await endTrialAsync(victory);
			cleanupAll();
			await GameFlow.Instance.ChangeStateAsync(new TownState());
		}

		// 결과를 서버에 보내 승급을 확정한다. 클리어면 메시지를 띄워 두고 응답과 메시지 시간을 같이 기다린다.
		// 실패(패배·시간 초과·강제 귀환)도 보내 런을 닫는다 — 응답은 기다리지 않는다.
		private async UniTask endTrialAsync(bool victory)
		{
			bool cleared = victory == true && _forcedLobbyReturn == false;
			if (_ctx.TrialRunId <= 0)
			{
				Debug.Log($"[DungeonDirector] 승급 시험 로컬 런 — 정산 없음 (cleared={cleared})");
				return;
			}

			if (cleared == false)
			{
				NetworkManager.Instance.RequestMercenaryTrialSettle(_ctx.TrialRunId, false, null);
				return;
			}

			DungeonMessage message = UIManager.HasInstance ? UIManager.Instance.DungeonMessage : null;
			if (message != null)
			{
				message.ShowClear("시험 통과!");
			}

			UniTask delay = UniTask.Delay(System.TimeSpan.FromSeconds(ResultDelaySeconds), cancellationToken: _cts.Token);

			_trialTcs = new UniTaskCompletionSource<MercenaryTrialSettleResponse>();
			NetworkManager.Instance.RequestMercenaryTrialSettle(_ctx.TrialRunId, true, onTrialSettled);
			MercenaryTrialSettleResponse resp = await _trialTcs.Task;
			await delay;

			if (resp == null || resp.mercenary == null)
			{
				return;
			}

			Account.Instance.Mercenary.ApplyServer(resp.mercenary, -1);
			if (message == null)
			{
				return;
			}

			if (resp.promoted == true)
			{
				Table_MercenaryRank.Row row = Account.Instance.Mercenary.Row;
				message.ShowClear(((row != null) ? row.Name : string.Empty) + " 계급 승급!");
			}
			else
			{
				Debug.LogWarning($"[DungeonDirector] 승급 거절: {resp.error}");
				message.ShowFailed("승급 실패");
			}

			await UniTask.Delay(System.TimeSpan.FromSeconds(ResultDelaySeconds), cancellationToken: _cts.Token);
		}

		private void onTrialSettled(bool success, MercenaryTrialSettleResponse data, string error)
		{
			if (success == false || data == null)
			{
				Debug.LogError($"[DungeonDirector] 승급 시험 정산 실패: {error}");
				_trialTcs.TrySetResult(null);
				return;
			}

			_trialTcs.TrySetResult(data);
		}

		// ── 정리 ──────────────────────────────────────────────────────

		// 던전 종료 시 유닛/스폰/풀/맵 일괄 정리.
		// 전투씬 수명 매니저는 씬과 함께 파괴되지만, 영속(DontDestroyOnLoad) 매니저는 명시적으로 비운다.
		private void cleanupAll()
		{
			if (UnitManager.HasInstance == true)
			{
				UnitManager.Instance.ClearAll();
			}

			if (MonsterSpawnManager.HasInstance == true)
			{
				MonsterSpawnManager.Instance.Clear();
			}

			if (SummonManager.HasInstance == true)
			{
				SummonManager.Instance.ReleaseAll();
			}

			MonsterPoolHub.Instance.Clear();
			SummonPoolHub.Instance.Clear();

			if (DropManager.HasInstance == true)
			{
				DropManager.Instance.Clear();
			}

			if (UIManager.HasInstance == true)
			{
				UIManager.Instance.ReleaseWorldGauge();
				UIManager.Instance.ReleaseDungeonHud();
			}

			if (MapManager.HasInstance == true)
			{
				MapManager.Instance.UnloadMap();
			}

			ProjectileManager.Instance.Clear();
			VFXManager.Instance.Clear();
			AudioManager.Instance.Clear();
		}

		// 기준 히어로의 셀 변경 시에만 플로우필드 재베이크
		private void updateFlowFieldBake()
		{
			if (MapManager.HasInstance == false || MapManager.Instance.HasMap == false)
			{
				return;
			}

			UnitBase hero = findFirstAliveHero();
			if (hero == null)
			{
				return;
			}

			Vector3Int currentCell = MapManager.Instance.WorldToCell(hero.transform.position);
			if (currentCell == _lastHeroCell)
			{
				return;
			}

			_lastHeroCell = currentCell;
			MapManager.Instance.BakeFlowField(hero.transform.position);
		}

		private static UnitBase findFirstAliveHero()
		{
			if (UnitManager.HasInstance == false)
			{
				return null;
			}

			IReadOnlyList<UnitBase> heroes = UnitManager.Instance.GetByType(UnitType.Hero);
			for (int i = 0; i < heroes.Count; i++)
			{
				UnitBase h = heroes[i];
				if (h != null && h.IsDead == false)
				{
					return h;
				}
			}

			return null;
		}
	}
}
