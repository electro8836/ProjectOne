using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 작위 규칙 중 테이블만 보고 판단하는 부분. 클라·서버 공용 (작위 설계 2장).
	//
	// 작위는 MercenaryRank 의 ID 다 — 1 이 시작 작위(종자)이고 하나씩 오른다. 행은 그 작위에서 새로 오르는 스탯만 가지고, 앞 작위의 몫에 더해진다.
	public static class MercenaryRules
	{
		public const int FirstRank = 1;

		// 저장값을 테이블에 있는 작위로 맞춘다 — 없거나 범위 밖이면 시작 작위다.
		public static int GetRank(MercenaryDto dto)
		{
			int rank = (dto != null) ? dto.rank : FirstRank;
			return (Table_MercenaryRank.Get(rank) != null) ? rank : FirstRank;
		}

		public static Table_MercenaryRank.Row GetRow(MercenaryDto dto)
		{
			return Table_MercenaryRank.Get(GetRank(dto));
		}

		// 시작 작위부터 이 작위까지 받은 스탯 옵션 — 같은 옵션은 더해 한 칸으로 묶는다 (작위 설계 2.2).
		public static void CollectBonuses(int rank, List<KeyValuePair<Option, float>> result)
		{
			result.Clear();
			for (int i = FirstRank; i <= rank; i++)
			{
				Table_MercenaryRank.Row row = Table_MercenaryRank.Get(i);
				if (row == null)
				{
					return;
				}

				addBonus(result, row.Opt1_ID, row.Opt1_Val);
				addBonus(result, row.Opt2_ID, row.Opt2_Val);
			}
		}

		private static void addBonus(List<KeyValuePair<Option, float>> result, Option option, float value)
		{
			if (option == Option.None || value == 0f)
			{
				return;
			}

			for (int i = 0; i < result.Count; i++)
			{
				if (result[i].Key == option)
				{
					result[i] = new KeyValuePair<Option, float>(option, result[i].Value + value);
					return;
				}
			}

			result.Add(new KeyValuePair<Option, float>(option, value));
		}

		// 마지막 작위인가 — 다음 행이 없으면 더 오를 곳이 없다.
		public static bool IsMaxRank(int rank)
		{
			return Table_MercenaryRank.Get(rank + 1) == null;
		}

		// ── 승급 시험 (작위 설계 3장) ──────────────────────────────────

		// 시험 정산 허용 오차(초) — 입장 로딩·통신 지연만큼 제한 시간보다 늦게 와도 받아 준다.
		public const int TrialSettleSlackSeconds = 30;

		// 이 작위에서 볼 시험. 마지막 작위이거나 행이 없으면 null.
		public static Table_MercenaryTrial.Row GetTrial(int rank)
		{
			if (IsMaxRank(rank) == true)
			{
				return null;
			}

			return Table_MercenaryTrial.Get(rank);
		}
	}
}
