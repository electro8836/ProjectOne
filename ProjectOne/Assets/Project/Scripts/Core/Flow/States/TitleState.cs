using System.Collections.Generic;
using System.Threading;
using BackEnd;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;
using EDT;
using ProjectOne.Loading;
using ProjectOne.Localizing;
using ProjectOne.Network;
using ProjectOne.Quests;
using ProjectOne.Settings;
using ProjectOne.UI;

namespace ProjectOne.Flow
{
	// 타이틀 상태 — 2.Title 씬 로드 후 서버 점검 · 앱 버전을 확인하고 로그인 대기.
	// 점검 중에는 로그인이 실패하므로 확인을 로그인보다 먼저 한다(점검 뒤 빈 계정으로 넘어가지 않게).
	// 로그인(게스트/구글)은 씬의 TitleHUD 가 버튼으로 수행하고,
	// 여기서는 NetworkManager.IsLoggedIn 이 true 가 되면 다음 상태로 전이한다.
	public class TitleState : IGameState
	{
		private const string SceneName = "2.Title";
		private const float PopupRetrySeconds = 1f;	// 안내창이 고르지 않고 닫혔을 때 다시 띄우기까지

		// 뒤끝 서버 상태 — 0 이 정상, 그 밖(오프라인 · 점검)은 접속을 막는다.
		private const int ServerStatusOnline = 0;

		// 뒤끝 버전 관리의 업데이트 종류 — 1 선택, 2 강제.
		private const string UpdateTypeForce = "2";

		// 응답을 기다리는 뒤끝 조회(queryAsync) — SendQueue 가 보낸 순서대로 응답하므로 같은 순서로 꺼낸다.
		// 취소된 조회도 자리를 지켜야 늦게 온 응답이 다음 조회의 결과로 쓰이지 않는다.
		private static readonly Queue<UniTaskCompletionSource<BackendReturnObject>> _pendingQueries = new Queue<UniTaskCompletionSource<BackendReturnObject>>();

		// 개발용 오프라인 진입 — GameBootstrapper 인스펙터가 설정한다. 기본은 꺼짐(서버 경로 유지).
		//
		// 이게 없으면 로그인이 안 되는 환경에서 2.Title 에 영구 정지한다. 부수 효과로
		// DataLoadedEvent 가 안 떠서 DevTester 도 영원히 발화하지 않는다.
		// 미로그인 진행 자체는 안전하다 — DataLoadState 가 빈 계정으로 통과하도록 이미 되어 있다.
		public static bool SkipLogin { get; set; }

		// 타이틀에 도착하면 팝업으로 띄울 안내 — 연결이 끊겨 돌려보낼 때 채운다(DataLoadState.GoToTitleAsync).
		public static string PendingNotice { get; set; }

		public async UniTask EnterAsync(CancellationToken ct)
		{
			// 뒤끝 초기화 1회 — 로그인 전에 수행.
			NetworkManager.Instance.Init();

			// 언어를 바꾸고 돌아왔으면 타이틀 화면을 만들기 전에 문구를 바꾼다.
			// 대사는 QuestCatalog 가 가공해 들고 있으므로 다시 만든다 — 나머지는 테이블 행을 그때그때 읽는다.
			if (Loc.Apply(SettingsManager.Instance.Language) == true)
			{
				QuestCatalog.Build();
			}

			await SceneManager.LoadSceneAsync(SceneName).ToUniTask(cancellationToken: ct);

			// 게임 중 연결이 끊겨 돌아온 경우 로딩 화면을 띄운 채 넘어온다 — 로그인 버튼이 보이도록 걷는다.
			if (LoadingManager.Instance.IsShowing == true)
			{
				await LoadingManager.Instance.HideAsync();
			}

			await showPendingNoticeAsync(ct);

			// 점검이 끝나거나 업데이트할 때까지 여기서 넘어가지 않는다.
			await waitForServerOpenAsync(ct);
			await checkAppVersionAsync(ct);

			// 안내창이 닫혀 있던 틈에 누른 로그인은 점검 중이라 실패한다 — 끝나기를 기다렸다가 그 결과로 빈 계정 진행하지 않게 지운다.
			await UniTask.WaitUntil(isLoginIdle, cancellationToken: ct);
			if (NetworkManager.Instance.IsLoggedIn == false)
			{
				NetworkManager.Instance.ResetLogin();
			}

			// 로그인 결과 대기 (TitleHUD 의 게스트·구글 버튼 → NetworkManager.Login)
			//
			// 성공이 아니라 **결과**를 기다린다. 서버가 죽어 실패해도 오프라인으로 진행한다 —
			// 성공만 기다리면 서버 장애가 곧 개발 중단이 된다.
			if (SkipLogin == true)
			{
				Debug.LogWarning("[TitleState] SkipLogin 이 켜져 있어 로그인 대기를 건너뜁니다 — 빈 계정으로 진행합니다.");
			}
			else
			{
				await UniTask.WaitUntil(isLoginResolved, cancellationToken: ct);

				if (NetworkManager.Instance.IsLoggedIn == false)
				{
					Debug.LogWarning("[TitleState] 로그인에 실패했습니다 — 빈 계정으로 진행합니다.");
				}
			}

			GameFlow.Instance.ChangeStateAsync(new PatchState()).Forget();
		}

