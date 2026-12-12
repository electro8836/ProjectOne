using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 출석 규칙 중 테이블만 보고 판단하는 부분. 클라·서버 공용.
	//
	// 종류(주간/월간/신규)마다 IsDisabled 를 뺀 행을 DayCount 오름차순으로 세운 것이 한 사이클이다.
	// 사이클 길이가 순환 기준이다 — 마지막 일차를 받으면 1일차로 돌아간다. 신규(1회성)는 돌아가지 않고 끝난다.
	//
	// 접속한 날마다 종류별로 하루치가 열려 쌓이고(OpenToday), 수령은 쌓인 몫을 일차 순서대로 한꺼번에 받는다(Advance).
	public static class DailyBonusRules
	{
		private static readonly List<Table_DailyBonus.Row> _empty = new List<Table_DailyBonus.Row>();

		// 종류 → DayCount 오름차순 행. 처음 쓸 때 만든다.
		private static Dictionary<DailyBonusType, List<Table_DailyBonus.Row>> _byType;

		// 종류 하나의 전체 일차. DayCount 오름차순이며 인덱스 0 이 1일차다.
		public static IReadOnlyList<Table_DailyBonus.Row> GetDays(DailyBonusType type)
		{
			ensureBuilt();

			List<Table_DailyBonus.Row> list;
			if (_byType.TryGetValue(type, out list) == true)
			{
				return list;
			}

			return _empty;
		}

		// dayCount 는 1부터다. 없으면 null.
		public static Table_DailyBonus.Row GetDay(DailyBonusType type, int dayCount)
		{
			IReadOnlyList<Table_DailyBonus.Row> list = GetDays(type);
			for (int i = 0; i < list.Count; i++)
			{
				if (list[i].DayCount == dayCount)
				{
					return list[i];
				}
			}

			return null;
		}

		// 한 사이클의 길이 — 순환 판정에 쓴다.
		public static int GetCycleLength(DailyBonusType type)
		{
			return GetDays(type).Count;
		}

		// 순환하지 않고 한 번으로 끝나는 종류인지.
		public static bool IsOneTime(DailyBonusType type)
		{
			return type == DailyBonusType.Newbie;
		}

		// 1회성 종류를 마지막 일차까지 받았는지. 순환하는 종류는 끝나지 않는다.
		public static bool IsFinished(DailyBonusType type, DailyBonusProgressDto progress)
		{
			return IsOneTime(type) == true && progress.dayCount > GetCycleLength(type);
		}

		// 종류 하나의 진행. 기록이 없으면 1일차부터 시작하는 기록을 만들어 넣는다.
		public static DailyBonusProgressDto GetOrCreate(DailyBonusDto dto, DailyBonusType type)
		{
			for (int i = 0; i < dto.progress.Count; i++)
			{
				DailyBonusProgressDto progress = dto.progress[i];
				if (progress != null && progress.typeId == (int)type)
				{
					if (progress.dayCount <= 0)
					{
						progress.dayCount = 1;
					}

					return progress;
				}
			}

			DailyBonusProgressDto created = new DailyBonusProgressDto();
			created.typeId = (int)type;
			created.dayCount = 1;
			dto.progress.Add(created);
			return created;
		}

		// 오늘 처음이면 모든 종류에 하루치를 연다. today 는 ResetDay 값. 바뀌었으면 true.
		public static bool OpenToday(DailyBonusDto dto, int today)
		{
			ensureBuilt();

			bool changed = false;
			Dictionary<DailyBonusType, List<Table_DailyBonus.Row>>.Enumerator e = _byType.GetEnumerator();
			while (e.MoveNext() == true)
			{
				DailyBonusType type = e.Current.Key;
				DailyBonusProgressDto progress = GetOrCreate(dto, type);
				if (progress.lastOpenedDay == today || IsFinished(type, progress) == true)
				{
					continue;
				}

				progress.lastOpenedDay = today;
				changed = true;

				// 1회성은 남은 일차보다 많이 쌓이지 않는다.
				if (IsOneTime(type) == false || progress.pendingCount < GetCycleLength(type) - progress.dayCount + 1)
				{
					progress.pendingCount++;
				}
			}

			return changed;
		}

		// 쌓인 하루치 하나를 받은 것으로 넘긴다 — 순환하는 종류는 주기 끝에서 1로 돌아온다.
		public static void Advance(DailyBonusType type, DailyBonusProgressDto progress)
		{
			progress.pendingCount--;
			progress.dayCount++;

			if (IsOneTime(type) == false && progress.dayCount > GetCycleLength(type))
			{
				progress.dayCount = 1;
			}
		}

		// ── 내부 ──────────────────────────────────────────────────────

		private static void ensureBuilt()
		{
			if (_byType != null)
			{
				return;
			}

			Dictionary<DailyBonusType, List<Table_DailyBonus.Row>> byType = new Dictionary<DailyBonusType, List<Table_DailyBonus.Row>>();

			Dictionary<int, Table_DailyBonus.Row>.Enumerator e = Table_DailyBonus.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_DailyBonus.Row row = e.Current.Value;
				if (row.IsDisabled == true || row.DailyBonusType == DailyBonusType.None)
				{
					continue;
				}

				List<Table_DailyBonus.Row> list;
				if (byType.TryGetValue(row.DailyBonusType, out list) == false)
				{
					list = new List<Table_DailyBonus.Row>();
					byType.Add(row.DailyBonusType, list);
				}

				list.Add(row);
			}

			Dictionary<DailyBonusType, List<Table_DailyBonus.Row>>.Enumerator se = byType.GetEnumerator();
			while (se.MoveNext() == true)
			{
				se.Current.Value.Sort(compareByDayCount);
			}

			_byType = byType;
		}

		private static int compareByDayCount(Table_DailyBonus.Row a, Table_DailyBonus.Row b)
		{
			return a.DayCount.CompareTo(b.DayCount);
		}
	}
}
