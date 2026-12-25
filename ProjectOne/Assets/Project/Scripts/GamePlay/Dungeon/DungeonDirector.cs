using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;
using ProjectOne.CameraSystem;
using ProjectOne.Challenges;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Map;
using ProjectOne.UI;
using ProjectOne.Unit;
using ProjectOne.Projectile;
using ProjectOne.Reward;
using ProjectOne.Audio;
using ProjectOne.Utils;
using ProjectOne.UserData;
using ProjectOne.Network;
using ProjectOne.Shared;
using ProjectOne.Summons;
using ProjectOne.Localizing;

namespace ProjectOne.Dungeon
{
	// 던전 한 판의 오케스트레이터(씬 배치). 던전은 승급 시험 · 월드보스 · 도전 콘텐츠다.
	//
	// 승급 시험: 맵 로드 → 히어로 스폰 → 모드 실행 → 서버 승급 판정 → 마지막 사냥터. 부활·결과창은 없다.
	// 월드보스 : 맵 로드 → 히어로 스폰 → 모드 실행 → 서버 정산 → 결과창 → [다시 열기] 면 로딩 없이 아레나 안에서 다시,
	//            [나가기] 면 마지막 사냥터, [포탈 화면] 이면 마지막 사냥터에서 포탈 화면을 연다.
	// 도전 콘텐츠: 맵 로드 → 히어로 스폰 → 모드 실행 → 클리어면 서버 정산 → 결과창 → [다음 단계] · [다시 하기] 면 로딩 없이 다시,
	//            [나가기] 면 마지막 사냥터 (도전콘텐츠 설계 2.1).
	public sealed class DungeonDirector : MonoBehaviour
	{
		// 히어로 배치 기준 위치
		private static readonly Vector3 HeroBasePos = new Vector3(0f, 0f, 0f);

		// 종료 메시지(통과·승급)를 띄워 두는 최소 시간(초).
		// 서버 응답이 이보다 늦으면 응답이 올 때까지 메시지를 띄운 채 기다린다.
		private const float ResultDelaySeconds = 3f;

		private DungeonContext _ctx;

		// 이번 판의 맵(MercenaryTrial.MapID · WorldBoss.MapID).
		private int _mapId;

		// 전투 수명 토큰 — 종료(클리어/패배/강제퇴장) 시 취소해 진행 루프를 결정적으로 중단한다.
		private CancellationTokenSource _cts;

		// 판(모드) 하나의 수명 토큰 — 월드보스 [다시 열기] 때 이전 판의 모드를 끊는다. _cts 에 묶여 있다.
		private CancellationTokenSource _stageCts;

		// 월드보스 정산 응답 대기.
		private UniTaskCompletionSource _worldBossTcs;

		// 판을 시작한 시각(Time.timeAsDouble) — 보스 처치 시간을 잰다. timeScale 0 으로 멈춘 창(결과창 · 부활 창)의 시간만 빠진다.
		private double _stageStartTime;

		// 이번 월드보스 판의 정산을 보냈는가 — 안 보낸 채 나가면 실패로 닫는다.
		private bool _worldBossSettled;

		// 도전 콘텐츠의 이번 판을 서버에 닫았는가 — 안 닫은 채 나가면 실패로 닫는다.
		private bool _challengeSettled;

		private readonly List<GrantedReward> _challengeRewards = new List<GrantedReward>();

		// 결과창 동안 게임을 멈췄는가 — 멈춘 채 씬이 바뀌면 되돌린다.
		private bool _resultPaused;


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

		// 균열 통로 동안 제한 시간을 세지 않는다 — 시계는 보스 구역에 들어가서 돈다(균열 설계 4.3).
		private bool _timerHeld;

		// 플로우필드 재베이크 임계값 — 기준 히어로가 다른 셀로 이동했을 때만 재계산
		private Vector3Int _lastHeroCell = new Vector3Int(int.MinValue, int.MinValue, 0);

		private static DungeonDirector _instance;

