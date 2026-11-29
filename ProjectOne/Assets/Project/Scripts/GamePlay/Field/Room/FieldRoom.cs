using UnityEngine;

namespace ProjectOne.Field
{
	// 방 모듈 프리팹 루트. 문 목록과 첫 방 시작 자리를 들고 있다.
	// 몬스터 자리는 기존 던전 슬롯(DungeonSpawnSlot)을 그대로 쓴다 — TilemapGrid 가 수집한다.
	public sealed class FieldRoom : MonoBehaviour
	{
		[Tooltip("이 방에 미리 배치된 문 (면마다 최대 1개)")]
		[SerializeField] private FieldRoomDoor[] _doors;

		[Tooltip("필드 첫 방에서 히어로가 서는 자리")]
		[SerializeField] private Transform _entry;

		public FieldRoomDoor[] Doors
		{
			get { return _doors; }
		}

		public Vector3 EntryPosition
		{
			get { return (_entry != null) ? _entry.position : transform.position; }
		}

		public FieldRoomDoor GetDoor(FieldRoomSide side)
		{
			for (int i = 0; i < _doors.Length; i++)
			{
				if (_doors[i] != null && _doors[i].Side == side)
				{
					return _doors[i];
				}
			}

			return null;
		}

		public void CloseAllDoors()
		{
			for (int i = 0; i < _doors.Length; i++)
			{
				if (_doors[i] != null)
				{
					_doors[i].SetOpen(false);
				}
			}
		}
	}
}
