using System;
using EDT;
using ProjectOne.Localizing;

namespace ProjectOne.Utils
{
	// 일일 콘텐츠의 갱신 경계. 한국 시간 0시(UTC+9)에 하루가 넘어간다.
	//
	// TimeZoneInfo 를 쓰지 않는 이유 — 타임존 ID 가 플랫폼마다 달라("Korea Standard Time" vs "Asia/Seoul")
	// 모바일에서 조회에 실패한다. 한국은 서머타임이 없어 고정 오프셋으로 충분하다.
	//
	// 기준 시계는 기기의 UTC 다. 서버 시간 동기화가 붙으면 여기 한 곳만 갈아끼우면 된다.
	public static class DailyReset
	{
		private const int RESET_HOUR = 0;

		private static readonly TimeSpan KstOffset = TimeSpan.FromHours(9);

		// 다음 갱신까지 남은 시간.
		public static TimeSpan GetRemaining()
		{
			DateTime nowKst = getUtcNow() + KstOffset;
			DateTime todayReset = nowKst.Date.AddHours(RESET_HOUR);

			// 오늘 경계를 이미 지났으면 다음 경계는 내일이다.
			DateTime next = (nowKst < todayReset) ? todayReset : todayReset.AddDays(1);

			return next - nowKst;
		}

		// 갱신 남은시간 표기 — "7시간 4분 30초". 앞자리가 0이면 생략한다. 던전 팝업들이 함께 쓴다.
		public static string FormatDuration(int totalSeconds)
		{
			int hour = totalSeconds / 3600;
			int minute = (totalSeconds % 3600) / 60;
			int second = totalSeconds % 60;

			if (hour > 0)
			{
				return Loc.Format(Localization.Time_HourMinuteSecond, hour, minute, second);
			}

			if (minute > 0)
			{
				return Loc.Format(Localization.Time_MinuteSecond, minute, second);
			}

			return Loc.Format(Localization.Time_Second, second);
		}

		// 오늘이 몇 번째 갱신일인지 — 경계로 자른 날짜의 일련번호.
		// 값이 달라졌다는 것이 곧 "하루가 넘어갔다" 는 뜻이다. 절대 날짜가 아니므로 비교에만 쓴다.
		// 서버(던전 입장·필드보스 처치)와 같은 식을 쓴다 — 공유 ResetDay.
		public static int GetResetDay()
		{
			return ProjectOne.Shared.ResetDay.FromUtc(getUtcNow());
		}

		// 로컬 서버로 배속 시험을 할 때는 게임 시간이 앞서간 만큼 날짜도 함께 앞서간다. 평소에는 0 이다.
		private static DateTime getUtcNow()
		{
			return DateTime.UtcNow + ProjectOne.Network.LocalBackend.ClockOffset;
		}
	}
}
