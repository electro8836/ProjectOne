using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.CameraSystem;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 계속하기 팝업에서 유저가 고른 것.
	public enum ContinueChoice
	{
		Exit,     // 나가기 — 마지막 사냥터로 복귀
		Revive,   // 무료 부활 — 필드
		Canceled, // 고르지 않고 닫힘 — 타이틀 복귀 등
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
		public int autoReviveSeconds;   // 이만큼 지나면 누르지 않아도 부활한다. 0 이면 기다린다

		// 필드는 손을 놓고 사냥하는 곳이다 — 쓰러진 채로 멈춰 있지 않게 한다.
		private const int FieldReviveSeconds = 5;

		// 필드 사망 — 같은 방 입구에서 부활하고 방 게이지가 줄어든다 (월드진행 설계 4.5).
		public static ContinuePopupData ForFieldDeath()
		{
			ContinuePopupData data = new ContinuePopupData();
			data.title = Loc.Get(Localization.Continue_Dead);
			data.desc = Loc.Get(Localization.Continue_FieldDesc);
			data.showRevive = true;
			data.autoReviveSeconds = FieldReviveSeconds;
			return data;
		}

		// 균열 사망 — 남은 포탈로 마지막으로 지난 자리에서 다시 시작한다 (균열 설계 4.3).
		public static ContinuePopupData ForRiftDeath(int portalsLeft)
		{
			ContinuePopupData data = new ContinuePopupData();
			data.title = Loc.Get(Localization.Continue_Dead);
			data.desc = Loc.Format(Localization.Rift_PortalLeftDesc, portalsLeft);
			data.showRevive = true;
			data.autoReviveSeconds = FieldReviveSeconds;
			return data;
		}

		// 공략 중 사망 · 수호자 · 층 보스 패배 — 마지막 사냥터에서 부활하고 그 방의 공략은 처음부터다 (월드진행 설계 4.5).
		public static ContinuePopupData ForClearDefeat(bool encounter)
		{
			ContinuePopupData data = new ContinuePopupData();
			data.title = Loc.Get((encounter == true) ? Localization.Continue_EncounterTitle : Localization.Continue_Dead);
			data.desc = Loc.Get(Localization.Continue_ClearFailDesc);
			data.showRevive = true;
			data.autoReviveSeconds = FieldReviveSeconds;
			return data;
		}

		// 층 보스 패배 — 보스 방 입구에서 부활하고 [도전] 을 다시 누를 수 있다 (월드진행 설계 4.5).
		public static ContinuePopupData ForFloorBossDefeat()
		{
			ContinuePopupData data = new ContinuePopupData();
			data.title = Loc.Get(Localization.Continue_EncounterTitle);
			data.desc = Loc.Get(Localization.Continue_FloorBossDesc);
			data.showRevive = true;
			data.autoReviveSeconds = FieldReviveSeconds;
			return data;
		}

		// 제단 판 중 사망 — 판은 실패로 끝나고 제단 방 입구에서 부활한다 (월드진행 설계 10.2).
		public static ContinuePopupData ForAltarDefeat()
		{
			ContinuePopupData data = new ContinuePopupData();
			data.title = Loc.Get(Localization.Continue_Dead);
			data.desc = Loc.Get(Localization.Continue_AltarDesc);
			data.showRevive = true;
			data.autoReviveSeconds = FieldReviveSeconds;
			return data;
		}

		// 승급 시험 패배 — 부활 없이 끝난다. 잃는 것이 없다(작위 설계 3.4).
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
	// ContinuePopupData 가 정한다.
	// 팝업 층에 띄운다 — 창 층에 두면 메뉴·탭이 다른 창을 열 때 함께 닫혀 부활이 끊긴다.
	public class ContinuePopup : UIPopup<ContinuePopupData, ContinueChoice>
	{
		private Label _titleText;
		private Label _descText;
		private Label _countText;	// 자동 부활까지 남은 시간
		private Button _exitButton;
		private Button _reviveButton;	// 무료 부활

		private float _autoReviveLeft;
		private int _shownSeconds;

		// 게임을 멈추고 창을 띄운 뒤 고르면 다시 움직인다. 던전의 남은 제한시간도 timeScale 0 으로 함께 멈춘다.
		// 타이틀 복귀나 씬 전환으로 닫히면 취소 예외를 낸다 — 부활·사냥터 복귀로 이어지지 않게 한다.
		public static async UniTask ShowPausedAsync(ContinuePopupData data, CancellationToken ct)
		{
			Time.timeScale = 0f;
			ContinueChoice choice = await UIManager.Instance.ShowPopupAsync<ContinuePopup, ContinuePopupData, ContinueChoice>(UIPopupId.Continue, data, ct, ContinueChoice.Canceled);
			Time.timeScale = 1f;

			ct.ThrowIfCancellationRequested();
			if (choice == ContinueChoice.Canceled)
			{
				throw new System.OperationCanceledException();
			}
		}

		protected override ContinueChoice CancelledResult
		{
			get { return ContinueChoice.Canceled; }
		}

		protected override void OnBind(VisualElement root)
		{
			_titleText = root.Q<Label>("title");
			_descText = root.Q<Label>("desc");
			_countText = root.Q<Label>("count");
			_exitButton = root.Q<Button>("exit");
			_reviveButton = root.Q<Button>("revive");

			_exitButton.clicked += onExitClicked;
			_reviveButton.clicked += onReviveClicked;
		}

		// 창이 떠 있는 동안 게임은 멈춰 있다(timeScale 0) — 실제 시간으로 센다.
		private void Update()
		{
			// 통신 중에는 세지 않는다 — 재연결이 끝나며 되돌리는 시간 배율(멈춤)이 부활 뒤에 덮인다.
			if (_autoReviveLeft <= 0f || UIManager.Instance.IsNetworkBusy == true)
			{
				return;
			}

			_autoReviveLeft -= Time.unscaledDeltaTime;
			if (_autoReviveLeft <= 0f)
			{
				onReviveClicked();
				return;
			}

			refreshCount();
		}

		protected override void OnShow(ContinuePopupData data)
		{
			_titleText.text = data.title;
			_descText.text = data.desc;

			setShown(_exitButton, data.showExit);
			setShown(_reviveButton, data.showRevive);

			_autoReviveLeft = data.autoReviveSeconds;
			setShown(_countText, _autoReviveLeft > 0f);
			refreshCount();
		}

		private void refreshCount()
		{
			int seconds = Mathf.CeilToInt(_autoReviveLeft);
			if (seconds == _shownSeconds)
			{
				return;
			}

			_shownSeconds = seconds;
			_countText.text = Loc.Format(Localization.Continue_AutoRevive, seconds);
		}

		private static void setShown(VisualElement element, bool shown)
		{
			element.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
		}

		// ── 입력 ──────────────────────────────────────────────────────

		// 부활·나가기는 골라야 한다 — 뒤로가기로 닫지 않는다.
		public override bool OnBackPressed()
		{
			return true;
		}

		private void onReviveClicked()
		{
			Close(ContinueChoice.Revive);
		}

		private void onExitClicked()
		{
			Close(ContinueChoice.Exit);
		}
	}
}
