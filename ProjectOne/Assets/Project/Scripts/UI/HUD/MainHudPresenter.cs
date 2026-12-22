using System.Threading;
using Cysharp.Threading.Tasks;
using ProjectOne.Event;
using ProjectOne.Mail;
using ProjectOne.Notice;
using ProjectOne.UserData;

namespace ProjectOne.UI
{
	// MainHud 의 Presenter — 맥락 전환·메뉴 배지·메뉴 팝업을 맡고 View 에는 표시만 지시한다.
	// 체력·버프 등 자기 이벤트를 받는 위젯은 MainHud 의 Hud* 클래스가 따로 그린다.
	public sealed class MainHudPresenter : Presenter<MainHud>
	{
		private bool _hasUnreadMail;
		private bool _hasUnseenNotice;

		protected override void OnInitialize()
		{
			EventManager.Instance.Subscribe<GameStateChangedEvent>(onGameStateChanged);
			EventManager.Instance.Subscribe<MailChangedEvent>(onMailChanged);
			EventManager.Instance.Subscribe<CodexChangedEvent>(onCodexChanged);
			EventManager.Instance.Subscribe<DailyBonusChangedEvent>(onDailyBonusChanged);
			EventManager.Instance.Subscribe<NoticeChangedEvent>(onNoticeChanged);

			view.OnMenuRequested += onMenuRequested;

			// 부트 직후에는 어느 콘텐츠도 아니다 — 전부 숨긴 상태에서 시작한다.
			view.ApplyContext(HudContext.None);

			// 타이틀로 돌아갔다 HUD 를 새로 만들 때는 접속 조회가 다시 돌지 않는다 — 이미 읽은 공지로 시작한다.
			_hasUnseenNotice = NoticeBoard.HasUnseen;
			refreshMenuBadgeAsync().Forget();
		}

		protected override void OnDispose()
		{
			EventManager.Instance.Unsubscribe<GameStateChangedEvent>(onGameStateChanged);
			EventManager.Instance.Unsubscribe<MailChangedEvent>(onMailChanged);
			EventManager.Instance.Unsubscribe<CodexChangedEvent>(onCodexChanged);
			EventManager.Instance.Unsubscribe<DailyBonusChangedEvent>(onDailyBonusChanged);
			EventManager.Instance.Unsubscribe<NoticeChangedEvent>(onNoticeChanged);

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

		// 메뉴 배지 = 미확인 메일 · 안 본 공지 또는 도감·출석에 받을 것.
		private void onMailChanged(MailChangedEvent e)
		{
			_hasUnreadMail = e.HasUnread;
			refreshMenuBadge();
		}

		private void onNoticeChanged(NoticeChangedEvent e)
		{
			_hasUnseenNotice = e.HasUnseen;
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
			view.SetMenuBadge(_hasUnreadMail || _hasUnseenNotice || Account.Instance.Codex.HasClaimable || Account.Instance.DailyBonus.HasClaimable);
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
				await UIManager.Instance.ConfirmQuitAsync(ct);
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
			else if (result == MenuPopupResult.Setting)
			{
				await UIManager.Instance.ShowPopupAsync<SettingsPopup, NoResult, NoResult>(UIPopupId.Settings, default, ct);
			}
			else if (result == MenuPopupResult.Idle)
			{
				await UIManager.Instance.OpenIdleModeAsync(ct);
			}
			else if (result == MenuPopupResult.RuneShop)
			{
				await UIManager.Instance.ShowRuneSummonPopupAsync(ct);
			}
			else if (result == MenuPopupResult.Notice)
			{
				NoticePopupArgs args;
				args.refresh = true;
				args.focusId = null;
				await UIManager.Instance.ShowPopupAsync<NoticePopup, NoticePopupArgs, NoResult>(UIPopupId.Notice, args, ct);
			}
			else if (result == MenuPopupResult.Rift)
			{
				await WorldScreen.OpenRiftAsync(0, ct);
			}
		}
	}
}
