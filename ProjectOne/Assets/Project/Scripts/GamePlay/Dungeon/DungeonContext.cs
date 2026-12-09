namespace ProjectOne.Dungeon
{
	// 스테이지 1판의 진행 결과. 모드가 확정하고 DungeonDirector 가 폴링한다.
	public enum DungeonResult
	{
		InProgress,
		Cleared,
		Defeat,
	}

	// 던전 진입 파라미터. DungeonState → DungeonDirector 로 전달된다.
	//
	// 승급 시험: Stage 는 시험을 보는 계급(MercenaryTrial.ID)이다.
	public sealed class DungeonContext
	{
		public EDT.Dungeon DungeonType;
		public int Stage;

		// 승급 시험 런 번호(MercenaryTrialStart 발급). 0 이면 로컬 런이라 정산 요청을 보내지 않는다.
		public int TrialRunId;

		public DungeonContext(EDT.Dungeon dungeonType, int stage)
		{
			DungeonType = dungeonType;
			Stage = stage > 0 ? stage : 1;
		}
	}
}
