using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Currency;
using ProjectOne.Event;
using ProjectOne.Localizing;
using ProjectOne.Network;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.UserData;

namespace ProjectOne.UI
{
	// 룬 상점(소환) 팝업(UIPrefab_RuneSummonPopup, UI Toolkit). 레이아웃은 UIToolkit/Popups/RuneSummon/RuneSummonPopup.uxml.
	// 룬 화면의 소환 버튼과 메인 메뉴의 룬 상점 버튼이 연다 (스킬성장 설계 4.6).
	//
	// 소환권이 횟수만큼 있으면 소환권을, 아니면 다이아를 쓴다 — 서버(RuneSummon)와 같은 규칙(RuneSummonRules).
	// 추첨·차감은 서버가 하고, 응답을 받은 뒤 반영하고 결과를 보상 팝업으로 보여 준다.
	public sealed class RuneSummonPopup : UIPopup<NoResult, NoResult>
	{
		private const string ShortClass = "rune-summon__amount--short";

		private sealed class SummonButton
		{
			public Button button;
			public VisualElement icon;
			public Label amount;
			public int count;
			public EDT.Currency iconCurrency;
		}

		private readonly SummonButton[] _buttons = new SummonButton[2];
		private readonly ToolkitIconLoader _icons = new ToolkitIconLoader();

		private VisualElement _ticketIcon;
		private Label _ticketCount;
		private bool _pending;

		protected override void OnBind(VisualElement root)
		{
			root.Q("dim").RegisterCallback<ClickEvent>(onDimClicked);
			root.Q<Button>("close").clicked += onCloseClicked;
			root.Q<Button>("chance").clicked += onChanceClicked;

			_ticketIcon = root.Q("ticket-icon");
			_ticketCount = root.Q<Label>("ticket-count");

			_buttons[0] = bindButton(root.Q<Button>("summon-1"), RuneSummonRules.SingleCount);
			_buttons[1] = bindButton(root.Q<Button>("summon-10"), RuneSummonRules.MultiCount);
			_buttons[0].button.clicked += onSingleClicked;
			_buttons[1].button.clicked += onMultiClicked;

			EventManager.Instance.Subscribe<ResourceChangeEvent>(onCurrencyChanged);
		}

		protected override void OnDestroy()
		{
			if (IsBound == true)
			{
				EventManager.Instance.Unsubscribe<ResourceChangeEvent>(onCurrencyChanged);
			}

			_icons.ReleaseAll();
			base.OnDestroy();
		}

		private CancellationToken getDestroyToken()
		{
			return this.GetCancellationTokenOnDestroy();
		}

		protected override void OnShow(NoResult args)
		{
			_pending = false;
			_icons.SetAsync(_ticketIcon, getCurrencyIcon(RuneSummonRules.TicketCurrency), getDestroyToken()).Forget();
			render();
		}

		private SummonButton bindButton(Button button, int count)
		{
			SummonButton b = new SummonButton();
			b.button = button;
			b.icon = button.Q("icon");
			b.amount = button.Q<Label>("amount");
			b.count = count;
			b.iconCurrency = EDT.Currency.None;
			button.Q<Label>("label").text = Loc.Format(Localization.Rune_SummonCount, count);
			return b;
		}

		// ── 표시 ──────────────────────────────────────────────────────

		private void render()
		{
			int tickets = CurrencyManager.Instance.GetAmount(RuneSummonRules.TicketCurrency);
			_ticketCount.text = Loc.Format(Localization.Common_OwnedCount, tickets);

			for (int i = 0; i < _buttons.Length; i++)
			{
				renderButton(_buttons[i], tickets);
			}
		}

