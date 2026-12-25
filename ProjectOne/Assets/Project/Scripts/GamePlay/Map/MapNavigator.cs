using Cysharp.Threading.Tasks;
using EDT;
using ProjectOne.Field;
using ProjectOne.Flow;
using ProjectOne.Shared;

namespace ProjectOne.Map
{
	// 씬 이동의 단일 진입점 — 필드 입장(Table_Field.ID) · 마지막 사냥터 복귀 / 승급 시험 · 월드보스 입장.
	//
	// 네임스페이스를 정규화하는 이유 — using ProjectOne.Dungeon 을 넣으면 EDT.Dungeon enum 과
	// 충돌해 이 파일의 다른 Dungeon 참조가 깨진다.
	public static class MapNavigator
	{
		// 필드 입장. 이미 필드에 있어도 씬째 다시 띄운다 — 다른 필드의 상태를 남기지 않는다.
		// roomId 를 주면 그 방에서 시작한다(모험 탭). 0 이면 그 지역에서 마지막으로 있던 방.
		public static void EnterField(int fieldId, int roomId = 0)
		{
			GameFlow.Instance.ChangeStateAsync(new WorldState(fieldId, roomId)).Forget();
		}

		// 마지막 사냥터 가운데로 간다 — 접속 · 승급 시험 · 월드보스 종료 뒤 (월드진행 설계 7.5).
		// 아직 사냥터가 없으면 월드 1 · 첫 지역 시작 방이다.
		public static UniTask EnterHuntFieldAsync()
		{
			Table_FieldRoom.Row room = Table_FieldRoom.Get(FieldProgress.GetHuntRoomId());
			if (room == null)
			{
				Table_Field.Row first = FieldRoomRules.FindEdgeField(1, false);
				room = (first != null) ? FieldRoomRules.FindStartRoom(first.ID) : null;
			}

			if (room == null)
			{
				UnityEngine.Debug.LogError("[MapNavigator] 월드 1 의 첫 지역 시작 방이 없습니다.");
				return UniTask.CompletedTask;
			}

			return GameFlow.Instance.ChangeStateAsync(new WorldState(room.FieldID, room.ID));
		}

		// 승급 시험 진입 — rank 는 시험을 보는 작위, runId 는 서버가 발급한 런(0 이면 로컬 런).
		public static void StartTrial(int rank, int runId)
		{
			ProjectOne.Dungeon.DungeonContext ctx = new ProjectOne.Dungeon.DungeonContext(EDT.Dungeon.Trial, rank);
			ctx.TrialRunId = runId;
			GameFlow.Instance.ChangeStateAsync(new DungeonState(ctx)).Forget();
		}

		// 월드보스(균열) 진입 — 받은 판(WorldBossEntry.StartAsync)으로 들어간다. runId 0 은 로컬 판이다.
		public static void StartWorldBoss(ProjectOne.Shared.WorldBossRunDto run)
		{
			ProjectOne.Dungeon.DungeonContext ctx = new ProjectOne.Dungeon.DungeonContext(EDT.Dungeon.WorldBoss, run.bossId);
			ctx.WorldBossOptions = (run.options != null) ? run.options : System.Array.Empty<int>();
			ctx.WorldBossRunId = run.runId;
			ctx.WorldBossUseStone = run.useStone;
			ctx.WorldBossChests = run.chests;
			ctx.WorldBossSeed = run.seed;
			ctx.WorldBossDay = run.day;
			ctx.WorldBossDaily = run.daily;
			ctx.WorldBossFirstKill = run.firstKill;
			GameFlow.Instance.ChangeStateAsync(new DungeonState(ctx)).Forget();
		}

		// 도전 콘텐츠 진입 — 받은 판(ChallengeEntry.StartAsync)으로 들어간다. runId 0 은 로컬 판이다.
		public static void StartChallenge(ChallengeRunDto run)
		{
			ProjectOne.Dungeon.DungeonContext ctx = new ProjectOne.Dungeon.DungeonContext(Table_Challenge.Get(run.challengeId).Dungeon, run.stage);
			ctx.ChallengeRun = run;
			GameFlow.Instance.ChangeStateAsync(new DungeonState(ctx)).Forget();
		}
	}
}
