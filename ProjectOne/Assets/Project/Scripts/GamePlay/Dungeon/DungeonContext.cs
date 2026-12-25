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
	// 승급 시험: Stage 는 시험을 보는 작위(MercenaryTrial.ID)이다.
	// 월드보스: Stage 는 보스(WorldBoss.ID)다. [다시 열기] 하면 판 번호 · 소환석 사용이 바뀐다.
	// 도전 콘텐츠(증명의 전장 · 콜로세움 · 룬석 광산): Stage 는 단계다. [다음 단계] · [다시 하기] 하면 판이 바뀐다.
	public sealed class DungeonContext
	{
		public EDT.Dungeon DungeonType;
		public int Stage;

		// 승급 시험 런 번호(MercenaryTrialStart 발급). 0 이면 로컬 런이라 정산 요청을 보내지 않는다.
		public int TrialRunId;

		// 월드보스 균열 옵션(RiftOption.ID)과 판 번호(WorldBossStart 발급). 판 번호 0 은 로컬 판이라 정산하지 않는다.
		public int[] WorldBossOptions = System.Array.Empty<int>();
		public int WorldBossRunId;
		public bool WorldBossUseStone;		// 소환석으로 하루 첫 처치 보상을 한 번 더 받는 판
		public int WorldBossChests;			// 통로에 놓을 보물상자 수(서버가 판을 열 때 정한다)
		public long WorldBossSeed;			// 판 시드 — 통로 처치 보상을 굴린다(RiftLoot). 서버가 정산 때 같은 값으로 다시 굴린다
		public int WorldBossDay;			// 입장한 날 — 하루 첫 처치 사용은 이 날로 남는다
		public bool WorldBossDaily;			// 입장 때 정한 하루 첫 처치 판 — 처치하면 하루 첫 처치 보상을 떨어뜨린다
		public bool WorldBossFirstKill;		// 입장 때 그 보스를 아직 잡은 적 없다 — 처치하면 첫 처치 보상을 같이 떨어뜨린다

		// 도전 콘텐츠의 판. 다른 던전이면 null.
		public ProjectOne.Shared.ChallengeRunDto ChallengeRun;

		public DungeonContext(EDT.Dungeon dungeonType, int stage)
		{
			DungeonType = dungeonType;
			Stage = stage > 0 ? stage : 1;
		}
	}
}
