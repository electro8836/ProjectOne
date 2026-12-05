using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;
using ProjectOne.Field;
using ProjectOne.Loading;
using ProjectOne.Network;
using ProjectOne.Skill;

namespace ProjectOne.Flow
{
	// 필드 상태 — 필드 씬을 띄우고 길 조각을 이어 가며 사냥한다 (월드진행 설계 3장).
	//
	// **클리어 개념이 없다.** 길은 끝없이 이어지고, 마을 복귀는 UI 로 한다.
	// 필드 씬은 하나다. 다른 필드로 갈 때도 이 상태로 다시 들어와 씬째 새로 띄운다 — 이전 필드의 상태를 남기지 않는다.
	public class WorldState : IGameState
	{
		public const string SceneName = "4.World";

		// 진입할 필드 (Table_Field.ID)
		private readonly int _fieldId;

		// 시작할 방 (Table_FieldRoom.ID) — 0 이면 그 층에서 마지막으로 있던 방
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
			FieldDirector director = FieldDirector.EnsureInstance();
			await director.Begin(_fieldId, _roomId, ct);

			LoadingManager.Instance.SetPhaseProgress(LoadingPhase.SceneReady, 1f);
			await LoadingManager.Instance.HideAsync();
		}

		public UniTask ExitAsync()
		{
			// 씬이 내려가기 전에 히어로 쿨타임을 보관한다 — 마을·다른 필드로 가면 이어받고, 던전 입장이면 버린다.
			HeroCooldownCarry.Capture();
			return UniTask.CompletedTask;
		}

		private void onSceneLoadProgress(float ratio)
		{
			LoadingManager.Instance.SetPhaseProgress(LoadingPhase.SceneLoad, ratio);
		}
	}
}
