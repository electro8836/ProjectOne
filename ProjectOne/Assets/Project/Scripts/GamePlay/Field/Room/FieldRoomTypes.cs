using System.Collections.Generic;
using ProjectOne.Reward;

namespace ProjectOne.Field
{
	// 방의 면. 방은 사각형이라 문은 면마다 최대 1개다.
	public enum FieldRoomSide
	{
		Up,
		Down,
		Left,
		Right
	}

	// 문 너머 방의 종류 (월드진행 설계 3.3). 이벤트·보스방은 아직 열리지 않는다.
	public enum FieldRoomType
	{
		Normal,
		Elite,
		Event,
		Boss
	}

	public static class FieldRoomSides
	{
		// 위 문으로 나가면 다음 방의 아래 문으로 들어온다.
		public static FieldRoomSide Opposite(FieldRoomSide side)
		{
			if (side == FieldRoomSide.Up)
			{
				return FieldRoomSide.Down;
			}

			if (side == FieldRoomSide.Down)
			{
				return FieldRoomSide.Up;
			}

			if (side == FieldRoomSide.Left)
			{
				return FieldRoomSide.Right;
			}

			return FieldRoomSide.Left;
		}
	}

	// 클리어로 열린 문 하나 — 문 너머 방의 종류와, 그 방을 클리어하면 받을 보상(이미 굴려 둔 것).
	public sealed class FieldDoorOffer
	{
		public FieldRoomDoor door;
		public FieldRoomType roomType;
		public readonly List<GrantedReward> rewards = new List<GrantedReward>(3);
	}
}
