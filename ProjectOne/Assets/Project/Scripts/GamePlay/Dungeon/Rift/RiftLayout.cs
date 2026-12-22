using System.Collections.Generic;
using UnityEngine;

namespace ProjectOne.Dungeon
{
	// 균열 통로 배치 (균열 설계 3.1) — 조각 6개를 판마다 무작위로 이어 붙인 칸 좌표 배치. 같은 시드면 같은 배치다.
	//
	// 정식 손 제작 조각이 나오기 전의 임시 조각이다 — 직선 · 좁은 복도 · 광장 세 모양을 코드로 정한다.
	// 길은 동쪽 · 북쪽으로만 꺾어 나가므로 되돌아와 겹치지 않는다(광장 뒤쪽 돌출이 이웃 조각과 조금 겹칠 수는 있는데, 바닥이 합쳐질 뿐이다).
	// 바닥 칸의 바깥 테두리가 벽이 된다(필드 방과 같은 구조).
	//
	// 조각은 들어오는 이음 칸(P) 중심에서 진행 방향으로 길이 L, 옆으로 폭 W 의 사각형이다.
	// 다음 조각의 이음 칸은 이 조각 끝의 W×W 정사각형 중심이다 — 이어지는 조각이 그 정사각형과 겹쳐 길이 끊기지 않는다.
	public sealed class RiftLayout
	{
		public enum PieceKind
		{
			Straight,
			Narrow,
			Plaza
		}

		// 무리 하나 — 칸 좌표 중심, 마릿수, 정예 포함 여부
		public struct Pack
		{
			public Vector2Int cell;
			public int count;
			public bool elite;
		}

		public const int PieceCount = 6;

		// 큰 무리가 모인 구간(설계 3.1 가안 2 ~ 3곳) — 광장이 맡는다. 광장마다 정예 무리 하나가 기본이다.
		private const int PlazaCount = 2;

		private const int StraightLength = 48;
		private const int StraightWidth = 12;
		private const int NarrowLength = 40;
		private const int NarrowWidth = 8;
		private const int PlazaLength = 34;
		private const int PlazaWidth = 22;

		// 무리 간격 — 다음 무리가 거의 항상 화면 안에 보이게 촘촘히 둔다(설계 3.1).
		private const int PackSpacing = 7;

		// 조각 앞뒤 끝에서 무리를 두지 않는 칸 수
		private const int PackMarginStart = 5;
		private const int PackMarginEnd = 4;

		// 시작 지점 근처는 비워 둔다 — 히어로가 자리를 잡을 시간
		private const int StartSafeCells = 18;

		// 벽에서 무리 중심까지 띄우는 칸 수
		private const int WallClearance = 3;

		private const int StraightPackSize = 4;
		private const int NarrowPackSize = 3;
		private const int PlazaPackSize = 12;
		private const int ElitePackNormals = 2;

		// 바닥 사각형(칸) — 조각 순서
		public readonly List<RectInt> Rects = new List<RectInt>(PieceCount);

		// 자동 전진 경로(칸) — 첫 점이 시작 지점, 마지막 점이 보스 포탈 앞
		public readonly List<Vector2Int> Waypoints = new List<Vector2Int>(PieceCount * 2 + 1);

		public readonly List<Pack> Packs = new List<Pack>(32);

		// 보물상자 후보 자리(칸) — 광장의 정예 무리 반대편 구석, 길에서 살짝 벗어난 곳 (설계 3.2)
		public readonly List<Vector2Int> ChestCells = new List<Vector2Int>(4);

		// 보스 포탈이 붙는 끝 벽 칸과 그 벽이 막는 방향(동쪽이면 (1,0))
		public Vector2Int PortalWallCell;
		public Vector2Int PortalDir;

		private RiftLayout()
		{
		}

		// eliteMultiplier — 정예 무리 배수(정예 출몰 옵션, 설계 5.1). 1 이면 기본.
		public static RiftLayout Build(int seed, int eliteMultiplier)
		{
			System.Random rng = new System.Random(seed);
			RiftLayout layout = new RiftLayout();

			PieceKind[] kinds = pickKinds(rng);

			// 광장마다 정예 무리 하나가 기본이고, 배수만큼 늘어난 몫은 직선 · 좁은 복도에 고르게 나눠 둔다.
			int extraElites = PlazaCount * (Mathf.Max(eliteMultiplier, 1) - 1);
			int corridorPieces = 0;
			for (int i = 1; i < kinds.Length; i++)
			{
				if (kinds[i] != PieceKind.Plaza)
				{
					corridorPieces++;
				}
			}

			Vector2Int joint = Vector2Int.zero;
			Vector2Int dir = Vector2Int.right;
			layout.Waypoints.Add(joint);

			for (int i = 0; i < kinds.Length; i++)
			{
				// 첫 조각은 동쪽으로 시작한다. 그 뒤로는 반반 확률로 꺾는다(동 ↔ 북).
				if (i > 0 && rng.Next(2) == 0)
				{
					dir = (dir == Vector2Int.right) ? Vector2Int.up : Vector2Int.right;
				}

				int length = getLength(kinds[i]);
				int width = getWidth(kinds[i]);
				RectInt rect = makeRect(joint, dir, length, width);
				layout.Rects.Add(rect);

				Vector2Int exit = joint + dir * (length - width);
				layout.Waypoints.Add(joint + dir * ((length - width) / 2));
				layout.Waypoints.Add(exit);

				// 남은 몫을 남은 조각 수로 나눠 올림 — 마지막 조각까지 남김없이 놓인다.
				int pieceElites = 0;
				if (i > 0 && kinds[i] != PieceKind.Plaza && corridorPieces > 0)
				{
					pieceElites = (extraElites + corridorPieces - 1) / corridorPieces;
					extraElites -= pieceElites;
					corridorPieces--;
				}

				layout.addPacks(kinds[i], joint, dir, length, width, i == 0, i == kinds.Length - 1, pieceElites, rng);

				if (i == kinds.Length - 1)
				{
					layout.PortalDir = dir;
					layout.PortalWallCell = exit + dir * (width / 2);
				}

				joint = exit;
			}

			return layout;
		}

