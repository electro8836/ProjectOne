using EDT;

namespace ProjectOne.Shared
{
	// 용병단 규칙 중 테이블만 보고 판단하는 부분. 클라·서버 공용 (계급 설계 2장).
	//
	// 계급은 MercenaryRank 의 ID 다 — 1 이 시작 계급(F)이고 하나씩 오른다. 행 하나가 그 계급의 누적 스탯을 가진다.
	public static class MercenaryRules
	{
		public const int FirstRank = 1;

		// 저장값을 테이블에 있는 계급으로 맞춘다 — 없거나 범위 밖이면 시작 계급이다.
		public static int GetRank(MercenaryDto dto)
		{
			int rank = (dto != null) ? dto.rank : FirstRank;
			return (Table_MercenaryRank.Get(rank) != null) ? rank : FirstRank;
		}

		public static Table_MercenaryRank.Row GetRow(MercenaryDto dto)
		{
			return Table_MercenaryRank.Get(GetRank(dto));
		}

		// 마지막 계급인가 — 다음 행이 없으면 더 오를 곳이 없다.
		public static bool IsMaxRank(int rank)
		{
			return Table_MercenaryRank.Get(rank + 1) == null;
		}

		// ── 승급 시험 (계급 설계 3장) ──────────────────────────────────

		// 시험 정산 허용 오차(초) — 입장 로딩·통신 지연만큼 제한 시간보다 늦게 와도 받아 준다.
		public const int TrialSettleSlackSeconds = 30;

		// 이보다 빨리 깬 클리어는 받지 않는다(입장 연출·로딩만으로도 이보다 길다).
		public const int TrialMinClearSeconds = 5;

		// 이 계급에서 볼 시험. 마지막 계급이거나 행이 없으면 null.
		public static Table_MercenaryTrial.Row GetTrial(int rank)
		{
			if (IsMaxRank(rank) == true)
			{
				return null;
			}

			return Table_MercenaryTrial.Get(rank);
		}

		// 지금 계급의 시험에 필요한 누적 공적. 시험이 없으면 0.
		public static int GetRequiredMerit(int rank)
		{
			Table_MercenaryTrial.Row trial = GetTrial(rank);
			return (trial != null) ? trial.RequiredMerit : 0;
		}

		// 누적 공적이 지금 계급 시험의 필요 공적 이상인가 (계급 설계 3.1).
		public static bool HasEnoughMerit(MercenaryDto dto)
		{
			int merit = (dto != null) ? dto.merit : 0;
			return merit >= GetRequiredMerit(GetRank(dto));
		}
	}
}
