using EDT;
using ProjectOne.Event;
using ProjectOne.Shared;
using ProjectOne.Utils;

namespace ProjectOne.DailyBonuses
{
	// 출석 진행도 — 종류(주간/월간/신규)마다 "다음에 받을 일차" 와 "쌓인 일수" 를 들고 있다. 서버(USER_DAILYBONUS)가 권위값을 가진다.
	//
	// 하루치는 접속한 날마다 열려 쌓인다 — 서버가 로그인 때 연다. 접속한 채 자정을 넘기면 여기서도 같은 규칙으로 먼저 열어 보여 주고,
	// 서버는 수령 요청을 받을 때 연다. 수령은 서버 응답으로만 바뀐다(ApplyClaimed).
	public sealed class DailyBonusBook
	{
		private readonly DailyBonusDto _dto;

		public DailyBonusBook(DailyBonusDto dto)
		{
			_dto = (dto != null) ? dto : new DailyBonusDto();
			if (_dto.progress == null)
			{
				_dto.progress = new System.Collections.Generic.List<DailyBonusProgressDto>();
			}
		}

		// 종류와 상관없이 받을 것이 있는가 — 메뉴 알림 점이 쓴다.
		public bool HasClaimable
		{
			get { return CanClaim(DailyBonusType.Newbie) || CanClaim(DailyBonusType.Week) || CanClaim(DailyBonusType.Month); }
		}

		// 다음에 받을 일차 (1부터).
		public int GetDayCount(DailyBonusType type)
		{
			return DailyBonusRules.GetOrCreate(_dto, type).dayCount;
		}

		// 열렸지만 아직 안 받은 일수.
		public int GetPendingCount(DailyBonusType type)
		{
			DailyBonusRules.OpenToday(_dto, DailyReset.GetResetDay());
			return DailyBonusRules.GetOrCreate(_dto, type).pendingCount;
		}

		public bool CanClaim(DailyBonusType type)
		{
			return GetPendingCount(type) > 0;
		}

		// 1회성 종류를 끝까지 받았는가.
		public bool IsFinished(DailyBonusType type)
		{
			return DailyBonusRules.IsFinished(type, DailyBonusRules.GetOrCreate(_dto, type));
		}

		// 서버가 수령 뒤 돌려준 진행을 그대로 반영한다.
		public void ApplyClaimed(DailyBonusProgressDto claimed)
		{
			DailyBonusProgressDto progress = DailyBonusRules.GetOrCreate(_dto, (DailyBonusType)claimed.typeId);
			progress.dayCount = claimed.dayCount;
			progress.pendingCount = claimed.pendingCount;
			progress.lastOpenedDay = claimed.lastOpenedDay;

			EventManager.Instance.Publish(new DailyBonusChangedEvent());
		}
	}
}