		public UniTask ExitAsync()
		{
			return UniTask.CompletedTask;
		}

		// 돌려보낸 이유를 알리고 확인을 받는다. 팝업이 떠 있는 동안은 Dim 이 로그인 버튼을 가린다.
		private static async UniTask showPendingNoticeAsync(CancellationToken ct)
		{
			if (string.IsNullOrEmpty(PendingNotice) == true)
			{
				return;
			}

			CommonPopupData data;
			data.title = NetworkMessages.Title;
			data.desc = PendingNotice;
			data.button1Text = NetworkMessages.Confirm;
			data.button2Text = string.Empty;
			data.isDanger = false;
			PendingNotice = null;

			await UIManager.Instance.ShowCommonPopupAsync(data, ct);
		}

		private bool isLoginResolved()
		{
			return NetworkManager.Instance.IsLoggedIn || NetworkManager.Instance.LoginAttempted;
		}

		private static bool isLoginIdle()
		{
			return NetworkManager.Instance.IsLoggingIn == false;
		}

		// ── 서버 점검 · 앱 버전 ─────────────────────────────────────────

		// 점검 중이면 안내하고, [다시 확인] 을 누를 때마다 다시 묻는다. 상태를 못 받으면(통신 실패) 통과시킨다 —
		// 통신 문제는 로그인 단계의 재시도 · 안내가 맡는다.
		private static async UniTask waitForServerOpenAsync(CancellationToken ct)
		{
			while (await isServerClosedAsync(ct) == true)
			{
				CommonPopupData data;
				data.title = Loc.Get(Localization.Patch_MaintenanceTitle);
				data.desc = Loc.Get(Localization.Patch_MaintenanceDesc);
				data.button1Text = Loc.Get(Localization.Menu_Quit);
				data.button2Text = Loc.Get(Localization.Patch_StorageRetry);
				data.isDanger = false;

				CommonPopupResult result = await UIManager.Instance.ShowCommonPopupAsync(data, ct);
				ct.ThrowIfCancellationRequested();
				if (result == CommonPopupResult.Button1)
				{
					UIManager.Instance.QuitGame();
				}

				if (result == CommonPopupResult.Closed)
				{
					await UniTask.Delay(System.TimeSpan.FromSeconds(PopupRetrySeconds), DelayType.Realtime, cancellationToken: ct);
				}
			}
		}

		private static async UniTask<bool> isServerClosedAsync(CancellationToken ct)
		{
			if (NetworkManager.Instance.Init() == false)
			{
				return false;
			}

			BackendReturnObject bro = await queryAsync(Backend.Utils.GetServerStatus, ct);
			if (bro.IsSuccess() == false)
			{
				Debug.LogWarning($"[TitleState] 서버 상태 조회 실패 — 통과한다: {bro.GetMessage()}");
				return false;
			}

			LitJson.JsonData json = bro.GetReturnValuetoJSON();
			int status;
			if (json.ContainsKey("serverStatus") == false || int.TryParse(json["serverStatus"].ToString(), out status) == false)
			{
				Debug.LogWarning($"[TitleState] 서버 상태 응답을 읽을 수 없다 — 통과한다: {bro.GetReturnValue()}");
				return false;
			}

			if (status != ServerStatusOnline)
			{
				Debug.LogWarning($"[TitleState] 서버 닫힘(serverStatus={status})");
				return true;
			}

			return false;
		}

