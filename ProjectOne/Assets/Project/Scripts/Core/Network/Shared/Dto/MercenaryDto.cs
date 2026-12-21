namespace ProjectOne.Shared
{
	// 작위 저장 DTO — 서버-클라 공유 영속 스키마 (USER_MERCENARY, 작위 설계 5장).
	// 작위는 MercenaryRank.ID(1 = 종자 … 9 = 대공)다.
	[System.Serializable]
	public class MercenaryDto
	{
		public int rank = MercenaryRules.FirstRank;

		// 진행 중인 승급 시험 — 입장 때 서버가 발급하고 정산 때 지운다. 없으면 null.
		public MercenaryTrialRunDto trialRun;
	}

	// 승급 시험 1판 — rank 는 시험을 볼 때의 작위(MercenaryTrial.ID)다.
	[System.Serializable]
	public class MercenaryTrialRunDto
	{
		public int runId;
		public int rank;
		public long startUnixMs;
	}
}