		public static bool HasInstance => _instance != null;

		public static DungeonDirector Instance => _instance;

		// 남은 제한시간(초). 무제한 단계면 0 이다.
		public float RemainTime => _remainTime;

		// 제한시간이 지났다 — 월드보스는 이 뒤로 광폭화 상태로 계속 싸운다.
		public bool IsTimedOut => _timedOut;

		// 진행 중인 던전 종류. 아직 Begin 전이면 None 이다.
		public EDT.Dungeon DungeonType => (_ctx != null) ? _ctx.DungeonType : EDT.Dungeon.None;

		// 진행 중인 단계. 아직 Begin 전이면 0 이다.
		public int Stage => (_ctx != null) ? _ctx.Stage : 0;

		// 히어로가 서는 아레나 입구 — 균열 보스 구역으로 넘어올 때도 여기에 선다.
		public static Vector2 HeroStartPosition => HeroBasePos;

		// 균열 통로 동안 제한 시간을 멈춘다 / 다시 센다.
		public void HoldTimeLimit(bool hold)
		{
			_timerHeld = hold;
		}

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

			if (resolveStage(ctx, out int mapId, out int timeLimit) == false)
			{
				return;
			}

			_mapId = mapId;
			_ctx = ctx;
			_cts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());

			// 이전 씬(필드)의 유닛과 풀을 걷어낸다 — 세 디렉터가 같은 규약을 쓴다.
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

			beginChallengeRun();
			startStage(timeLimit);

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
			if (_hasTimeLimit == false || _timedOut == true || _ending == true || _timerPaused == true || _timerHeld == true)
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

			if (_stageCts != null)
			{
				_stageCts.Dispose();
				_stageCts = null;
			}

			// 도전 콘텐츠의 처치 집계를 다음 씬까지 켜 두지 않는다.
			ChallengeRun.End();

			// 결과창을 띄운 채 씬이 바뀌는 경로(타이틀 복귀 등) — 멈춘 시간을 되돌린다.
			if (_resultPaused == true)
			{
				Time.timeScale = 1f;
				_resultPaused = false;
			}

