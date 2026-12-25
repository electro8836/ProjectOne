using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using ProjectOne.Shared;
using ProjectOne.Unit;

namespace ProjectOne.Dungeon
{
	// 룬석 광산 — 몬스터 없이 등급이 다른 광석을 모두 부순다. 자리는 판마다 바뀐다 (도전콘텐츠 설계 4.3).
	public sealed class RuneMineMode : ChallengeModeBase
	{
		// 광석끼리 · 히어로와 띄우는 거리
		private const float OreSpacing = 1.7f;
		private const float HeroSpacing = 1.8f;
		private const int PlaceTries = 40;

		private readonly List<Vector3> _placed = new List<Vector3>();

		protected override UniTask SpawnAsync(CancellationToken ct)
		{
			for (int grade = 0; grade < _stage.OreCounts.Length; grade++)
			{
				for (int i = 0; i < _stage.OreCounts[grade]; i++)
				{
					Vector3 pos = pickPosition();
					_placed.Add(pos);
					MonsterSpawnManager.Instance.SpawnOneShot(ChallengeRules.GetOreMonsterId(grade), _stage.MonsterLevel, pos);
				}
			}

			return UniTask.CompletedTask;
		}

		// 먼저 놓은 광석과 떨어진 자리를 찾는다 — 못 찾으면 가장 멀었던 자리.
		private Vector3 pickPosition()
		{
			Vector3 best = Vector3.zero;
			float bestGap = -1f;
			for (int t = 0; t < PlaceTries; t++)
			{
				Vector3 pos = RandomInSlotRect();
				float gap = Vector2.Distance(pos, DungeonDirector.HeroStartPosition) - HeroSpacing;
				for (int i = 0; i < _placed.Count; i++)
				{
					gap = Mathf.Min(gap, Vector2.Distance(pos, _placed[i]) - OreSpacing);
				}

				if (gap >= 0f)
				{
					return pos;
				}

				if (bestGap < 0f && (best == Vector3.zero || gap > bestGap))
				{
					best = pos;
					bestGap = gap;
				}
			}

			return best;
		}
	}
}
