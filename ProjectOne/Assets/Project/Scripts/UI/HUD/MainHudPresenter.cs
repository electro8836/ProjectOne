using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;
using ProjectOne.Event;
using ProjectOne.Mail;
using ProjectOne.UserData;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// MainHud 의 Presenter — 맥락 전환·메뉴 배지·메뉴 팝업을 맡고 View 에는 표시만 지시한다.
	// 체력·버프 등 자기 이벤트를 받는 위젯은 MainHud 의 Hud* 클래스가 따로 그린다.
	public sealed class MainHudPresenter : Presenter<MainHud>
	{
		private bool _hasUnreadMail;

		protected override void OnInitialize()
		{
			EventManager.Instance.Subscribe<GameStateChangedEvent>(onGameStateChanged);
			EventManager.Instance.Subscribe<MailChangedEvent>(onMailChanged);
			EventManager.Instance.Subscribe<CodexChangedEvent>(onCodexChanged);
			EventManager.Instance.Subscribe<DailyBonusChangedEvent>(onDailyBonusChanged);

			view.OnMenuRequested += onMenuRequested;

			// 부트 직후에는 어느 콘텐츠도 아니다 — 전부 숨긴 상태에서 시작한다.
			view.ApplyContext(HudContext.None);

			refreshMenuBadgeAsync().Forget();
		}

		protected override void OnDispose()
		{
			EventManager.Instance.Unsubscribe<GameStateChangedEvent>(onGameStateChanged);
			EventManager.Instance.Unsubscribe<MailChangedEvent>(onMailChanged);
			EventManager.Instance.Unsubscribe<CodexChangedEvent>(onCodexChanged);
			EventManager.Instance.Unsubscribe<DailyBonusChangedEvent>(onDailyBonusChanged);

			if (view != null)
			{
				view.OnMenuRequested -= onMenuRequested;
			}
		}

		// ── 이벤트 ────────────────────────────────────────────────────

		// 상태 전이가 곧 맥락 전환이다. 어떤 버튼이 보일지는 View 인스펙터가 정한다.
		private void onGameStateChanged(GameStateChangedEvent e)
		{
			view.ApplyContext(HudContexts.FromState(e.StateType));

			// 접속한 채 자정을 넘기면 출석 몫이 새로 열린다 — 이동할 때 알림 점을 맞춘다.
			refreshMenuBadge();
		}

		// 메뉴 배지 = 미확인 메일 또는 도감·출석에 받을 것.
		private void onMailChanged(MailChangedEvent e)
		{
			_hasUnreadMail = e.HasUnread;
			refreshMenuBadge();
		}

		private void onCodexChanged(CodexChangedEvent e)
		{
			refreshMenuBadge();
		}

		private void onDailyBonusChanged(DailyBonusChangedEvent e)
		{
			refreshMenuBadge();
		}

		private void refreshMenuBadge()
		{
			view.SetMenuBadge(_hasUnreadMail || Account.Instance.Codex.HasClaimable || Account.Instance.DailyBonus.HasClaimable);
		}

		// HUD 가 처음 설 때 한 번 — 그 뒤로는 MailChangedEvent · CodexChangedEvent · DailyBonusChangedEvent 와 상태 전이로 갱신된다.
		private async UniTaskVoid refreshMenuBadgeAsync()
		{
			bool hasUnread = await MailSystem.HasUnreadAsync(view.GetCancellationTokenOnDestroy());
			if (view == null)
			{
				return;
			}

			_hasUnreadMail = hasUnread;
			refreshMenuBadge();
		}

		// ── 메뉴 팝업 ─────────────────────────────────────────────────

		private void onMenuRequested()
		{
			openMenuAsync().Forget();
		}

		// 메뉴가 닫힌 뒤 고른 항목의 팝업을 띄운다.
		private async UniTaskVoid openMenuAsync()
		{
			CancellationToken ct = view.GetCancellationTokenOnDestroy();
			MenuPopupResult result = await UIManager.Instance.ShowMenuPopupAsync(ct);

			if (result == MenuPopupResult.Mail)
			{
				await UIManager.Instance.ShowMailBoxPopupAsync(ct);
			}
			else if (result == MenuPopupResult.Quit)
			{
				await confirmQuitAsync(ct);
			}
			else if (result == MenuPopupResult.Account)
			{
				await UIManager.Instance.ShowAccountPopupAsync(ct);
			}
			else if (result == MenuPopupResult.Ranking)
			{
				await UIManager.Instance.ShowRankingPopupAsync(ct);
			}
			else if (result == MenuPopupResult.HeroPass)
			{
				await UIManager.Instance.ShowHeroPassPopupAsync(ct);
			}
			else if (result == MenuPopupResult.DailyBonus)
			{
				await UIManager.Instance.ShowDailyBonusPopupAsync(ct);
			}
			else if (result == MenuPopupResult.Quest)
			{
				await UIManager.Instance.ShowQuestListPopupAsync(ct);
			}
			else if (result == MenuPopupResult.Map)
			{
				await UIManager.Instance.OpenMapScreenAsync(ct);
			}
			else if (result == MenuPopupResult.Costume)
			{
				await UIManager.Instance.OpenCostumeScreenAsync(ct);
			}
			else if (result == MenuPopupResult.Pet)
			{
				await UIManager.Instance.OpenPetScreenAsync(ct);
			}
			else if (result == MenuPopupResult.Codex)
			{
				await UIManager.Instance.ShowCodexPopupAsync(ct);
			}
		}

		// 잘못 눌러 꺼지지 않도록 한 번 더 확인받는다.
		private async UniTask confirmQuitAsync(CancellationToken ct)
		{
			CommonPopupData data;
			data.title = Loc.Get(Localization.Menu_Quit);
			data.desc = Loc.Get(Localization.Menu_QuitConfirm);
			data.button1Text = Loc.Get(Localization.Common_No);
			data.button2Text = Loc.Get(Localization.Common_Yes);
			data.isDanger = false;

			// 아니오·닫기·Dim 은 팝업만 닫는다.
			(bool cancelled, CommonPopupResult result) = await UIManager.Instance.ShowCommonPopupAsync(data, ct).SuppressCancellationThrow();
			if (cancelled == true || result != CommonPopupResult.Button2)
			{
				return;
			}

			quitGame();
		}

		// 에디터에서는 플레이 모드를 유지한 채 로그만 남기고, 빌드에서는 앱을 종료한다.
		private void quitGame()
		{
#if UNITY_EDITOR
			Debug.Log("[MainHudPresenter] 게임 종료 요청 (에디터에서는 종료하지 않음)");
#else
			Application.Quit();
#endif
		}
	}
}
