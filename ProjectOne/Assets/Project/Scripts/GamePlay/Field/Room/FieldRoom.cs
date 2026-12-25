using UnityEngine;
using EDT;
using ProjectOne.Map;

namespace ProjectOne.Field
{
	// 격자 방 프리펩 루트 (월드진행 설계 3.3).
	//
	// 방마다 크기가 다르다(SizeCells × SizeCells 칸). 그리드 원점(셀 0,0의 왼쪽 아래)이 트랜스폼 위치다.
	// 네 변 가운데에 문(FieldDoor)이 있고, 어느 문을 보일지는 방 데이터의 문 비트가 정한다.
	// 몬스터는 스폰 지점에서 나온다(설계 9장).
	//
	// 방은 지역에 들어갈 때 한 번 놓고 옮기지 않는다 — 트랜스폼을 움직이면 타일 셀 충돌 캐시가 어긋난다.
	public sealed class FieldRoom : MonoBehaviour
	{
		public const float CellSize = 0.64f;

		[SerializeField] private TilemapGrid _grid;

		[Tooltip("방 한 변의 칸 수")]
		[SerializeField] private int _sizeCells = 24;

		[SerializeField] private FieldDoor[] _doors;
		[SerializeField] private Transform[] _spawnPoints;

		private Table_FieldRoom.Row _data;

		public TilemapGrid Grid
		{
			get { return _grid; }
		}

		public int SizeCells
		{
			get { return _sizeCells; }
		}

		public float WorldSize
		{
			get { return _sizeCells * CellSize; }
		}

		public FieldDoor[] Doors
		{
			get { return _doors; }
		}

		public Transform[] SpawnPoints
		{
			get { return _spawnPoints; }
		}

		public Table_FieldRoom.Row Data
		{
			get { return _data; }
		}

		public Vector2 WorldMin
		{
			get { return transform.position; }
		}

		public Vector2 WorldMax
		{
			get { return WorldMin + new Vector2(WorldSize, WorldSize); }
		}

		public Vector2 Center
		{
			get { return WorldMin + new Vector2(WorldSize * 0.5f, WorldSize * 0.5f); }
		}

		// 배치 — 셀 캐시 등록(MapManager.AddGrid)은 호출자가 이 뒤에 한다.
		public void Place(Table_FieldRoom.Row data, Vector3 origin)
		{
			_data = data;
			transform.position = origin;
			gameObject.name = "Room_" + data.ID;
		}

		public FieldDoor GetDoor(int bit)
		{
			for (int i = 0; i < _doors.Length; i++)
			{
				if (_doors[i] != null && _doors[i].Bit == bit)
				{
					return _doors[i];
				}
			}

			return null;
		}

		public bool Contains(Vector2 pos)
		{
			Vector2 min = WorldMin;
			Vector2 max = WorldMax;
			return pos.x >= min.x && pos.x < max.x && pos.y >= min.y && pos.y < max.y;
		}
	}
}
