using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;
using ProjectOne.Field;
using ProjectOne.Loading;
using ProjectOne.Network;
using ProjectOne.Skill;
using ProjectOne.UI;

namespace ProjectOne.Flow
{
	// 필드 상태 — 필드 씬에 지역 하나를 띄우고 방을 오가며 사냥한다 (월드진행 설계 3장).
	//
	// 접속 · 던전 씬 종료 뒤에도 이 상태로 들어온다 — 마을이 없다 (월드진행 설계 7.5).
	// 필드 씬은 하나다. 다른 필드로 갈 때도 이 상태로 다시 들어와 씬째 새로 띄운다 — 이전 필드의 상태를 남기지 않는다.
	public class WorldState : IGameState
	{
		public const string SceneName = "4.World";

		// 진입할 필드 (Table_Field.ID)
		private readonly int _fieldId;

		// 시작할 방 (Table_FieldRoom.ID) — 0 이면 그 지역에서 마지막으로 있던 방
		private readonly int _roomId;

		public WorldState(int fieldId, int roomId)
		{
			_fieldId = fieldId;
			_roomId = roomId;
		}

		public async UniTask EnterAsync(CancellationToken ct)
		{
			if (LoadingManager.Instance.IsShowing == false)
			{
				await LoadingManager.Instance.ShowAsync(LoadingFlow.ToField, ct);
			}

			// 맵을 바꾸기 전에 필드 세션을 교체한다(남은 처치 정산 + 새 시드).
			await FieldSessionRotation.RotateAsync(ct);

			await SceneManager.LoadSceneAsync(SceneName).ToUniTask(Progress.Create<float>(onSceneLoadProgress), cancellationToken: ct);

			LoadingManager.Instance.SetPhaseProgress(LoadingPhase.SceneReady, 0f);

			// 전역 MainHUD — 씬별 HUD 를 두지 않고 이 하나가 씬을 가로질러 산다. 이미 떠 있으면 그대로 둔다.
			// **히어로 스폰(FieldDirector.Begin)보다 먼저다.** 조이스틱이 UnitSpawnedEvent 로
			// 히어로를 찾으므로 순서가 뒤집히면 이벤트를 놓친다.
			await UIManager.Instance.EnsureMainHudAsync(ct);

			// 창(200)·팝업(300) 위에 상시 뜨는 하단 네비게이션 — 전용 Navigation(350) 캔버스에 붙는다.
			await UIManager.Instance.EnsureNavigationBarAsync(ct);

			// 최상위 System(400) 층의 알림 메시지 4종 + HUD(90) 층의 획득 로그 — 레벨업 메시지가 이벤트를 구독하므로 사냥 전에 세운다.
			await UIManager.Instance.EnsureNoticeMessagesAsync(ct);

			FieldDirector director = FieldDirector.EnsureInstance();
			await director.Begin(_fieldId, _roomId, ct);

			LoadingManager.Instance.SetPhaseProgress(LoadingPhase.SceneReady, 1f);
			await LoadingManager.Instance.HideAsync();

			showEntryPopupsAsync().Forget();
		}

		public UniTask ExitAsync()
		{
			// 씬이 내려가기 전에 히어로 쿨타임을 보관한다 — 다른 지역으로 가면 이어받고, 던전 입장이면 버린다.
			HeroCooldownCarry.Capture();
			return UniTask.CompletedTask;
		}

		// 접속 팝업 — 받지 않은 오프라인 보상(오프라인보상 설계 3장) → 이벤트 배너 → 새 공지(UI구조 설계 4.5) 순서.
		// 균열 결과창에서 [포탈 화면] 을 골라 돌아왔으면 마지막에 포탈 화면을 연다(균열 설계 8장).
		private static async UniTask showEntryPopupsAsync()
		{
			await OfflineRewardFlow.TryShowAsync();
			await NoticeEntryFlow.TryShowAsync();
			await WorldScreen.TryOpenPendingRiftAsync();
		}

		private void onSceneLoadProgress(float ratio)
		{
			LoadingManager.Instance.SetPhaseProgress(LoadingPhase.SceneLoad, ratio);
		}
	}
}
