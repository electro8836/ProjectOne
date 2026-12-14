using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using EDT;
using ProjectOne.DailyBonuses;
using ProjectOne.Network;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.UserData;
using ProjectOne.Utils;
using UnityEngine;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 출석 팝업 Presenter — 각 칸의 상태를 정하고, 사용자가 누른 칸을 수령 처리한다.
	//
	// **수령은 사용자가 Focus 가 켜진 칸을 눌러야 일어난다.** 열자마자 자동으로 주면
	// 무엇을 받았는지 보이지 않아 수령 연출이 성립하지 않는다.
	// 접속한 날마다 쌓인 몫이 모두 Focus 로 켜지고, 그중 아무 칸이나 누르면 일차 순서대로 한꺼번에 받는다.
	// 받고 나면 그 칸은 Check 로 바뀌고, 같은 칸을 다시 누르면 슬롯 정보 팝업이 뜬다
	// (슬롯이 "지금 받을 수 있는가" 하나만 기억하므로 자연히 그렇게 갈린다).
	//
	// 신규·주간·월간은 각각 눌러서 받는다 — 탭마다 따로 수령하는 것이 출석 UI 의 보통 동작이다.
	public sealed class DailyBonusPopupPresenter : Presenter<DailyBonusPopup>
	{
		private readonly List<DailyBonusSlotData> _slotData = new List<DailyBonusSlotData>(30);

		// 지급 결과 버퍼 — 서버 응답을 RewardGranter 로 인벤/지갑에 반영할 때 재사용한다.
		private readonly List<GrantedReward> _granted = new List<GrantedReward>(4);

		// 서버 응답 대기 중인 수령 — 응답 전 재요청을 막는다(입력은 네트워크 차단막도 막는다).
		private bool _pendingClaim;
		private DailyBonusType _pendingType;
		private bool _isDisposed;

		private Action _onSecondTick;
		private Action<DailyBonusType> _onTabSelected;
		private Action _onClaimRequested;

		// 마지막으로 그린 남은 분 — 표시 단위가 분이라 초가 바뀔 때마다 TMP 를 건드리지 않는다.
		private int _renderedMinute = -1;

		private DailyBonusType _currentType = DailyBonusType.Week;

		// 렌더 단위 취소 — 아이콘 로드가 await 라 탭을 연타하면 렌더가 겹친다.
		private CancellationTokenSource _renderCts;

		protected override void OnInitialize()
		{
			_onSecondTick = onSecondTick;
			_onTabSelected = onTabSelected;
			_onClaimRequested = onClaimRequested;

			view.OnSecondTick += _onSecondTick;
			view.OnTabSelected += _onTabSelected;
			view.OnClaimRequested += _onClaimRequested;
		}

		protected override void OnDispose()
		{
			_isDisposed = true;

			if (_renderCts != null)
			{
				_renderCts.Cancel();
				_renderCts.Dispose();
				_renderCts = null;
			}

			view.OnSecondTick -= _onSecondTick;
			view.OnTabSelected -= _onTabSelected;
			view.OnClaimRequested -= _onClaimRequested;
		}

		public async UniTask ShowAsync(CancellationToken ct)
		{
			// 신규 출석은 끝까지 받으면 탭이 없다. 남아 있으면 맨 앞이라 그 탭으로 연다.
			bool hasNewbie = DailyBonusCatalog.GetCycleLength(DailyBonusType.Newbie) > 0
				&& Account.Instance.DailyBonus.IsFinished(DailyBonusType.Newbie) == false;
			view.SetTabShown(DailyBonusType.Newbie, hasNewbie);

			_currentType = hasNewbie ? DailyBonusType.Newbie : DailyBonusType.Week;
			buildSlotData(_currentType);
			refreshTabBadges();

			// TabGroup.Select 는 OnTabChanged 를 쏘지 않는다 — 첫 렌더는 직접 부른다.
			view.SelectTab(_currentType);
			await view.RenderAsync(_currentType, _slotData, ct);

			refreshTime();
			view.Reveal();
		}

		// ── 수령 ──────────────────────────────────────────────────────────

		// 정말 지금 받을 것이 있는지 다시 확인하고 서버에 수령을 요청한다.
		// 연타나 화면이 다시 그려지기 전의 늦은 클릭이 두 번 들어와도 여기서 걸린다.
		private bool tryClaim(DailyBonusType type)
		{
			DailyBonusBook book = Account.Instance.DailyBonus;
			if (_pendingClaim == true || NetworkManager.Instance.IsLoggedIn == false || book.CanClaim(type) == false)
			{
				return false;
			}

			int dayCount = book.GetDayCount(type);
			Table_DailyBonus.Row row = DailyBonusCatalog.GetDay(type, dayCount);
			if (row == null)
			{
				Debug.LogWarning($"[DailyBonus] {type} {dayCount}일차 행이 없다 — DailyBonus 테이블을 확인한다.");
				return false;
			}

			DailyBonusClaimRequest request = new DailyBonusClaimRequest();
			request.typeId = (int)type;
			request.dayCount = dayCount;

			_pendingClaim = true;
			_pendingType = type;
			NetworkManager.Instance.RequestDailyBonusClaim(request, onClaimed);
			return true;
		}

		// 계정 반영은 팝업이 닫혔어도 한다 — 서버에는 이미 저장됐다. 다시 그리기만 팝업이 살아 있을 때 한다.
		private void onClaimed(bool success, DailyBonusClaimResponse data, string error)
		{
			DailyBonusType type = _pendingType;
			_pendingClaim = false;

			if (success == false || data == null)
			{
				Debug.LogWarning($"[DailyBonus] {type} 수령 실패: {error}");
				return;
			}

			_granted.Clear();
			RewardGranter.FromServer(data.rewards, data.equipments, _granted);
			RewardGranter.ApplyAll(_granted, false);

			Account.Instance.DailyBonus.ApplyClaimed(data.progress);

			if (_isDisposed == true)
			{
				return;
			}

			if (type != _currentType)
			{
				refreshTabBadges();
				return;
			}

			render(_currentType);
		}

		// ── 렌더 ──────────────────────────────────────────────────────────

		// Check 는 "이번 주기에서 이미 받은 칸", Focus 는 "쌓여서 지금 받을 수 있는 칸" 이다.
		// 받을 것이 없으면 Focus 는 마지막에 받은 칸에 남고, 날이 바뀌어야 다음 칸으로 옮겨간다.
		private void buildSlotData(DailyBonusType type)
		{
			_slotData.Clear();

			DailyBonusBook book = Account.Instance.DailyBonus;

			int nextDay = book.GetDayCount(type);
			int pending = book.GetPendingCount(type);

			// 받을 것이 없는데 다음이 1일차면 방금 주기를 다 받은 것이다 — 다음 날까지 전부 받은 칸으로 둔다.
			if (pending <= 0 && nextDay <= 1)
			{
				nextDay = DailyBonusCatalog.GetCycleLength(type) + 1;
			}

			IReadOnlyList<Table_DailyBonus.Row> days = DailyBonusCatalog.GetDays(type);
			for (int i = 0; i < days.Count; i++)
			{
				Table_DailyBonus.Row row = days[i];

				DailyBonusSlotData data = default(DailyBonusSlotData);
				data.dayCount = row.DayCount;
				data.rewardGroupId = row.RewardGroupID;
				data.isClaimed = row.DayCount < nextDay;
				data.isClaimable = (row.DayCount >= nextDay) && (row.DayCount < nextDay + pending);
				data.isFocused = data.isClaimable || (pending <= 0 && row.DayCount == nextDay - 1);

				_slotData.Add(data);
			}
		}

		private void render(DailyBonusType type)
		{
			buildSlotData(type);
			refreshTabBadges();

			if (_renderCts != null)
			{
				_renderCts.Cancel();
				_renderCts.Dispose();
			}

			_renderCts = CancellationTokenSource.CreateLinkedTokenSource(view.GetDestroyToken());
			view.RenderAsync(type, _slotData, _renderCts.Token).Forget();
		}

		private void refreshTabBadges()
		{
			DailyBonusBook book = Account.Instance.DailyBonus;
			view.SetTabBadge(DailyBonusType.Newbie, book.CanClaim(DailyBonusType.Newbie));
			view.SetTabBadge(DailyBonusType.Week, book.CanClaim(DailyBonusType.Week));
			view.SetTabBadge(DailyBonusType.Month, book.CanClaim(DailyBonusType.Month));
		}

		// ── View 입력 핸들러 ──────────────────────────────────────────────

		private void onTabSelected(DailyBonusType type)
		{
			_currentType = type;
			render(_currentType);
		}

		// Focus 가 켜진 칸을 눌렀다. 다시 그리기는 서버 응답(onClaimed)에서 한다.
		private void onClaimRequested()
		{
			tryClaim(_currentType);
		}

		// 1초마다. 남은 분이 그대로면 문자열을 새로 만들지 않는다.
		private void onSecondTick()
		{
			refreshTime();
		}

		private void refreshTime()
		{
			int remaining = (int)DailyReset.GetRemaining().TotalSeconds;
			if (remaining < 0)
			{
				remaining = 0;
			}

			int minute = remaining / 60;
			if (minute == _renderedMinute)
			{
				return;
			}

			// 팝업을 띄워 둔 채 경계를 넘으면 그 자리에서 다음 칸에 Focus 가 켜져야 한다.
			if (minute > _renderedMinute && _renderedMinute >= 0)
			{
				render(_currentType);
			}

			_renderedMinute = minute;
			view.SetTimeText(Loc.Format(Localization.DailyBonus_NextReward, formatRemain(remaining)));
		}

		// "18시간 42분" — 두 단위 고정. BuffSlot.formatRemain(큰 단위 하나)과 축이 달라 공용화하지 않는다.
		private static string formatRemain(int totalSeconds)
		{
			int hour = totalSeconds / 3600;
			int minute = (totalSeconds % 3600) / 60;

			if (hour <= 0)
			{
				return Loc.Format(Localization.Time_Minute, minute);
			}

			return Loc.Format(Localization.Time_HourMinute, hour, minute);
		}
	}
}
