using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;
using ProjectOne.CameraSystem;
using ProjectOne.Event;
using ProjectOne.Field;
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
using ProjectOne.Reward;
using ProjectOne.Localizing;

namespace ProjectOne.Dungeon
{
	// 던전 한 판의 오케스트레이터(씬 배치). 던전은 승급 시험과 월드보스다.
	//
	// 승급 시험: 맵 로드 → 히어로 스폰 → 모드 실행 → 서버 승급 판정 → 마지막 사냥터. 부활·결과창은 없다.
	// 월드보스 : 맵 로드 → 히어로 스폰 → 모드 실행 → 서버 정산 → 결과창 → [다시 열기] 면 로딩 없이 아레나 안에서 다시,
	//            [나가기] 면 마지막 사냥터, [포탈 화면] 이면 마지막 사냥터에서 포탈 화면을 연다.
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

		// 월드보스 정산 응답 — 통신 실패면 null 로 끝난다.
		private UniTaskCompletionSource<WorldBossSettleResponse> _worldBossTcs;

		// 이번 월드보스 판의 정산을 보냈는가 — 안 보낸 채 나가면 실패로 닫는다.
		private bool _worldBossSettled;

		// 월드보스 결과창 동안 게임을 멈췄는가 — 멈춘 채 씬이 바뀌면 되돌린다.
		private bool _resultPaused;

		// 월드보스 정산으로 받은 보상 — 결과창이 읽는다.
		private readonly List<GrantedReward> _granted = new List<GrantedReward>(8);

		// 나가기 정산 응답의 상자 보상 — 응답이 올 때 디렉터가 이미 정리됐을 수 있어 정적으로 둔다.
		private static readonly List<GrantedReward> _abandonGranted = new List<GrantedReward>();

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