		// 첫 조각은 직선, 광장은 둘, 나머지는 직선 · 좁은 복도를 섞는다.
		// 광장은 마지막 자리에 두지 않는다 — 보스 포탈 앞은 비워 둔다.
		private static PieceKind[] pickKinds(System.Random rng)
		{
			PieceKind[] kinds = new PieceKind[PieceCount];
			kinds[0] = PieceKind.Straight;
			for (int i = 1; i < PieceCount; i++)
			{
				kinds[i] = (i % 2 == 0) ? PieceKind.Straight : PieceKind.Narrow;
			}

			int placed = 0;
			while (placed < PlazaCount)
			{
				int at = 1 + rng.Next(PieceCount - 2);
				if (kinds[at] == PieceKind.Plaza)
				{
					continue;
				}

				kinds[at] = PieceKind.Plaza;
				placed++;
			}

			return kinds;
		}

		private static int getLength(PieceKind kind)
		{
			if (kind == PieceKind.Plaza)
			{
				return PlazaLength;
			}

			return (kind == PieceKind.Narrow) ? NarrowLength : StraightLength;
		}

		private static int getWidth(PieceKind kind)
		{
			if (kind == PieceKind.Plaza)
			{
				return PlazaWidth;
			}

			return (kind == PieceKind.Narrow) ? NarrowWidth : StraightWidth;
		}

		// 이음 칸 중심 기준 — 진행 방향으로 [−W/2, L−W/2), 옆으로 [−W/2, W/2).
		private static RectInt makeRect(Vector2Int joint, Vector2Int dir, int length, int width)
		{
			int half = width / 2;
			if (dir == Vector2Int.right)
			{
				return new RectInt(joint.x - half, joint.y - half, length, width);
			}

			return new RectInt(joint.x - half, joint.y - half, width, length);
		}

		// 조각의 무리를 깐다. 광장은 가운데 큰 무리 + 정예 무리, 나머지는 간격마다 작은 무리.
		private void addPacks(PieceKind kind, Vector2Int joint, Vector2Int dir, int length, int width, bool first, bool last, int extraElites, System.Random rng)
		{
			Vector2Int side = new Vector2Int(dir.y, dir.x);
			int half = width / 2;
			int lateralRange = Mathf.Max(half - WallClearance, 0);

			// 광장은 가운데에 큰 무리, 옆 벽 쪽에 정예 무리.
			if (kind == PieceKind.Plaza)
			{
				Vector2Int center = joint + dir * ((length - width) / 2);
				addPack(center, PlazaPackSize, false);
				addPack(center + side * lateralRange, ElitePackNormals + 1, true);
				ChestCells.Add(joint + dir * (length - half - WallClearance) - side * lateralRange);
				ChestCells.Add(joint + dir * (-half + WallClearance) - side * lateralRange);
				return;
			}

			int packSize = (kind == PieceKind.Narrow) ? NarrowPackSize : StraightPackSize;
			int from = -half + PackMarginStart;
			int to = length - half - PackMarginEnd;
			if (first == true)
			{
				from = Mathf.Max(from, StartSafeCells);
			}

			// 마지막 조각은 보스 포탈 앞을 비운다.
			if (last == true)
			{
				to -= PackSpacing;
			}

			for (int along = from; along < to; along += PackSpacing)
			{
				int lateral = (lateralRange > 0) ? rng.Next(-lateralRange, lateralRange + 1) : 0;
				addPack(joint + dir * along + side * lateral, packSize, false);
			}

			// 늘어난 정예 무리 — 조각 길이를 고르게 나눈 자리에, 벽 쪽 양옆을 번갈아 둔다.
			for (int k = 0; k < extraElites; k++)
			{
				int along = -half + (length * (k + 1)) / (extraElites + 1);
				int lateral = (k % 2 == 0) ? -lateralRange : lateralRange;
				addPack(joint + dir * along + side * lateral, ElitePackNormals + 1, true);
			}
		}

		private void addPack(Vector2Int cell, int count, bool elite)
		{
			Pack pack = new Pack();
			pack.cell = cell;
			pack.count = count;
			pack.elite = elite;
			Packs.Add(pack);
		}
	}
}
