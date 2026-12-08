using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;

namespace ProjectOne.Dungeon
{
	// 승급 시험 — 시험관(보스) 1판 (계급 설계 3장). Stage 는 시험을 보는 계급(MercenaryTrial.ID)이다.
	// 시험관 스폰 그룹을 MonsterLevel 로 소환하고, 모두 쓰러뜨리면 클리어다. 제한 시간은 DungeonDirector 가 센다.
	public sealed class TrialDungeonMode : StageModeBase
	{
		// 입장 직후 시험관이 나타나기까지의 지연(초) — 히어로가 자리를 잡을 시간.
		private const float BossSpawnDelay = 2f;

		protected override async UniTask RunAsync(DungeonContext ctx, CancellationToken ct)
		{
			Table_MercenaryTrial.Row trial = Table_MercenaryTrial.Get(ctx.Stage);
			if (trial == null)
			{
				Debug.LogError($"[TrialDungeonMode] MercenaryTrial 행이 없습니다 — 계급 {ctx.Stage}");
				return;
			}

			await UniTask.Delay(TimeSpan.FromSeconds(BossSpawnDelay), DelayType.DeltaTime, PlayerLoopTiming.Update, ct);

			SpawnGroupRunner.SpawnGroup(trial.MonsterSpawnGroupID, trial.MonsterLevel);

			// ActiveCount 는 스폰 요청 즉시 오르므로 소환 직후 조기 참이 되지 않는다.
			await UniTask.WaitUntil(AreMonstersCleared, PlayerLoopTiming.Update, ct);

			_result = DungeonResult.Cleared;
		}
	}
}
