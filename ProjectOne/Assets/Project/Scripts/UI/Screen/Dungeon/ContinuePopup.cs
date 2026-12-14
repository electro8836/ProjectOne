using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.CameraSystem;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 계속하기 팝업에서 유저가 고른 것.
	public enum ContinueChoice
	{
		Exit,     // 나가기 — 마을로 복귀
		Revive,   // 무료 부활 — 필드
	}

	// 계속하기 팝업 표시 데이터.
	//
	// **문구를 여기 팩토리에 모은다.** 호출부(WorldDirector·DungeonDirector)가
	// 각자 문자열을 들면 같은 문구가 세 군데로 흩어져 한쪽만 고쳐지는 사고가 난다.
	// 호출부는 ForFieldDeath() 처럼 의도만 적는다.
	public struct ContinuePopupData
	{
		public string title;
		public string desc;

		public bool showRevive;   // 무료 부활 (필드)
		public bool showExit;

		// 필드 사망 — 같은 방 입구에서 부활하고 방 게이지가 줄어든다 (월드진행 설계 4.5).
		public static ContinuePopupData ForFieldDeath()
		{
			ContinuePopupData data = new ContinuePopupData();
			data.title = Loc.Get(Localization.Continue_Dead);
			data.desc = Loc.Get(Localization.Continue_FieldDesc);
			data.showRevive = true;
			return data;
		}

		// 수호자 조우 패배 — 방 게이지가 50%로 돌아간다. 다시 채우면 [도전] 할 수 있다 (설계 4.4).
		public static ContinuePopupData ForEncounterDefeat()
		{
			ContinuePopupData data = new ContinuePopupData();
			data.title = Loc.Get(Localization.Continue_EncounterTitle);
			data.desc = Loc.Get(Localization.Continue_EncounterDesc);
			data.showRevive = true;
			return data;
		}

		// 제단 판 중 사망 — 판은 실패로 끝나고 제단 방 입구에서 부활한다 (월드진행 설계 10.2).
		public static ContinuePopupData ForAltarDefeat()
		{
			ContinuePopupData data = new ContinuePopupData();
			data.title = Loc.Get(Localization.Continue_Dead);
			data.desc = Loc.Get(Localization.Continue_AltarDesc);
			data.showRevive = true;
			return data;
		}

		// 승급 시험 패배 — 부활 없이 끝난다. 잃는 것이 없다(계급 설계 3.4).
		public static ContinuePopupData ForTrialDefeat()
		{
			ContinuePopupData data = new ContinuePopupData();
			data.title = Loc.Get(Localization.Trial_Failed);
			data.desc = Loc.Get(Localization.Continue_TrialDesc);
			data.showExit = true;
			return data;
		}

		// 제한시간 초과 — 되돌릴 수 없다. 나가기만 남긴다.
		public static ContinuePopupData ForTimeout()
		{
			ContinuePopupData data = new ContinuePopupData();
			data.title = Loc.Get(Localization.Common_TimeOver);
			data.desc = Loc.Get(Localization.Continue_TimeoutDesc);
			data.showExit = true;
			return data;
		}
	}

	// 히어로 사망 연출 — 팝업이 뜨기 전에 보여줄 것을 보여준다.
	//
	// 연출 값을 필드/던전 디렉터에 각각 두면 한쪽만 고쳐진다. 여기 한 곳에 모은다.
	public static class DeathSequence
	{
		// 사망부터 팝업까지 총 대기(초)
		private const float TotalSeconds = 3f;

		// 줌인 목표 크기와 걸리는 시간
		private const float ZoomSize = 3f;
		private const float ZoomInSeconds = 2f;

		// 부활 후 원래 크기로 되돌아가는 시간
		private const float ZoomResetSeconds = 0.5f;

		// 사망 애니메이션은 UnitBase.Die 가 이미 재생한다 — 여기서는 카메라와 대기만 맡는다.
		//
		// **timeScale 을 건드리지 않는다.** 0 이면 애니메이션도 줌 코루틴도 멈춰 연출이 통째로 죽는다.
		// 게임을 얼리는 것은 팝업이 떠 있는 동안의 몫이다.
		public static async UniTask PlayAsync(CancellationToken ct)
		{
			if (CameraManager.HasInstance == true)
			{
				CameraManager.Instance.ZoomTo(ZoomSize, ZoomInSeconds);
			}

			await UniTask.Delay(System.TimeSpan.FromSeconds(TotalSeconds), cancellationToken: ct);
		}

		// 부활 시 줌 복귀. 나가기(씬 전환)로 끝나면 부를 필요가 없다.
		public static void ResetZoom()
		{
			if (CameraManager.HasInstance == true)
			{
				CameraManager.Instance.ZoomReset(ZoomResetSeconds);
			}
		}
	}

	// 사망·시간초과 시 뜨는 계속하기 팝업(UIPrefab_ContinuePopup, UI Toolkit). 레이아웃은 UIToolkit/Popups/Dungeon/ContinuePopup.uxml.
	//
	// 세 상황(필드 사망 / 시험 패배 / 시간 초과)이 같은 프리팹을 쓰고, 무엇을 보여줄지는
	// ContinuePopupData 가 정한다. 게임 정지(Time.timeScale)는 호출부가 담당한다.
	public class ContinuePopup : ToolkitScreen
	{
		private Label _titleText;
		private Label _descText;
		private Button _exitButton;
		private Button _reviveButton;	// 무료 부활

		private ContinuePopupData _data;
		private UniTaskCompletionSource<ContinueChoice> _choiceSource;

		protected override void OnBind(VisualElement root)
		{
			_titleText = root.Q<Label>("title");
			_descText = root.Q<Label>("desc");
			_exitButton = root.Q<Button>("exit");
			_reviveButton = root.Q<Button>("revive");

			_exitButton.clicked += onExitClicked;
			_reviveButton.clicked += onReviveClicked;
		}

		protected override void OnDestroy()
		{
			_choiceSource?.TrySetCanceled();
			base.OnDestroy();
		}

		// 표시 후 선택까지 대기.
		public async UniTask<ContinueChoice> ShowAsync(ContinuePopupData data, CancellationToken ct)
		{
			_data = data;
			apply();

			_choiceSource = new UniTaskCompletionSource<ContinueChoice>();

			using (ct.Register(onCanceled))
			{
				return await _choiceSource.Task;
			}
		}

		private void apply()
		{
			_titleText.text = _data.title;
			_descText.text = _data.desc;

			setShown(_exitButton, _data.showExit);
			setShown(_reviveButton, _data.showRevive);
		}

		private static void setShown(VisualElement element, bool shown)
		{
			element.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
		}

		// ── 입력 ──────────────────────────────────────────────────────

		private void onReviveClicked()
		{
			_choiceSource?.TrySetResult(ContinueChoice.Revive);
		}

		private void onExitClicked()
		{
			_choiceSource?.TrySetResult(ContinueChoice.Exit);
		}

		private void onCanceled()
		{
			_choiceSource?.TrySetCanceled();
		}
	}
}
