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
	}
}
