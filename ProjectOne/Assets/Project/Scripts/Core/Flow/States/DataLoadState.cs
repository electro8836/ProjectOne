using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using ProjectOne.Dungeon;
using ProjectOne.Event;
using ProjectOne.Loading;
using ProjectOne.Localizing;
using ProjectOne.Mail;
using ProjectOne.Network;
using ProjectOne.Field;
using ProjectOne.HeroPasses;
using ProjectOne.Map;
using ProjectOne.Quests;
using ProjectOne.Ranking;
using ProjectOne.Settings;
using ProjectOne.Shared;
using ProjectOne.Shop;
using ProjectOne.UI;
using ProjectOne.UserData;

namespace ProjectOne.Flow
{
	// 유저 데이터 로드 상태 — Login 씬 위 오버레이(별도 씬 없음).
	// 서버 권위: GetUserData 함수로 계정 전체를 받아 Account 에 반영한다(클라가 테이블 직접 읽지 않음).
	// 신규 계정의 기본 데이터 생성은 서버(Backnd 함수)가 담당. 서버 없을 땐 DevTester 가 Account 를 설정한다.
	public class DataLoadState : IGameState
	{
		// 서버 fetch 완료를 await 로 받기 위한 완료 소스(콜백 → UniTask 변환).
		private UniTaskCompletionSource _getUserDataTcs;
		private bool _loadSucceeded;

		// 계정 데이터 요청을 연속으로 이만큼 실패하면 타이틀로 돌려보낸다.
		private const int MaxLoadAttempts = 3;
		private const float RetryDelaySeconds = 2f;

		// 지난 접속의 처치를 나눠 보내는 최대 횟수.
		private const int MaxSavedKillRounds = 5;

		public async UniTask EnterAsync(CancellationToken ct)
		{
			// 서버 데이터 구간 0.15~0.70 — fetch 마다 균등 분할.
			// 향후 우편/출석/랭킹 등이 추가되면 totalSteps 만 늘리면 % 가 자동으로 나뉜다(현재 1개).
			const int totalSteps = 1;
			int step = 0;

			await ensureLoadingAsync(ct);

			LoadingManager.Instance.SetPhaseProgress(LoadingPhase.ServerData, 0f);
			bool loaded = await loadUserDataAsync(ct);
			if (loaded == false)
			{
				// 접속을 끊는 중이거나 로그인이 풀렸으면 과다 호출 차단이 타이틀로 보낸다.
				if (NetworkFailureHandler.IsDisconnecting == true || NetworkManager.Instance.IsLoggedIn == false)
				{
					return;
				}

				await GoToTitleAsync(NetworkMessages.ConnectionFailed);
				return;
			}

			step++;
			LoadingManager.Instance.SetPhaseProgress(LoadingPhase.ServerData, (float)step / totalSteps);

			// 로드 완료 — DevTester 등 후처리가 이 시점에 Account 를 오버라이드할 수 있다.
			EventManager.Instance.Publish(new DataLoadedEvent());

			// 저장된 진행도로 시작하고 자동 수락 퀘스트를 훑는다. DataLoadedEvent 이후여야
			// DevTester 의 오버라이드(레벨 등)가 활성화 조건에 반영된다.
			QuestTracker.Instance.OnDataLoaded();

			// 히어로패스 경험치 추적기는 이벤트 구독형이라 사냥이 시작되기 전에 깨워 둔다.
			HeroPassTracker.Instance.Touch();

			// 마지막 사냥터(없으면 첫 지역 시작 방)로 바로 간다 (월드진행 설계 7.5).
			// 씬 로드 상태로의 전이는 다음 프레임에 건다 — EnterAsync 안에서 바로 걸면 에디터가 멈춘다.
			await UniTask.NextFrame(ct);
			MapNavigator.EnterHuntFieldAsync().Forget();
		}