			// 정상 종료(cleanupAll)를 거치지 않고 씬이 바뀌는 경로(타이틀 복귀 등)에서도 던전 HUD 를 걷는다.
			// UIManager 가 영속이라 여기서 놓치면 필드까지 따라간다. 이미 걷혔으면 아무것도 하지 않는다.
			if (UIManager.HasInstance == true)
			{
				UIManager.Instance.ReleaseDungeonHud();
			}
		}

		// ── 진행 ──────────────────────────────────────────────────────

		// 월드보스와 도전 콘텐츠는 다시 시작할 때마다 같은 루프로 다음 판을 감시한다.
		private async UniTaskVoid runGuardedAsync(CancellationToken ct)
		{
			while (true)
			{
				(bool cancelled, bool victory) = await runStageAsync(ct).SuppressCancellationThrow();
				if (cancelled == true || _ending == true)
				{
					return;
				}

				if (_ctx.DungeonType == EDT.Dungeon.Trial)
				{
					endDungeonAsync(victory).Forget();
					return;
				}

				UniTask<bool> finish = (_ctx.ChallengeRun != null) ? finishChallengeAsync(victory, ct) : finishWorldBossAsync(victory, ct);
				(bool resultCancelled, bool reopened) = await finish.SuppressCancellationThrow();
				if (resultCancelled == true)
				{
					return;
				}

				if (reopened == false)
				{
					endDungeonAsync(false).Forget();
					return;
				}
			}
		}

		private async UniTask<bool> runStageAsync(CancellationToken ct)
		{
			while (true)
			{
				// 전투 중 나가기로 이미 끝내는 중이다 — 비운 집계를 클리어로 읽지 않게 판정을 멈춘다.
				if (_ending == true)
				{
					return false;
				}

				DungeonResult result = _currentMode != null ? _currentMode.CheckResult() : DungeonResult.InProgress;

				// 제한시간이 지난 뒤의 처치는 실패다 — 서버도 제한 시간(+여유) 뒤의 처치를 인정하지 않는다(WorldBossRules.IsSuccess).
				if (result == DungeonResult.Cleared)
				{
					return _timedOut == false;
				}

				// 월드보스는 판을 끝내지 않고 보스를 광폭화시킨다(설계 6.5) — 결과창은 처치든 패배든 시간 초과로 알린다.
				WorldBossMode worldBossMode = _currentMode as WorldBossMode;
				if (_timedOut == true && worldBossMode != null)
				{
					worldBossMode.StartBerserk();
				}

				// 도전 콘텐츠는 결과창이 이유를 알린다.
				if (_timedOut == true && _ctx.ChallengeRun != null)
				{
					return false;
				}

				// 제한시간 초과는 되돌릴 수 없다 — 왜 끝났는지만 알리고 마지막 사냥터로 보낸다.
				if (_timedOut == true && worldBossMode == null)
				{
					await ContinuePopup.ShowPausedAsync(ContinuePopupData.ForTimeout(), ct);
					return false;
				}

				// 부활이 없다 — 패배를 알리고 마지막 사냥터로 보낸다. 승급 시험은 잃는 것이 없고, 월드보스는 결과창이 알린다.
				// 균열은 포탈이 남아 있으면 마지막으로 지난 자리에서 다시 시작한다(균열 설계 4.3).
				if (result == DungeonResult.Defeat)
				{
					_timerPaused = true;
					await DeathSequence.PlayAsync(ct);
					if (worldBossMode != null && worldBossMode.TryUsePortal() == true)
					{
						await ContinuePopup.ShowPausedAsync(ContinuePopupData.ForRiftDeath(worldBossMode.PortalsLeft), ct);
						reviveHeroesAt(worldBossMode.RespawnPosition);
						_timerPaused = false;
						continue;
					}

					if (_ctx.DungeonType == EDT.Dungeon.Trial)
					{
						await ContinuePopup.ShowPausedAsync(ContinuePopupData.ForTrialDefeat(), ct);
					}

					return false;
				}

				await UniTask.Yield(PlayerLoopTiming.Update, ct);
			}
		}

		private void startStage(int timeLimit)
		{
			_hasTimeLimit = timeLimit > 0;
			_remainTime = _hasTimeLimit ? timeLimit : 0f;
			_stageStartTime = Time.timeAsDouble;
			_timedOut = false;
			_timerPaused = false;
			_timerHeld = false;

			EventManager.Instance.Publish(new DungeonStageStartedEvent(_ctx.DungeonType, _ctx.Stage));

			_currentMode = StageModeFactory.Create(_ctx.DungeonType);
			if (_currentMode == null)
			{
				return;
			}

			// 판마다 토큰을 새로 묶는다 — 다시 열면 이전 판의 모드가 남아 돌지 않게 끊는다.
			if (_stageCts != null)
			{
				_stageCts.Cancel();
				_stageCts.Dispose();
			}

			_stageCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
			_currentMode.SetupAsync(_ctx, _stageCts.Token).Forget();
		}

		// 단계 행에서 맵과 제한 시간을 찾는다 — 승급 시험은 MercenaryTrial, 월드보스는 WorldBoss + 균열 옵션, 도전 콘텐츠는 Challenge.
		private static bool resolveStage(DungeonContext ctx, out int mapId, out int timeLimit)
		{
			mapId = 0;
			timeLimit = 0;

			if (ctx.DungeonType == EDT.Dungeon.WorldBoss)
			{
				Table_WorldBoss.Row boss = Table_WorldBoss.Get(ctx.Stage);
				if (boss == null || boss.MapID <= 0)
				{
					Debug.LogError($"[DungeonDirector] 월드보스 행 없음 — 보스 {ctx.Stage}");
					return false;
				}

				mapId = boss.MapID;
				timeLimit = WorldBossRules.GetTimeLimit(boss, ctx.WorldBossOptions);
				return true;
			}

			if (ctx.ChallengeRun != null)
			{
				Table_Challenge.Row challenge = Table_Challenge.Get(ctx.ChallengeRun.challengeId);
				if (challenge == null || ChallengeRules.GetStage(challenge.ID, ctx.ChallengeRun.stage) == null)
				{
					Debug.LogError($"[DungeonDirector] 도전 콘텐츠 행 없음 — {ctx.ChallengeRun.challengeId} / {ctx.ChallengeRun.stage}단계");
					return false;
				}

				mapId = challenge.MapID;
				timeLimit = challenge.TimeLimit;
				return true;
			}

			Table_MercenaryTrial.Row trial = Table_MercenaryTrial.Get(ctx.Stage);
			if (trial == null || trial.MapID <= 0)
			{
				Debug.LogError($"[DungeonDirector] 승급 시험 행 없음 — 작위 {ctx.Stage}");
				return false;
			}

			mapId = trial.MapID;
			timeLimit = trial.TimeLimit;
			return true;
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

		// ── 종료 ──────────────────────────────────────────────────────

		// 승급 시험은 서버 승급 판정을 받고, 월드보스는 정산하지 않은 판을 실패로 닫고 마지막 사냥터로 간다 (월드진행 설계 7.5).
		private async UniTaskVoid endDungeonAsync(bool victory)
		{
			if (_ending == true)
			{
				return;
			}

			_ending = true;

			// 진행 중인 모드를 멈춘다 — 전투 중 나가기에서 정리된 맵에 몬스터를 더 부르지 않게 한다.
			if (_stageCts != null)
			{
				_stageCts.Cancel();
			}

			Debug.Log($"[DungeonDirector] 던전 종료 victory={victory} — {_ctx.DungeonType} Stage {_ctx.Stage}");

			if (_ctx.DungeonType == EDT.Dungeon.WorldBoss)
			{
				collectRunDrops();
				abandonWorldBossRun();
			}
			else if (_ctx.ChallengeRun != null)
			{
				closeChallengeRun();
			}
			else
			{
				await endTrialAsync(victory);
			}

			cleanupAll();
			await MapNavigator.EnterHuntFieldAsync();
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
				message.ShowClear(Loc.Get(Localization.Trial_Passed));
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

			Account.Instance.Mercenary.ApplyServer(resp.mercenary);
			if (message == null)
			{
				return;
			}

			if (resp.promoted == true)
			{
				Table_MercenaryRank.Row row = Account.Instance.Mercenary.Row;
				message.ShowClear(Loc.Format(Localization.Trial_RankUp, (row != null) ? Loc.Get(row.Name) : string.Empty));
			}
			else
			{
				Debug.LogWarning($"[DungeonDirector] 승급 거절: {resp.error}");
				message.ShowFailed(Loc.Get(Localization.Trial_PromoteFailed));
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

		// ── 월드보스 ──────────────────────────────────────────────────

		// 판 끝. 보스를 쓰러뜨렸으면 입장 때 정한 하루 첫 처치 · 첫 처치로 보스 보상을 쓰러진 자리에 떨어뜨리고 나가는 포탈을 연다 —
		// 히어로가 포탈에 닿으면 결과창을 띄우고, [닫기] 로 닫으면 포탈에서 물러났다 다시 닿을 때 또 띄운다. 쓰러져 판이 닫혔으면 바로 띄운다.
		// 결과창은 주운 전리품을 보일 뿐 따로 주는 보상은 없다. [나가기] · [포탈 화면] · [다시 열기] 를 고르면 판을 정산한다(주운 것만 지급).
		// [다시 열기] 로 새 판을 받았으면 아레나 안에서 다시 시작하고 true. 서버가 거절하면 결과창으로 돌아간다.
		private async UniTask<bool> finishWorldBossAsync(bool victory, CancellationToken ct)
		{
			_timerPaused = true;

			WorldBossMode mode = _currentMode as WorldBossMode;
			WorldBossResultData data = (victory == true) ? markWorldBossKilled() : failResult();

			bool exitPortal = victory == true && mode != null && mode.HasExitPortal == true;
			if (victory == true && mode != null)
			{
				await mode.DropBossLootAsync(_ctx.WorldBossDaily, _ctx.WorldBossFirstKill, ct);
			}

			data.closable = exitPortal;
			while (true)
			{
				if (exitPortal == true)
				{
					await mode.WaitExitPortalAsync(ct);
				}

				// 판이 끝날 때 바닥에 남은 것 가운데 주울 수 있는 것은 줍는다(균열 설계 7.2) — 인벤토리가 가득 차면 장비는 두고 간다.
				collectRunDrops();

				Time.timeScale = 0f;
				_resultPaused = true;
				WorldBossResultChoice choice = await UIManager.Instance.ShowWorldBossResultPopupAsync(data, ct);
				if (choice == WorldBossResultChoice.Close)
				{
					Time.timeScale = 1f;
					_resultPaused = false;
					await mode.WaitLeaveExitPortalAsync(ct);
					continue;
				}

				// 판을 떠난다 — 다시 열면 서버의 판이 바뀌므로 정산 응답을 받은 뒤에 연다.
				if (_worldBossSettled == false)
				{
					await settleWorldBossAsync(ct);
				}

				if (choice == WorldBossResultChoice.Portal)
				{
					Table_WorldBoss.Row boss = Table_WorldBoss.Get(_ctx.Stage);
					WorldScreen.SetPendingRift((boss != null) ? boss.WorldID : 0);
				}

				if (choice != WorldBossResultChoice.Reopen)
				{
					break;
				}

				// 같은 옵션으로 다시 연다 — 소환석을 켠 판이었어도 지금 쓸 수 없으면 끄고 연다(균열 설계 8장).
				bool useStone = _ctx.WorldBossUseStone == true && WorldBossEntry.CanUseStone(_ctx.Stage) == true;
				WorldBossRunDto run = await WorldBossEntry.StartAsync(_ctx.Stage, _ctx.WorldBossOptions, useStone, ct);
				if (run != null)
				{
					Time.timeScale = 1f;
					_resultPaused = false;
					restartWorldBoss(run);
					return true;
				}
			}

			Time.timeScale = 1f;
			_resultPaused = false;
			return false;
		}

		// 보스를 쓰러뜨렸다 — 처치 시간을 판 기록에 적고(정산이 서버에 보낸다), 하루 첫 처치 사용 · 옵션 기록 · 도감을 로컬에 먼저 반영한다.
		// 서버 인정은 판 정산에서 하고, 그 응답(WorldBossEntry.ApplySettled)이 서버 값으로 다시 맞춘다.
		private WorldBossResultData markWorldBossKilled()
		{
			long elapsedMs = (long)((Time.timeAsDouble - _stageStartTime) * 1000.0);
			RiftLoot.MarkBossKilled(elapsedMs);

			bool useFreeDay = _ctx.WorldBossDaily == true && _ctx.WorldBossUseStone == false;
			bool newRecord = FieldProgress.MarkWorldBossKilled(_ctx.Stage, useFreeDay, _ctx.WorldBossDay, _ctx.WorldBossOptions, elapsedMs);

			// 도감 처치 수(표시용) — 서버도 정산에서 센다.
			Table_WorldBoss.Row codexBoss = Table_WorldBoss.Get(_ctx.Stage);
			if (codexBoss != null)
			{
				Account.Instance.Codex.CountKill(codexBoss.MonsterID);
			}

			EventManager.Instance.Publish(new WorldBossKilledEvent(_ctx.Stage));
			return WorldBossResultData.ForVictory(RiftLoot.Loot, _ctx.WorldBossFirstKill, elapsedMs, _ctx.WorldBossOptions.Length, _ctx.WorldBossDaily, newRecord, RiftChain.Kills, RiftChain.BestChain);
		}

		// 실패 판 결과 — 주운 전리품을 함께 보인다.
		private WorldBossResultData failResult()
		{
			WorldBossResultData data = (_timedOut == true) ? WorldBossResultData.ForTimeout(RiftChain.Kills, RiftChain.BestChain) : WorldBossResultData.ForDefeat(RiftChain.Kills, RiftChain.BestChain);
			data.rewards = RiftLoot.Loot;
			return data;
		}

		// 판 정산을 보내고 응답을 기다린다 — 주운 것만 지급되고, 클라이언트는 주울 때 이미 받았다. 로컬 판은 보내지 않는다.
		private async UniTask settleWorldBossAsync(CancellationToken ct)
		{
			_worldBossSettled = true;
			if (_ctx.WorldBossRunId <= 0)
			{
				return;
			}

			// 정산이 통신 실패로 끝나도 다음 접속이 마지막에 주운 것까지 정산하게 먼저 적는다.
			RiftLoot.Save();
			_worldBossTcs = new UniTaskCompletionSource();
			NetworkManager.Instance.RequestWorldBossSettle(RiftLoot.BuildRequest(_ctx.WorldBossRunId), onWorldBossSettled);
			await _worldBossTcs.Task.AttachExternalCancellation(ct);
			_worldBossTcs = null;
		}

		// 판이 끝나면 바닥에 남은 전리품 가운데 주울 수 있는 것을 줍는다 — 인벤토리가 가득 차 못 줍는 장비는 두고 간다.
		// 종료 중(씬 해제)에는 DropManager 가 먼저 사라질 수 있다.
		private static void collectRunDrops()
		{
			if (DropManager.HasInstance == true)
			{
				DropManager.Instance.CollectPickableRewardDrops();
			}
		}

		// 정산하지 않고 나가는 판(HUD 나가기 등)도 정산한다 — 주운 것은 실패 판이라도 갖고 나간다(균열 설계 4.3).
		// 나가기를 막지 않게 응답은 기다리지 않는다. 주운 것은 이미 받았고, 처치가 인정됐으면 응답이 오는 대로 기록을 맞춘다(onAbandonSettled).
		private void abandonWorldBossRun()
		{
			if (_ctx.WorldBossRunId > 0 && _worldBossSettled == false)
			{
				_worldBossSettled = true;
				RiftLoot.Save();
				NetworkManager.Instance.RequestWorldBossSettle(RiftLoot.BuildRequest(_ctx.WorldBossRunId), onAbandonSettled);
			}
		}

		// 서버에 닿았으면 기기에 남긴 판 기록을 지운다(RiftRunStore). 처치가 인정됐으면 서버의 기록으로 맞춘다.
		private static void onAbandonSettled(bool success, WorldBossSettleResponse data, string error)
		{
			if (RiftLoot.IsSettleReached(success, data) == true)
			{
				RiftRunStore.Delete();
			}

			if (success == true)
			{
				WorldBossEntry.ApplySettled(data);
			}

			if (success == false)
			{
				Debug.LogError($"[DungeonDirector] 균열 나가기 정산 실패: {error}");
			}
		}

		private void onWorldBossSettled(bool success, WorldBossSettleResponse data, string error)
		{
			onAbandonSettled(success, data, error);
			if (_worldBossTcs != null)
			{
				_worldBossTcs.TrySetResult();
			}
		}

		// 다시 열기 — 로딩 없이 아레나를 정리하고 새 판을 시작한다.
		private void restartWorldBoss(WorldBossRunDto run)
		{
			_ctx.WorldBossOptions = (run.options != null) ? run.options : System.Array.Empty<int>();
			_ctx.WorldBossUseStone = run.useStone;
			_ctx.WorldBossChests = run.chests;
			_ctx.WorldBossSeed = run.seed;
			_ctx.WorldBossDay = run.day;
			_ctx.WorldBossDaily = run.daily;
			_ctx.WorldBossFirstKill = run.firstKill;
			_ctx.WorldBossRunId = run.runId;
			_worldBossSettled = false;
			clearArena();

			startStage(WorldBossRules.GetTimeLimit(Table_WorldBoss.Get(_ctx.Stage), _ctx.WorldBossOptions));
		}

		// 균열에서 쓰러졌다 포탈로 다시 시작 — 쓰러진 히어로를 pos 에 되살린다.
		private static void reviveHeroesAt(Vector2 pos)
		{
			if (UnitManager.HasInstance == false)
			{
				return;
			}

			IReadOnlyList<UnitBase> heroes = UnitManager.Instance.GetByType(UnitType.Hero);
			for (int i = 0; i < heroes.Count; i++)
			{
				UnitBase hero = heroes[i];
				if (hero != null && hero.IsDead == true)
				{
					hero.transform.position = pos;
					CameraManager.Instance.SetFollowTarget(hero.transform);
				}
			}

			// 옮긴 자리에서 바로 굽는다 — 칸이 바뀔 때만 굽는 진행 루프를 기다리지 않게(WorldBossMode.moveHero 와 같은 규칙).
			MapManager.Instance.BakeFlowField(pos);
			reviveDeadHeroes();
		}

		// 패배한 판을 다시 열 때 — 쓰러진 히어로를 그 자리에서 되살리고 사망 연출 줌을 되돌린다(필드 부활과 같은 방식).
		private static void reviveDeadHeroes()
		{
			if (UnitManager.HasInstance == false)
			{
				return;
			}

			bool revived = false;
			IReadOnlyList<UnitBase> heroes = UnitManager.Instance.GetByType(UnitType.Hero);
			for (int i = 0; i < heroes.Count; i++)
			{
				UnitBase hero = heroes[i];
				if (hero == null || hero.IsDead == false)
				{
					continue;
				}

				hero.OnSpawnReset(hero.transform.position);
				EventManager.Instance.Publish(new UnitSpawnedEvent(hero, UnitType.Hero, hero.GetID(), 0));
				revived = true;
			}

			if (revived == true)
			{
				DeathSequence.ResetZoom();
			}
		}

		// ── 도전 콘텐츠 ───────────────────────────────────────────────

		private void beginChallengeRun()
		{
			if (_ctx.ChallengeRun != null)
			{
				_challengeSettled = false;
				ChallengeRun.Begin(_ctx.ChallengeRun);
			}
		}

		// 정산하지 않은 판을 실패로 닫는다 — 실패 · 시간 초과 · 나가기.
		private void closeChallengeRun()
		{
			if (_challengeSettled == false)
			{
				_challengeSettled = true;
				ChallengeEntry.SettleFailed(_ctx.ChallengeRun);
			}

			ChallengeRun.End();
		}

		// 판 끝. 클리어면 정산해 보상을 받고, 실패면 판만 닫는다. 결과창에서 다시 시작을 고르면 새 판을 받아 아레나 안에서 시작하고 true.
		private async UniTask<bool> finishChallengeAsync(bool victory, CancellationToken ct)
		{
			_timerPaused = true;
			ChallengeRun.StopCounting();

			int elapsedMs = Mathf.RoundToInt((Table_Challenge.Get(_ctx.ChallengeRun.challengeId).TimeLimit - _remainTime) * 1000f);
			ChallengeResultData data = (_timedOut == true) ? ChallengeResultData.ForTimeout() : ChallengeResultData.ForDefeat();
			if (victory == true)
			{
				data = await settleChallengeAsync(elapsedMs, ct);
			}
			else
			{
				_challengeSettled = true;
				ChallengeEntry.SettleFailed(_ctx.ChallengeRun);
			}

			while (true)
			{
				Time.timeScale = 0f;
				_resultPaused = true;
				ChallengeResultChoice choice = await UIManager.Instance.ShowPopupAsync<ChallengeResultPopup, ChallengeResultData, ChallengeResultChoice>(UIPopupId.ChallengeResult, data, ct);
				Time.timeScale = 1f;
				_resultPaused = false;

				// 정산이 서버에 닿지 못했다 — 같은 판을 다시 보낸다.
				if (choice == ChallengeResultChoice.Resend)
				{
					data = await settleChallengeAsync(elapsedMs, ct);
					continue;
				}

				// 타이틀로 돌아가는 중이다 — 사냥터 복귀와 겹치지 않게 씬이 내려가며 취소될 때까지 멈춰 둔다.
				if (choice == ChallengeResultChoice.Canceled)
				{
					await UniTask.Never(ct);
				}

				if (choice == ChallengeResultChoice.Leave)
				{
					return false;
				}

				int stage = (choice == ChallengeResultChoice.Next) ? _ctx.ChallengeRun.stage + 1 : _ctx.ChallengeRun.stage;
				ChallengeRunDto run = await ChallengeEntry.StartAsync(_ctx.ChallengeRun.challengeId, stage, ct);
				if (run != null)
				{
					restartChallenge(run);
					return true;
				}
			}
		}

		private async UniTask<ChallengeResultData> settleChallengeAsync(int elapsedMs, CancellationToken ct)
		{
			if (await ChallengeEntry.SettleClearAsync(_ctx.ChallengeRun, elapsedMs, _challengeRewards, ct) == false)
			{
				return ChallengeResultData.ForSettleFailed();
			}

			_challengeSettled = true;
			bool hasNext = ChallengeRules.GetStage(_ctx.ChallengeRun.challengeId, _ctx.ChallengeRun.stage + 1) != null;
			return ChallengeResultData.ForClear(elapsedMs, ChallengeEntry.WasNewRecord, _challengeRewards, hasNext);
		}

		private void restartChallenge(ChallengeRunDto run)
		{
			_ctx.ChallengeRun = run;
			_ctx.Stage = run.stage;
			clearArena();
			moveHeroesToStart();
			beginChallengeRun();
			startStage(Table_Challenge.Get(run.challengeId).TimeLimit);
		}

		private static void moveHeroesToStart()
		{
			IReadOnlyList<UnitBase> heroes = UnitManager.Instance.GetByType(UnitType.Hero);
			for (int i = 0; i < heroes.Count; i++)
			{
				if (heroes[i] != null)
				{
					heroes[i].transform.position = HeroBasePos;
				}
			}

			MapManager.Instance.BakeFlowField(HeroBasePos);
		}

		// ── 정리 ──────────────────────────────────────────────────────

		// 로딩 없이 새 판을 열기 전에 — 남은 적 · 드랍 · 발사체를 지우고 히어로를 되살려 가득 채운다.
		private static void clearArena()
		{
			if (MonsterSpawnManager.HasInstance == true)
			{
				MonsterSpawnManager.Instance.ClearAlive();
			}

			// 지난 판 드랍(가득 차 못 주운 장비)은 지난 판의 드랍 번호를 달고 있다 — 새 판에서 주우면 정산이 어긋난다.
			if (DropManager.HasInstance == true)
			{
				DropManager.Instance.DiscardRewardDrops();
			}

			ProjectileManager.Instance.Clear();
			reviveDeadHeroes();
			healAllHeroes();
		}

		// 던전 종료 시 유닛/스폰/풀/맵 일괄 정리.
		// 전투씬 수명 매니저는 씬과 함께 파괴되지만, 영속(DontDestroyOnLoad) 매니저는 명시적으로 비운다.
		private void cleanupAll()
		{
			// 균열 통로의 자동 전진 목표 — 모드가 예외로 끝나 통로 해제를 건너뛰어도 필드로 남지 않게 여기서도 지운다.
			HeroAutoMover.ClearAdvance();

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

			// 플레이 종료(앱 종료) 중에는 영속 매니저가 이미 없다.
			if (ProjectileManager.HasInstance == true)
			{
				ProjectileManager.Instance.Clear();
			}

			if (VFXManager.HasInstance == true)
			{
				VFXManager.Instance.Clear();
			}

			if (AudioManager.HasInstance == true)
			{
				AudioManager.Instance.Clear();
			}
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