		// 뒤끝 콘솔에 등록한 최신 버전보다 낮으면 안내한다. 강제면 업데이트할 때까지 막고, 선택이면 [나중에] 로 넘어간다.
		// 조회에 실패하면(에디터 · 콘솔에 버전 미등록 · 통신 실패) 통과시킨다.
		private static async UniTask checkAppVersionAsync(CancellationToken ct)
		{
			if (NetworkManager.Instance.Init() == false)
			{
				return;
			}

			BackendReturnObject bro = await queryAsync(Backend.Utils.GetLatestVersion, ct);
			if (bro.IsSuccess() == false)
			{
				Debug.Log($"[TitleState] 최신 버전 조회 안 함: {bro.GetMessage()}");
				return;
			}

			LitJson.JsonData json = bro.GetReturnValuetoJSON();
			if (json.ContainsKey("version") == false || json.ContainsKey("type") == false)
			{
				Debug.LogWarning($"[TitleState] 최신 버전 응답을 읽을 수 없다 — 통과한다: {bro.GetReturnValue()}");
				return;
			}

			string latest = json["version"].ToString();
			bool force = json["type"].ToString() == UpdateTypeForce;
			if (isOlder(Application.version, latest) == false)
			{
				return;
			}

			Debug.LogWarning($"[TitleState] 업데이트 필요: 현재 {Application.version}, 최신 {latest}, 강제 {force}");

			while (true)
			{
				CommonPopupData data;
				data.title = Loc.Get(Localization.Patch_UpdateTitle);
				data.desc = Loc.Get(force == true ? Localization.Patch_UpdateForceDesc : Localization.Patch_UpdateOptionalDesc);
				data.button1Text = Loc.Get(force == true ? Localization.Menu_Quit : Localization.Patch_Later);
				data.button2Text = Loc.Get(Localization.Patch_Update);
				data.isDanger = false;

				CommonPopupResult result = await UIManager.Instance.ShowCommonPopupAsync(data, ct);
				ct.ThrowIfCancellationRequested();
				if (result == CommonPopupResult.Button2)
				{
					openStore();
				}

				// 선택 업데이트는 어떻게 닫든 넘어간다. 강제는 [게임 종료] 말고는 다시 띄운다.
				if (force == false)
				{
					break;
				}

				if (result == CommonPopupResult.Button1)
				{
					UIManager.Instance.QuitGame();
				}

				if (result == CommonPopupResult.Closed)
				{
					await UniTask.Delay(System.TimeSpan.FromSeconds(PopupRetrySeconds), DelayType.Realtime, cancellationToken: ct);
				}
			}
		}

		// 뒤끝 조회를 SendQueue 로 보낸다 — 네트워크는 워커 스레드, 콜백은 메인 스레드라 응답을 기다리는 동안 화면이 멈추지 않는다.
		private static UniTask<BackendReturnObject> queryAsync(SendQueue.SendQueueDelegate query, CancellationToken ct)
		{
			UniTaskCompletionSource<BackendReturnObject> pending = new UniTaskCompletionSource<BackendReturnObject>();
			_pendingQueries.Enqueue(pending);
			SendQueue.Enqueue(query, onQueryDone);
			return pending.Task.AttachExternalCancellation(ct);
		}

		private static void onQueryDone(BackendReturnObject bro)
		{
			if (_pendingQueries.Count > 0)
			{
				_pendingQueries.Dequeue().TrySetResult(bro);
			}
		}

		// "1.2.10" 처럼 점으로 나눈 숫자 버전을 자리마다 비교한다. 빈 자리는 0 으로 본다("1.0" 과 "1.0.0" 은 같다).
		// 숫자가 아닌 자리가 있으면 막지 않는다.
		private static bool isOlder(string current, string latest)
		{
			string[] currentParts = current.Split('.');
			string[] latestParts = latest.Split('.');
			int count = Mathf.Max(currentParts.Length, latestParts.Length);
			for (int i = 0; i < count; i++)
			{
				int currentValue = 0;
				int latestValue = 0;
				bool currentOk = i >= currentParts.Length || int.TryParse(currentParts[i], out currentValue);
				bool latestOk = i >= latestParts.Length || int.TryParse(latestParts[i], out latestValue);
				if (currentOk == false || latestOk == false)
				{
					Debug.LogWarning($"[TitleState] 버전 형식을 비교할 수 없다: 현재 {current}, 최신 {latest}");
					return false;
				}

				if (currentValue != latestValue)
				{
					return currentValue < latestValue;
				}
			}

			return false;
		}

		// 스토어의 이 앱 페이지를 연다. iOS 는 앱스토어 등록 뒤 앱 ID 가 생기면 연결한다.
		private static void openStore()
		{
#if UNITY_ANDROID
			Application.OpenURL("market://details?id=" + Application.identifier);
#else
			Debug.LogWarning("[TitleState] 이 플랫폼의 스토어 주소가 아직 없다.");
#endif
		}
	}
}
