using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Field;
using ProjectOne.Localizing;
using ProjectOne.Mail;
using ProjectOne.Notice;
using ProjectOne.UserData;

namespace ProjectOne.UI
{
	// 메뉴 팝업이 무엇으로 닫혔는가. 이어서 할 일(우편함 열기·종료 확인)은 호출자가 정한다.
	public enum MenuPopupResult
	{
		None = 0,
		Mail,
		Quit,
		Account,
		Ranking,
		HeroPass,
		DailyBonus,
		Quest,
		Map,
		Costume,
		Pet,
		Codex,
		Setting,
		Idle,
		RuneShop,
		Notice,
		Rift,
		Challenge1,		// 증명의 전장 — 뒤의 번호가 Challenge.ID 다
		Challenge2,		// 콜로세움
		Challenge3		// 룬석 광산
	}

	// 메인 메뉴 팝업(UIPrefab_MenuPopup, UI Toolkit). 레이아웃은 UIToolkit/Popups/Menu/MenuPopup.uxml.
	// UIManager.ShowMenuPopupAsync 가 열고 결과를 기다린다.
	public class MenuPopup : ToolkitScreen
	{
		private UniTaskCompletionSource _tcs;
		private MenuPopupResult _result;
		private VisualElement _mailBadge;
		private VisualElement _codexBadge;
		private VisualElement _dailyBadge;
		private VisualElement _noticeBadge;
		private readonly VisualElement[] _challengeBadges = new VisualElement[3];
		private Button _rift;

		protected override void OnBind(VisualElement root)
		{
			_mailBadge = root.Q("mail-badge");
			_mailBadge.style.display = DisplayStyle.None;
			_codexBadge = root.Q("codex-badge");
			_dailyBadge = root.Q("daily-badge");
			_noticeBadge = root.Q("notice-badge");

			root.Q("dim").RegisterCallback<ClickEvent>(onDimClicked);
			root.Q<Button>("close").clicked += onCloseClicked;
			root.Q<Button>("quest").clicked += onQuestClicked;
			root.Q<Button>("setting").clicked += onSettingClicked;
			root.Q<Button>("account").clicked += onAccountClicked;
			root.Q<Button>("mail").clicked += onMailClicked;
			root.Q<Button>("ranking").clicked += onRankingClicked;
			root.Q<Button>("pass").clicked += onPassClicked;
			root.Q<Button>("daily").clicked += onDailyClicked;
			root.Q<Button>("afk").clicked += onAfkClicked;
			root.Q<Button>("quit").clicked += onQuitClicked;
			root.Q<Button>("map").clicked += onMapClicked;
			root.Q<Button>("costume").clicked += onCostumeClicked;
			root.Q<Button>("pet").clicked += onPetClicked;
			root.Q<Button>("codex").clicked += onCodexClicked;
			root.Q<Button>("rune-shop").clicked += onRuneShopClicked;
			root.Q<Button>("notice").clicked += onNoticeClicked;
			_rift = root.Q<Button>("rift");
			_rift.clicked += onRiftClicked;
			root.Q<Button>("challenge1").clicked += onChallenge1Clicked;
			root.Q<Button>("challenge2").clicked += onChallenge2Clicked;
			root.Q<Button>("challenge3").clicked += onChallenge3Clicked;
			for (int i = 0; i < _challengeBadges.Length; i++)
			{
				_challengeBadges[i] = root.Q("challenge-badge" + (i + 1));
			}
		}

		public async UniTask<MenuPopupResult> ShowAsync(CancellationToken ct)
		{
			_result = MenuPopupResult.None;
			_tcs = new UniTaskCompletionSource();
			PlayPopupOpen();
			_codexBadge.style.display = Account.Instance.Codex.HasClaimable ? DisplayStyle.Flex : DisplayStyle.None;
			_dailyBadge.style.display = Account.Instance.DailyBonus.HasClaimable ? DisplayStyle.Flex : DisplayStyle.None;
			_noticeBadge.style.display = NoticeBoard.HasUnseen ? DisplayStyle.Flex : DisplayStyle.None;
			// 도전 콘텐츠 — 오늘 큰 보상 횟수가 남았으면 알림 점.
			for (int i = 0; i < _challengeBadges.Length; i++)
			{
				_challengeBadges[i].style.display = (Account.Instance.Challenge.GetRemaining(i + 1) > 0) ? DisplayStyle.Flex : DisplayStyle.None;
			}

			_rift.EnableInClassList("menu-grid__item--locked", WorldBossEntry.IsRiftUnlocked() == false);

			bool hasUnread = await MailSystem.HasUnreadAsync(ct);
			_mailBadge.style.display = hasUnread ? DisplayStyle.Flex : DisplayStyle.None;

			await _tcs.Task.AttachExternalCancellation(ct).SuppressCancellationThrow();
			return _result;
		}

		public void Close()
		{
			if (_tcs != null)
			{
				_tcs.TrySetResult();
			}
		}

		private void onDimClicked(ClickEvent evt)
		{
			Close();
		}

		private void onCloseClicked()
		{
			Close();
		}

		private void onMapClicked()
		{
			_result = MenuPopupResult.Map;
			Close();
		}

		private void onCostumeClicked()
		{
			_result = MenuPopupResult.Costume;
			Close();
		}

		private void onPetClicked()
		{
			_result = MenuPopupResult.Pet;
			Close();
		}

		private void onCodexClicked()
		{
			_result = MenuPopupResult.Codex;
			Close();
		}

		private void onRuneShopClicked()
		{
			_result = MenuPopupResult.RuneShop;
			Close();
		}

		private void onNoticeClicked()
		{
			_result = MenuPopupResult.Notice;
			Close();
		}

		// 균열 — 잠겼으면 메뉴를 닫지 않고 해금 조건만 알린다(균열 설계 2.1).
		private void onRiftClicked()
		{
			if (WorldBossEntry.IsRiftUnlocked() == false)
			{
				UIManager.Instance.ShowAlertMessage(Loc.Get(Localization.Rift_Locked));
				return;
			}

			_result = MenuPopupResult.Rift;
			Close();
		}

		private void onChallenge1Clicked()
		{
			_result = MenuPopupResult.Challenge1;
			Close();
		}

		private void onChallenge2Clicked()
		{
			_result = MenuPopupResult.Challenge2;
			Close();
		}

		private void onChallenge3Clicked()
		{
			_result = MenuPopupResult.Challenge3;
			Close();
		}

		private void onQuestClicked()
		{
			_result = MenuPopupResult.Quest;
			Close();
		}

		private void onMailClicked()
		{
			_result = MenuPopupResult.Mail;
			Close();
		}

		private void onQuitClicked()
		{
			_result = MenuPopupResult.Quit;
			Close();
		}

		private void onRankingClicked()
		{
			_result = MenuPopupResult.Ranking;
			Close();
		}

		private void onPassClicked()
		{
			_result = MenuPopupResult.HeroPass;
			Close();
		}

		private void onDailyClicked()
		{
			_result = MenuPopupResult.DailyBonus;
			Close();
		}

		private void onAccountClicked()
		{
			_result = MenuPopupResult.Account;
			Close();
		}

		private void onSettingClicked()
		{
			_result = MenuPopupResult.Setting;
			Close();
		}

		private void onAfkClicked()
		{
			_result = MenuPopupResult.Idle;
			Close();
		}
	}
}