		// 월드보스는 [다시 열기] 할 때마다 같은 루프로 다음 판을 감시한다.
		private async UniTaskVoid runGuardedAsync(CancellationToken ct)
		{
			while (true)
			{
				(bool cancelled, bool victory) = await runStageAsync(ct).SuppressCancellationThrow();
				if (cancelled == true)
				{
					return;
				}

				if (_ctx.DungeonType != EDT.Dungeon.WorldBoss)
				{
					endDungeonAsync(victory).Forget();
					return;
				}

				(bool resultCancelled, bool reopened) = await finishWorldBossAsync(victory, ct).SuppressCancellationThrow();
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

					if (_ctx.DungeonType != EDT.Dungeon.WorldBoss)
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

		// 단계 행에서 맵과 제한 시간을 찾는다 — 승급 시험은 MercenaryTrial, 월드보스는 WorldBoss + 균열 옵션.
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
			Debug.Log($"[DungeonDirector] 던전 종료 victory={victory} — {_ctx.DungeonType} Stage {_ctx.Stage}");

			if (_ctx.DungeonType == EDT.Dungeon.WorldBoss)
			{
				collectCorridorDrops();
				abandonWorldBossRun();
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

		// 판 끝 — 정산을 받고 결과창을 띄운다. [다시 열기] 로 새 판을 받았으면 아레나 안에서 다시 시작하고 true.
		// 서버가 거절하면 결과창으로 돌아간다. [포탈 화면] 은 사냥터에 돌아간 뒤 포탈 화면을 열도록 맡겨 둔다.
		private async UniTask<bool> finishWorldBossAsync(bool victory, CancellationToken ct)
		{
			_timerPaused = true;
			collectCorridorDrops();
			WorldBossResultData data = await settleWorldBossAsync(victory, ct);

			Time.timeScale = 0f;
			_resultPaused = true;

			while (true)
			{
				WorldBossResultChoice choice = await UIManager.Instance.ShowWorldBossResultPopupAsync(data, ct);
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

		// 처치면 서버 정산을 기다려 보상을 반영한다. 패배 · 시간 초과는 실패로 보내고, 연 보물상자가 없으면 응답을 기다리지 않는다.
		// 상자를 열었으면 실패해도 상자 보상을 받으므로(균열 설계 4.3) 응답을 기다려 반영한다.
		private async UniTask<WorldBossResultData> settleWorldBossAsync(bool victory, CancellationToken ct)
		{
			_granted.Clear();

			// 로컬 판(로그인 전) — 정산도 보상도 없다.
			if (_ctx.WorldBossRunId <= 0)
			{
				_worldBossSettled = true;
				return (victory == true) ? WorldBossResultData.ForVictory(_granted, false, 0, 0, false, false, RiftChain.Kills, RiftChain.BestChain) : failResult();
			}

			if (victory == false && getChestsOpened() <= 0)
			{
				sendWorldBossSettle(false, null);
				return failResult();
			}

			WorldBossSettleResponse resp = await requestSettleAsync(victory, ct);
			if (victory == false)
			{
				WorldBossResultData fail = failResult();
				applyGranted(resp);
				fail.rewards = _granted;
				return fail;
			}

			if (resp == null || resp.cleared == false)
			{
				// 인정되지 않은 판이라도 서버는 연 보물상자 보상을 준다 — 받은 것은 반영해 보인다.
				WorldBossResultData rejected = WorldBossResultData.ForRejected(RiftChain.Kills, RiftChain.BestChain);
				if (resp != null)
				{
					Debug.LogWarning($"[DungeonDirector] 월드보스 처치가 인정되지 않았습니다: {resp.error}");
					applyGranted(resp);
					rejected.rewards = _granted;
				}

				return rejected;
			}

			WorldBossEntry.ApplySpent(resp.spent);
			FieldProgress.SetWorldBoss(resp.boss);
			if (resp.rooms != null)
			{
				for (int i = 0; i < resp.rooms.Length; i++)
				{
					FieldProgress.SetRoom(resp.rooms[i]);
				}
			}

			RewardGranter.FromServer(resp.rewards, resp.equipments, _granted);
			RewardGranter.ApplyAll(_granted, true);

			// 도감 처치 수(표시용) — 서버도 이 정산에서 센다.
			Table_WorldBoss.Row codexBoss = Table_WorldBoss.Get(_ctx.Stage);
			if (codexBoss != null)
			{
				Account.Instance.Codex.CountKill(codexBoss.MonsterID);
			}

			EventManager.Instance.Publish(new WorldBossKilledEvent(_ctx.Stage));
			return WorldBossResultData.ForVictory(_granted, resp.firstKill, resp.elapsedMs, _ctx.WorldBossOptions.Length, resp.daily, resp.newRecord, RiftChain.Kills, RiftChain.BestChain);
		}

		// 정산을 보내고 응답을 기다린다. 실패하면 null.
		private async UniTask<WorldBossSettleResponse> requestSettleAsync(bool victory, CancellationToken ct)
		{
			_worldBossTcs = new UniTaskCompletionSource<WorldBossSettleResponse>();
			sendWorldBossSettle(victory, onWorldBossSettled);
			WorldBossSettleResponse resp = await _worldBossTcs.Task.AttachExternalCancellation(ct);
			_worldBossTcs = null;
			return resp;
		}

		// 응답의 보상(실패 판이면 연 보물상자 보상)을 _granted 에 받아 반영한다.
		private void applyGranted(WorldBossSettleResponse resp)
		{
			if (resp == null)
			{
				return;
			}

			RewardGranter.FromServer(resp.rewards, resp.equipments, _granted);
			RewardGranter.ApplyAll(_granted, true);
		}

		private WorldBossResultData failResult()
		{
			return (_timedOut == true) ? WorldBossResultData.ForTimeout(RiftChain.Kills, RiftChain.BestChain) : WorldBossResultData.ForDefeat(RiftChain.Kills, RiftChain.BestChain);
		}

		private void sendWorldBossSettle(bool victory, ResponseCallback<WorldBossSettleResponse> callback)
		{
			_worldBossSettled = true;
			NetworkManager.Instance.RequestWorldBossSettle(_ctx.WorldBossRunId, victory, getChestsOpened(), callback);
		}

		// 이번 판 통로에서 연 보물상자 수 — 균열 판이 아니면 0.
		private int getChestsOpened()
		{
			WorldBossMode mode = _currentMode as WorldBossMode;
			return (mode != null) ? mode.ChestsOpened : 0;
		}

		// 통로에서 판이 끝나면 바닥에 남은 전리품을 줍는다 — 원장이 미획득으로 확정하기 전에.
		private void collectCorridorDrops()
		{
			WorldBossMode mode = _currentMode as WorldBossMode;
			if (mode != null)
			{
				mode.CollectCorridorDrops();
			}
		}

		// 정산하지 않고 나가는 판(HUD 나가기 등)은 실패로 닫는다 — 나가기를 막지 않게 응답은 기다리지 않는다.
		// 연 보물상자가 있으면 서버가 실패 판이라도 상자 보상을 주므로(균열 설계 4.3) 응답이 오면 그때 반영한다.
		private void abandonWorldBossRun()
		{
			if (_ctx.WorldBossRunId > 0 && _worldBossSettled == false)
			{
				sendWorldBossSettle(false, (getChestsOpened() > 0) ? onAbandonSettled : null);
			}
		}

		private static void onAbandonSettled(bool success, WorldBossSettleResponse data, string error)
		{
			if (success == false || data == null)
			{
				Debug.LogError($"[DungeonDirector] 균열 나가기 정산 실패: {error}");
				return;
			}

			_abandonGranted.Clear();
			RewardGranter.FromServer(data.rewards, data.equipments, _abandonGranted);
			RewardGranter.ApplyAll(_abandonGranted, true);
			_abandonGranted.Clear();
		}

		private void onWorldBossSettled(bool success, WorldBossSettleResponse data, string error)
		{
			if (success == false || data == null)
			{
				Debug.LogError($"[DungeonDirector] 월드보스 정산 실패: {error}");
				data = null;
			}

			if (_worldBossTcs != null)
			{
				_worldBossTcs.TrySetResult(data);
			}
		}

		// 다시 열기 — 로딩 없이 아레나를 정리하고 새 판을 시작한다.
		private void restartWorldBoss(WorldBossRunDto run)
		{
			_ctx.WorldBossOptions = (run.options != null) ? run.options : System.Array.Empty<int>();
			_ctx.WorldBossUseStone = run.useStone;
			_ctx.WorldBossChests = run.chests;
			_ctx.WorldBossRunId = run.runId;
			_worldBossSettled = false;

			if (MonsterSpawnManager.HasInstance == true)
			{
				MonsterSpawnManager.Instance.ClearAlive();
			}

			ProjectileManager.Instance.Clear();
			reviveDeadHeroes();
			healAllHeroes();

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

		// ── 정리 ──────────────────────────────────────────────────────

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