		// 소환권이 횟수만큼 있으면 소환권 x 횟수, 아니면 다이아 가격.
		private void renderButton(SummonButton b, int tickets)
		{
			EDT.Currency currency;
			int price;
			getPrice(b.count, tickets, out currency, out price);

			bool enough = CurrencyManager.Instance.GetAmount(currency) >= price;
			b.amount.text = price.ToString("N0");
			b.amount.EnableInClassList(ShortClass, enough == false);
			b.button.SetEnabled(enough == true && _pending == false);

			if (b.iconCurrency != currency)
			{
				b.iconCurrency = currency;
				_icons.SetAsync(b.icon, getCurrencyIcon(currency), getDestroyToken()).Forget();
			}
		}

		private static void getPrice(int count, int tickets, out EDT.Currency currency, out int price)
		{
			if (tickets >= count)
			{
				currency = RuneSummonRules.TicketCurrency;
				price = count;
				return;
			}

			currency = RuneSummonRules.DiaCurrency;
			price = RuneSummonRules.GetDiaPrice(count);
		}

		private static string getCurrencyIcon(EDT.Currency currency)
		{
			Table_Currency.Row row = Table_Currency.Get(currency);
			return (row != null) ? row.Icon : string.Empty;
		}

		// ── 입력 ──────────────────────────────────────────────────────

		private void onSingleClicked()
		{
			requestSummon(RuneSummonRules.SingleCount);
		}

		private void onMultiClicked()
		{
			requestSummon(RuneSummonRules.MultiCount);
		}

		private void requestSummon(int count)
		{
			if (_pending == true)
			{
				return;
			}

			RuneSummonRequest request = new RuneSummonRequest();
			request.count = count;
			_pending = true;
			render();
			NetworkManager.Instance.RequestRuneSummon(request, onSummonResponse);
		}

		// 계정 반영은 팝업이 닫혔어도 한다 — 서버에는 이미 저장됐다.
		private void onSummonResponse(bool success, RuneSummonResponse data, string error)
		{
			_pending = false;

			if (success == false || data == null)
			{
				Debug.LogWarning($"[RuneSummonPopup] 룬 소환 실패: {error}");
				if (this != null)
				{
					render();
				}

				return;
			}

			// 새로 해금해 빈 칸에 들어간 룬이 있으면 슬롯도 바로 저장한다 — 소환은 드물어 묶을 필요가 없다.
			Account.Instance.Runes.ApplySummonResponse(data);
			NetworkManager.Instance.FlushRuneSlotsIfDirty();
			if (this == null)
			{
				return;
			}

			render();
			UIManager.Instance.ShowRewardPopupAsync(buildGranted(data.runeIds), getDestroyToken()).Forget();
		}

		// 결과 표시 — 같은 룬은 한 칸에 수량으로 묶는다.
		private static List<GrantedReward> buildGranted(int[] runeIds)
		{
			List<GrantedReward> granted = new List<GrantedReward>();
			if (runeIds == null)
			{
				return granted;
			}

			for (int i = 0; i < runeIds.Length; i++)
			{
				int index = indexOf(granted, runeIds[i]);
				if (index >= 0)
				{
					GrantedReward merged = granted[index];
					merged.count += 1;
					granted[index] = merged;
					continue;
				}

				GrantedReward reward = new GrantedReward();
				reward.type = RewardType.Item;
				reward.itemId = runeIds[i];
				reward.count = 1;
				granted.Add(reward);
			}

			return granted;
		}

		private static int indexOf(List<GrantedReward> granted, int itemId)
		{
			for (int i = 0; i < granted.Count; i++)
			{
				if (granted[i].itemId == itemId)
				{
					return i;
				}
			}

			return -1;
		}

		private void onChanceClicked()
		{
			UIManager.Instance.ShowRuneSummonChancePopupAsync(getDestroyToken()).Forget();
		}

		private void onCurrencyChanged(ResourceChangeEvent e)
		{
			render();
		}

		private void onDimClicked(ClickEvent evt)
		{
			Close(default);
		}

		private void onCloseClicked()
		{
			Close(default);
		}
	}
}
