namespace ProjectOne.Shared
{
	// 용병단 저장 DTO — 서버-클라 공유 영속 스키마 (USER_MERCENARY, 계급 설계 6장).
	// 계급은 MercenaryRank.ID(1 = F … 9 = SSS)다. 의뢰 슬롯·교체 횟수는 의뢰 게시판 구현 때 여기에 더한다.
	[System.Serializable]
	public class MercenaryDto
	{
		public int rank = MercenaryRules.FirstRank;
	}
}