		// 로딩 화면이 없으면 타이틀→필드 흐름으로 띄운다. 패치 단계는 이미 지났으므로 채워 둔다.
		private static async UniTask ensureLoadingAsync(CancellationToken ct)
		{
			if (LoadingManager.Instance.IsShowing == true)
			{
				return;
			}

			await LoadingManager.Instance.ShowAsync(LoadingFlow.Login, ct);
			LoadingManager.Instance.SetPhaseProgress(LoadingPhase.Patch, 1f);
		}

		// 계정 데이터를 받는다. 실패하면 잠시 뒤 스스로 다시 요청하고, MaxLoadAttempts 번 연속 실패하면 false.
		// 미로그인(Dev·오프라인)은 요청 자체를 건너뛰므로 빈 계정으로 통과한다.
		private async UniTask<bool> loadUserDataAsync(CancellationToken ct)
		{
			bool isOnline = NetworkManager.Instance.IsLoggedIn;

			for (int attempt = 1; attempt <= MaxLoadAttempts; attempt++)
			{
				_loadSucceeded = false;

				await warmUpAsync();

				// 계정을 불러오면 서버가 새 필드 세션을 발급해 옛 처치를 더는 받지 않는다 — 남은 처치부터 정산한다.
				// 판 도중 꺼진 균열 판도 먼저 정산해, 불러온 계정에 그 판의 통로 전리품이 들어 있게 한다.
				if (await settleSavedKillsAsync(attempt == MaxLoadAttempts) == true && await settleSavedRiftAsync(attempt == MaxLoadAttempts) == true)
				{
					await requestGetUserDataAsync();
				}

				if (_loadSucceeded == true || isOnline == false)
				{
					return true;
				}

				// 받는 도중 접속이 끊겨 타이틀로 가는 중이다 — 빈 계정으로 진행하지 않는다.
				if (NetworkManager.Instance.IsLoggedIn == false)
				{
					return false;
				}

				if (attempt < MaxLoadAttempts)
				{
					await UniTask.Delay(TimeSpan.FromSeconds(RetryDelaySeconds), DelayType.Realtime, cancellationToken: ct);
				}
			}

			return false;
		}

		// 쉬던 펑션을 깨운다. 실패해도 이어지는 요청이 다시 판단하므로 결과는 보지 않는다.
		private static UniTask warmUpAsync()
		{
			if (NetworkManager.Instance.IsLoggedIn == false)
			{
				return UniTask.CompletedTask;
			}

			WarmupHandler handler = new WarmupHandler();
			NetworkManager.Instance.RequestWarmup(handler.OnResponse);
			return handler.Task;
		}

		// 지난 접속에서 정산하지 못한 처치를 서버에 보낸다. 실패하면 false — 기록은 그대로 남는다.
		// 앱을 켠 채 타이틀로 돌아왔으면 원장에 최신 처치가 있다. 앱을 다시 켰으면 기기 기록을 읽는다.
		// 서버에 닿는데도 마지막 시도까지 처리하지 못하면 기록을 버린다 — 이것 때문에 로그인이 막히면 안 된다.
		private static async UniTask<bool> settleSavedKillsAsync(bool isLastAttempt)
		{
			if (NetworkManager.Instance.IsLoggedIn == false)
			{
				return true;
			}

			// 타이틀로 돌아오기 전에 보낸 정산이 아직 응답을 기다리는 중일 수 있다.
			await UniTask.WaitWhile(NetworkManager.Instance.IsFieldSettling);

			FieldKillLedger ledger = FieldKillLedger.Instance;
			string userKey = NetworkManager.Instance.UserKey;
			int settledIndex = -1;
			int remaining = 0;

			// 서버가 한 번에 받는 처치 수에는 상한이 있다 — 남은 몫이 줄어드는 동안 이어 보낸다.
			for (int round = 0; round < MaxSavedKillRounds; round++)
			{
				long sessionSeed;
				FieldKillBatchDto kills;
				bool fromLedger = ledger.TryPeekUnsettled(userKey, out sessionSeed, out kills);
				if (fromLedger == false && FieldKillStore.TryLoad(userKey, out sessionSeed, out kills) == false)
				{
					return true;
				}

				SavedKillHandler handler = new SavedKillHandler();
				NetworkManager.Instance.RequestFieldSettleSaved(sessionSeed, kills, handler.OnSettled);
				FieldSettleResult response = await handler.Task;
				if (response == null)
				{
					return false;
				}

				// 실패해도 서버 기준 번호가 오면 그때까지는 처리된 것이다. 번호 없는 실패는 다시 보낸다.
				if (response.success == false)
				{
					Debug.LogWarning($"[DataLoadState] 지난 처치 정산 실패: {response.error}");
					if (response.nextKillIndex <= 0)
					{
						if (isLastAttempt == false)
						{
							return false;
						}

						remaining = kills.groupIndexes.Length;
						break;
					}
				}

				if (fromLedger == true)
				{
					ledger.OnSettled(response.nextKillIndex);
				}

				int endIndex = kills.startIndex + kills.groupIndexes.Length;
				remaining = Mathf.Max(endIndex - Mathf.Max(response.nextKillIndex, kills.startIndex), 0);

				// 다 보냈거나, 서버가 더 받지 않는다(처치 수 상한).
				if (remaining == 0 || response.nextKillIndex <= settledIndex)
				{
					break;
				}

				settledIndex = response.nextKillIndex;
			}

			if (remaining > 0)
			{
				Debug.LogError($"[DataLoadState] 지난 처치 {remaining}마리를 정산하지 못해 기록을 버린다.");
			}

			FieldKillStore.Delete();
			return true;
		}

