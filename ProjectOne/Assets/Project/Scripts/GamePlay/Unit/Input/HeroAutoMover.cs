using UnityEngine;
using ProjectOne.Map;
using ProjectOne.Skill;

namespace ProjectOne.Unit
{
	// 자동전투 이동 (메인컨셉 설계 5-1) — 조이스틱을 놓은 동안 HeroController 가 이동 방향을 여기서 받는다.
	//
	//   적이 있으면   : 가장 가까운 적에게 사거리 안쪽까지 다가가 멈춘다 (공격은 HeroAutoBehavior)
	//   적이 없으면   : 제자리에 선다 — 방 이동은 유저만 한다 (월드진행 설계 7.1)
	//                   균열 통로에서는 다음 웨이포인트로 걷는다 (균열 설계 4.1, RiftCorridor 가 SetAdvance 로 정한다)
	//
	// 길은 몬스터용 플로우필드를 거꾸로 따라가 찾는다. 그 필드는 히어로를 향해 구워져 있으므로
	// 목표 칸에서 흐름을 따라 히어로 쪽으로 걸어오다 히어로 바로 옆 칸에 닿으면, 그 칸이 히어로의 다음 걸음이다.
	// 따로 경로를 굽지 않아 추가 비용이 걸음 수만큼의 조회뿐이다.
	public static class HeroAutoMover
	{
		// 적 탐색 반경 — 가장 큰 방 하나를 덮는 크기
		private const float SearchRange = 20f;

		// 사거리에서 이만큼 안쪽까지 붙는다 — 사거리 끝에 서면 적이 조금만 물러나도 다시 걷는다.
		private const float StopRangeRatio = 0.8f;

		// 사거리를 모를 때(스킬 없음) 멈추는 거리
		private const float FallbackStopRange = 1f;

		// 흐름을 거슬러 걷는 최대 칸 수 — 가장 큰 방(32칸)의 대각선보다 길다.
		private const int MaxTraceSteps = 64;

		// 자동 전진 목표에 이만큼 붙으면 선다
		private const float AdvanceArriveDistance = 0.3f;

		// 균열 통로의 자동 전진 목표 — 통로를 벗어나면 ClearAdvance 로 지운다.
		private static bool _advancing;
		private static Vector2 _advancePoint;

		public static void SetAdvance(Vector2 point)
		{
			_advancing = true;
			_advancePoint = point;
		}

		public static void ClearAdvance()
		{
			_advancing = false;
		}

		public static Vector2 GetMove(Hero hero)
		{
			UnitBase target = TargetResolver.FindNearestEnemy(hero, hero.CachedPos, SearchRange, null);
			if (target != null)
			{
				return approach(hero, target.CachedPos);
			}

			if (_advancing == true && (_advancePoint - hero.CachedPos).sqrMagnitude > AdvanceArriveDistance * AdvanceArriveDistance)
			{
				return Steer(hero.CachedPos, _advancePoint);
			}

			return Vector2.zero;
		}

		private static Vector2 approach(Hero hero, Vector2 targetPos)
		{
			float range = (hero.SkillContainer != null) ? hero.SkillContainer.GetMinSkillRange() : 0f;
			float stop = (range > 0f) ? range * StopRangeRatio : FallbackStopRange;

			Vector2 delta = targetPos - hero.CachedPos;
			if (delta.sqrMagnitude <= stop * stop)
			{
				return Vector2.zero;
			}

			return Steer(hero.CachedPos, targetPos);
		}

		// 목표 칸에서 흐름을 따라 히어로 옆 칸까지 걸어와 그 칸 쪽으로 향한다.
		// 흐름이 없는 칸(굽지 않은 맵·막힌 곳)을 만나면 곧장 간다.
		public static Vector2 Steer(Vector2 from, Vector2 to)
		{
			Vector2 straight = (to - from).normalized;
			if (MapManager.HasInstance == false)
			{
				return straight;
			}

			TilemapGrid grid = MapManager.Instance.GridAt(from);
			if (grid == null)
			{
				return straight;
			}

			Vector3Int heroCell = grid.WorldToCell(from);
			Vector3Int cell = grid.WorldToCell(to);
			for (int i = 0; i < MaxTraceSteps; i++)
			{
				if (Mathf.Abs(cell.x - heroCell.x) <= 1 && Mathf.Abs(cell.y - heroCell.y) <= 1)
				{
					// 목표가 처음부터 바로 옆이면 칸 중심이 아니라 목표 자체로 간다.
					if (i == 0)
					{
						return straight;
					}

					return (grid.CellToWorld(cell) - from).normalized;
				}

				Vector2 flow = grid.GetFlowDirection(grid.CellToWorld(cell));
				if (flow == Vector2.zero)
				{
					return straight;
				}

				cell = new Vector3Int(cell.x + Mathf.RoundToInt(flow.x), cell.y + Mathf.RoundToInt(flow.y), 0);
			}

			return straight;
		}
	}
}
