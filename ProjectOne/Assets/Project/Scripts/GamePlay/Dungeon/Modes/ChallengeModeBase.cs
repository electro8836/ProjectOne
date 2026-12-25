using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;
using ProjectOne.Challenges;
using ProjectOne.Map;
using ProjectOne.Shared;
using ProjectOne.Unit;

namespace ProjectOne.Dungeon
{
	// 도전 콘텐츠(증명의 전장 · 콜로세움 · 룬석 광산) 공통 — 3초를 센 뒤 제한 시간이 돌기 시작한다 (도전콘텐츠 설계 2.1).
	// 단계의 대상을 모두 처치 · 파괴하면 클리어다.
	public abstract class ChallengeModeBase : StageModeBase
	{
		private const int CountdownSeconds = 3;

		protected Table_Challenge.Row _challenge;
		protected Table_ChallengeStage.Row _stage;

		// 시작까지 남은 초. 0 이면 시작했다.
		public int Countdown { get; private set; }

		protected override async UniTask RunAsync(DungeonContext ctx, CancellationToken ct)
		{
			_challenge = Table_Challenge.Get(ctx.ChallengeRun.challengeId);
			_stage = ChallengeRules.GetStage(ctx.ChallengeRun.challengeId, ctx.ChallengeRun.stage);

			DungeonDirector.Instance.HoldTimeLimit(true);
			Countdown = CountdownSeconds;
			while (Countdown > 0)
			{
				await UniTask.Delay(TimeSpan.FromSeconds(1), DelayType.DeltaTime, PlayerLoopTiming.Update, ct);
				Countdown--;
			}

			DungeonDirector.Instance.HoldTimeLimit(false);

			await SpawnAsync(ct);
			await UniTask.WaitUntil(isAllCleared, PlayerLoopTiming.Update, ct);
			_result = DungeonResult.Cleared;
		}

		// 대상을 내보낸다 — 마지막 대상까지 내보내면 끝난다.
		protected abstract UniTask SpawnAsync(CancellationToken ct);

		private static bool isAllCleared()
		{
			return ChallengeRun.KillCount >= ChallengeRun.TotalCount;
		}

		// 맵의 1 · 2번 슬롯이 이루는 사각형 안의 임의 자리
		protected static Vector3 RandomInSlotRect()
		{
			IReadOnlyList<DungeonSpawnSlot> slots = MapManager.Instance.GetSlotsOfCurrentMap();
			if (slots.Count < 2)
			{
				Debug.LogError("[ChallengeModeBase] 등장 구역 슬롯이 2개보다 적습니다.");
				return Vector3.zero;
			}

			Vector3 a = slots[0].transform.position;
			Vector3 b = slots[1].transform.position;
			return new Vector3(UnityEngine.Random.Range(a.x, b.x), UnityEngine.Random.Range(a.y, b.y), 0f);
		}
	}
}