		// 판 도중 꺼진 균열 판을 실패 판으로 정산한다(연 보물상자 · 통로 처치 보상). 서버에 닿지 않으면 false — 기록은 남는다.
		// 서버가 처리했든 거절했든(이미 정산한 판 · 다음 판이 덮은 판) 닿았으면 기록을 지운다. 마지막 시도면 닿지 않아도 지운다.
		private static async UniTask<bool> settleSavedRiftAsync(bool isLastAttempt)
		{
			if (NetworkManager.Instance.IsLoggedIn == false)
			{
				return true;
			}

			// 타이틀로 돌아오기 전에 보낸 판 정산이 아직 응답을 기다리는 중일 수 있다 — 겹쳐 보내면 버려진다.
			await UniTask.WaitWhile(NetworkManager.Instance.IsWorldBossSettling);

			if (RiftRunStore.TryLoad(NetworkManager.Instance.UserKey, out WorldBossSettleRequest request) == false)
			{
				return true;
			}

			SavedRiftHandler handler = new SavedRiftHandler();
			NetworkManager.Instance.RequestWorldBossSettle(request, handler.OnSettled);
			bool reached = await handler.Task;
			if (reached == false && isLastAttempt == false)
			{
				return false;
			}

			if (reached == false)
			{
				Debug.LogError($"[DataLoadState] 지난 균열 판 {request.runId} 을 정산하지 못해 기록을 버린다.");
			}

			RiftRunStore.Delete();
			return true;
		}

		// 지난 균열 판 정산 응답(콜백 → UniTask). 서버에 닿았는가를 돌려준다.
		private sealed class SavedRiftHandler
		{
			private readonly UniTaskCompletionSource<bool> _tcs = new UniTaskCompletionSource<bool>();

			public UniTask<bool> Task
			{
				get { return _tcs.Task; }
			}

			public void OnSettled(bool success, WorldBossSettleResponse data, string error)
			{
				if (success == false)
				{
					Debug.LogWarning($"[DataLoadState] 지난 균열 판 정산 실패: {error}");
				}

				_tcs.TrySetResult(RiftLoot.IsSettleReached(success, data));
			}
		}

		// 펑션 깨우기 응답(콜백 → UniTask).
		private sealed class WarmupHandler
		{
			private readonly UniTaskCompletionSource _tcs = new UniTaskCompletionSource();

			public UniTask Task
			{
				get { return _tcs.Task; }
			}

			public void OnResponse(bool success, WarmupResponse data, string error)
			{
				_tcs.TrySetResult();
			}
		}

