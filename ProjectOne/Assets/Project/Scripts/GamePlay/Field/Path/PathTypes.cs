using UnityEngine;
using EDT;

namespace ProjectOne.Field
{
	// 길 조각의 종류 (월드진행 설계 3.2·3.4·5.1)
	public enum PathChunkKind
	{
		Normal,		// 출구 1개
		Fork,		// 출구 2개 — 큰길 / 이벤트
		Event,		// 이벤트 출구 너머 조각 1개. 지나면 다시 일반 조각
		Gate		// 10단계 게이지 첫 100% 때 한 번 붙는 관문 조각
	}

	// 샛길 끝·이벤트 조각에 놓이는 것 (설계 3.4·3.5)
	public enum PathPocketKind
	{
		Random,		// 샛길 — 켤 때 보물상자·정예 무리·제단 중 하나로 정한다
		Chest,
		Altar,
		ElitePack
	}

	public static class PathSides
	{
		public static PathSide Opposite(PathSide side)
		{
			if (side == PathSide.Up)
			{
				return PathSide.Down;
			}

			if (side == PathSide.Down)
			{
				return PathSide.Up;
			}

			if (side == PathSide.Left)
			{
				return PathSide.Right;
			}

			if (side == PathSide.Right)
			{
				return PathSide.Left;
			}

			return PathSide.None;
		}

		// 조각 바깥쪽을 향하는 단위 벡터
		public static Vector2Int ToOffset(PathSide side)
		{
			if (side == PathSide.Up)
			{
				return Vector2Int.up;
			}

			if (side == PathSide.Down)
			{
				return Vector2Int.down;
			}

			if (side == PathSide.Left)
			{
				return Vector2Int.left;
			}

			if (side == PathSide.Right)
			{
				return Vector2Int.right;
			}

			return Vector2Int.zero;
		}
	}
}
