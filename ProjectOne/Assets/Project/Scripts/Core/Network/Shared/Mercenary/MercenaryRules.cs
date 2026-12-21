using EDT;

namespace ProjectOne.Shared
{
	// 작위 규칙 중 테이블만 보고 판단하는 부분. 클라·서버 공용 (작위 설계 2장).
	//
	// 작위는 MercenaryRank 의 ID 다 — 1 이 시작 작위(종자)이고 하나씩 오른다. 행 하나가 그 작위의 누적 스탯을 가진다.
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