		// 지난 처치 정산 응답(콜백 → UniTask). 서버에 닿지 않으면 null 을 돌려준다.
		private sealed class SavedKillHandler
		{
			private readonly UniTaskCompletionSource<FieldSettleResult> _tcs = new UniTaskCompletionSource<FieldSettleResult>();

			public UniTask<FieldSettleResult> Task
			{
				get { return _tcs.Task; }
			}

			public void OnSettled(FieldSettleResult result)
			{
				_tcs.TrySetResult(result);
			}
		}

		// 서버에 닿지 않는다 — 로딩 화면을 띄운 채 타이틀로 돌려보낸다(계정 데이터 로드 실패·게임 중 재전송 포기 공용).
		// notice 는 타이틀에 도착한 뒤 팝업으로 띄울 문구다.
		//
		// 타이틀에 처음 들어온 것처럼 만든다 — 영속 UI 를 전부 걷고 로그인 상태를 지운다.
		// 로딩은 타이틀 씬이 뜨면 TitleState 가 걷는다. 게임 중에는 타이틀 전이 이벤트가 로그인 뒤에야 나가므로,
		// 여기서 먼저 발행해 UI 밖의 정리(맵 해제 등)를 기존 처리에 맡긴다.
		public static async UniTask GoToTitleAsync(string notice)
		{
			await ensureLoadingAsync(CancellationToken.None);

			UIManager.Instance.ResetForTitle();
			NetworkManager.Instance.ResetLogin();
			TitleState.PendingNotice = notice;
			EventManager.Instance.Publish(new GameStateChangedEvent(typeof(TitleState)));

			changeToTitleNextFrameAsync().Forget();
		}

		// 언어를 바꾼다 — 저장하고 타이틀부터 다시 들어간다. 설정 화면의 언어 선택이 부른다.
		// 문구는 TitleState 가 바꾸므로 떠 있던 화면은 이전 언어인 채로 닫힌다.
		public static async UniTask ChangeLanguageAsync(GameLanguage language)
		{
			if (SettingsManager.Instance.Language == language)
			{
				return;
			}

			SettingsManager.Instance.SetLanguage(language);

			// 스스로 나가는 것이라 아직 보내지 않은 변경을 먼저 보낸다.
			LoadoutSyncFlusher.FlushAll();

			// 처치는 세션 교체로 보낸다 — 주기 배치는 앞 배치의 응답을 기다리는 중이면 나가지 않고, 다음 로그인이 원장을 비운다.
			// 로딩 뒤에서 사냥이 이어지면 새 처치가 또 쌓이므로 보내는 동안 게임을 멈춘다.
			await ensureLoadingAsync(CancellationToken.None);
			Time.timeScale = 0f;
			await FieldSessionRotation.RotateAsync(CancellationToken.None);
			Time.timeScale = 1f;

			await GoToTitleAsync(null);
		}

		// 타이틀 전이는 다음 프레임에 건다.
		//
		// 여기서 바로 걸면 타이틀 씬 로드가 시작된 같은 프레임에 GameStateChangedEvent 가 발행되고,
		// MapManager 가 그 이벤트로 맵 인스턴스를 해제한다. 비동기 씬 로드 도중의 Addressables 해제는
		// 메인 스레드를 영영 멈춘다(에디터 정지로 확인).
		private static async UniTaskVoid changeToTitleNextFrameAsync()
		{
			await UniTask.NextFrame();
			GameFlow.Instance.ChangeStateAsync(new TitleState()).Forget();
		}

		// GetUserData 호출을 콜백 → UniTask 로 래핑(NetworkManager 변경 없이 State 측에서 변환).
		//
		// 미로그인이면 요청 자체를 건너뛴다. 로그인 없이 InvokeFunction 을 넣으면 SendQueue 워커에서
		// 실패해 콜백이 영영 오지 않을 수 있고, 그러면 아래 TCS 가 풀리지 않아 로딩이 영구 고착된다.
		private UniTask requestGetUserDataAsync()
		{
			if (NetworkManager.Instance.IsLoggedIn == false)
			{
				Debug.LogWarning("[DataLoadState] 미로그인 상태 — 서버 데이터 요청을 건너뜁니다. 빈 계정으로 진행합니다.");
				return UniTask.CompletedTask;
			}

			_getUserDataTcs = new UniTaskCompletionSource();
			NetworkManager.Instance.RequestGetUserData(onUserDataLoaded);
			return _getUserDataTcs.Task;
		}

