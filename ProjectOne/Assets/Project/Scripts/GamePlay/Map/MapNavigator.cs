using Cysharp.Threading.Tasks;
using ProjectOne.Flow;

namespace ProjectOne.Map
{
	// 씬 이동의 단일 진입점 — 마을 귀환 / 필드 입장(Table_Field.ID) / 던전 입장.
	//
	// 네임스페이스를 정규화하는 이유 — using ProjectOne.Dungeon 을 넣으면 EDT.Dungeon enum 과
	// 충돌해 이 파일의 다른 Dungeon 참조가 깨진다.
	public static class MapNavigator
	{
		// 필드 입장. 이미 필드에 있어도 씬째 다시 띄운다 — 다른 필드의 상태를 남기지 않는다.
		// roomId 를 주면 그 방에서 시작한다(월드 탭). 0 이면 그 층에서 마지막으로 있던 방.
		public static void EnterField(int fieldId, int roomId = 0)
		{
			GameFlow.Instance.ChangeStateAsync(new WorldState(fieldId, roomId)).Forget();
		}

		// 마을 귀환. 마을은 Map.ID 없이 TownState 로 충분하다 — 마을 맵은 TownDirector 가 테이블에서 찾는다.
		public static void MoveToTown()
		{
			changeStateIfNeeded(new TownState(), typeof(TownState));
		}

		// 던전 씬으로 넘어간다. 입장 횟수 판정은 호출부가 이미 끝냈다고 본다(DungeonEntry).
		// run 은 서버가 발급한 런 — null 이면 로컬 런(개발용 이동 등)이라 정산 요청을 보내지 않는다.
		public static void StartDungeon(EDT.Dungeon type, int stage, ProjectOne.Shared.DungeonRunDto run)
		{
			ProjectOne.Dungeon.DungeonContext ctx = new ProjectOne.Dungeon.DungeonContext(type, stage);
			ctx.Run = run;
			GameFlow.Instance.ChangeStateAsync(new DungeonState(ctx)).Forget();
		}

		// 승급 시험 진입 — rank 는 시험을 보는 계급, runId 는 서버가 발급한 런(0 이면 로컬 런).
		public static void StartTrial(int rank, int runId)
		{
			ProjectOne.Dungeon.DungeonContext ctx = new ProjectOne.Dungeon.DungeonContext(EDT.Dungeon.Trial, rank);
			ctx.TrialRunId = runId;
			GameFlow.Instance.ChangeStateAsync(new DungeonState(ctx)).Forget();
		}

		// 균열 던전 진입 — 시작 웨이브(체크포인트)와 고른 균열 스킬을 싣는다.
		public static void StartRiftDungeon(int startWave, int riftSkillId, ProjectOne.Shared.DungeonRunDto run)
		{
			ProjectOne.Dungeon.DungeonContext ctx = new ProjectOne.Dungeon.DungeonContext(EDT.Dungeon.Rift, startWave);
			ctx.RiftSkillId = riftSkillId;
			ctx.Run = run;
			GameFlow.Instance.ChangeStateAsync(new DungeonState(ctx)).Forget();
		}

		// 같은 상태로 다시 들어가면 씬을 새로 로드해 히어로가 재스폰되고 위치가 초기화된다.
		private static void changeStateIfNeeded(IGameState next, System.Type stateType)
		{
			if (GameFlow.Instance.CurrentState != null && GameFlow.Instance.CurrentState.GetType() == stateType)
			{
				return;
			}

			GameFlow.Instance.ChangeStateAsync(next).Forget();
		}
	}
}
