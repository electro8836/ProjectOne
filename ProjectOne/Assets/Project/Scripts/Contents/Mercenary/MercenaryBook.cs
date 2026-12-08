using EDT;
using ProjectOne.Shared;

namespace ProjectOne.Mercenaries
{
	// 용병단 도메인 모델 — 현재 용병 계급 (계급 설계 2장). 서버(USER_MERCENARY)가 권위값을 가진다.
	// 계급 스탯은 MercenaryAspect 가 히어로에 건다.
	public sealed class MercenaryBook
	{
		private readonly int _rank;

		public MercenaryBook(MercenaryDto dto)
		{
			_rank = MercenaryRules.GetRank(dto);
		}

		// 현재 계급 — MercenaryRank.ID (1 = F).
		public int Rank
		{
			get { return _rank; }
		}

		// 현재 계급 행. 테이블이 비었으면 null.
		public Table_MercenaryRank.Row Row
		{
			get { return Table_MercenaryRank.Get(_rank); }
		}

		// 다음 계급 행. 마지막 계급이면 null.
		public Table_MercenaryRank.Row NextRow
		{
			get { return Table_MercenaryRank.Get(_rank + 1); }
		}
	}
}