		// GetUserData 응답 — Account 반영 후 완료 통지.
		private void onUserDataLoaded(bool isSuccess, GetUserDataResponse data, string errorMsg)
		{
			if (isSuccess == true && data != null)
			{
				_loadSucceeded = true;

				// 로그인 스냅샷 반영 — 서버 권위 데이터를 Account 도메인에 주입(DTO → 도메인 변환은 Set* 내부에서).
				if (data.currency != null)
				{
					Account.Instance.SetCurrency(data.currency);
				}

				if (data.inventory != null)
				{
					Account.Instance.SetInventory(data.inventory);
				}

				if (data.loadout != null)
				{
					Account.Instance.SetLoadout(data.loadout);
				}

				if (data.costume != null)
				{
					Account.Instance.SetCostume(data.costume);
				}

				if (data.character != null)
				{
					Account.Instance.SetCharacter(data.character);
				}

				if (data.rune != null)
				{
					Account.Instance.SetRunes(data.rune);
				}

				if (data.quest != null)
				{
					Account.Instance.SetQuests(data.quest);
				}

				if (data.pet != null)
				{
					Account.Instance.SetPet(data.pet);
				}

				if (data.dailyBonus != null)
				{
					Account.Instance.SetDailyBonus(data.dailyBonus);
				}

				if (data.heroPass != null)
				{
					Account.Instance.SetHeroPass(data.heroPass);
				}

				if (data.shop != null)
				{
					ShopPurchaseCounter.Set(data.shop);
				}

				if (data.mercenary != null)
				{
					Account.Instance.SetMercenary(data.mercenary);
				}

				if (data.codex != null)
				{
					Account.Instance.SetCodex(data.codex);
				}

				if (data.talent != null)
				{
					Account.Instance.SetTalent(data.talent);
				}

				if (data.challenge != null)
				{
					Account.Instance.SetChallenge(data.challenge);
				}

				// 닉네임 — 없으면 서버가 Player + 8자리 숫자로 부여한다. 실패하면 다음 로그인에 다시 시도된다.
				MyPlayerProfile.SetNickname(data.nickname);
				MyPlayerProfile.SetNicknameChangeCount(data.nicknameChangeCount);
				if (string.IsNullOrEmpty(data.nickname) == true)
				{
					Debug.LogWarning($"[DataLoadState] 닉네임 없음 — 다음 로그인에 다시 부여한다: {data.error}");
				}

				// 새 우편 실시간 알림 — 메뉴 버튼 배지를 바로 갱신한다.
				MailNotifier.Connect();

				// 필드 처치 배치 정산 세션 — 서버가 로그인마다 새 시드를 발급한다. 없으면 원장이 비활성(로컬 지급).
				FieldKillLedger.Instance.Begin(data.field, NetworkManager.Instance.UserKey);

				// 지역·단계 진행과 단계 게이지 — 서버 USER_FIELD 가 정본이다. 전 접속에서 보내지 못한 방문은 버린다.
				FieldProgress.ClearVisits();
				FieldProgress.Load(data.field);
				OfflineRewardFlow.ResetForLogin();
				LoadoutSyncFlusher.ResetGrowthForLogin();
			}
			else
			{
				Debug.LogError($"[DataLoadState] GetUserData 실패 — 다시 요청한다: {errorMsg}");
			}

			// 성공/실패 무관 — fetch 완료를 통지(실패 처리는 loadUserDataAsync 가 한다).
			_getUserDataTcs?.TrySetResult();
		}

		public UniTask ExitAsync()
		{
			return UniTask.CompletedTask;
		}
	}
}
