using UnityEngine;

namespace ProjectOne.Field
{
	// 방의 변 — 값은 FieldRoom.Doors 비트와 같다 (월드진행 설계 10.2)
	public enum FieldDoorSide
	{
		North = 1,
		East = 2,
		South = 4,
		West = 8
	}

	public enum FieldDoorState
	{
		Hidden,		// 그 방향에 문이 없다
		Open,		// 이웃 방이 열렸거나 클리어됐다 — 문 구역에서 이동 버튼이 뜬다
		Locked		// 이웃 방이 잠겼거나 조우 중이다
	}

	// 방 한 변 가운데의 문 (설계 7.1).
	//
	// 방끼리는 걸어서 넘어가지 않는다 — 벽은 막혀 있고, 문 앞 구역에 서면 이동 버튼이 뜬다.
	// 트랜스폼은 벽 안쪽 면, 변 가운데에 둔다.
	public sealed class FieldDoor : MonoBehaviour
	{
		// 다른 방에서 이 문으로 들어올 때 서는 자리 — 문에서 방 안쪽으로 이만큼
		private const float ArrivalDepth = 2.2f;

		[SerializeField] private FieldDoorSide _side;

		[Tooltip("문 구역 크기(월드) — x 는 변을 따라, y 는 방 안쪽으로")]
		[SerializeField] private Vector2 _zoneSize = new Vector2(2.56f, 1.6f);

		[SerializeField] private GameObject _openVisual;
		[SerializeField] private GameObject _lockedVisual;

		private FieldDoorState _state = FieldDoorState.Hidden;

		public FieldDoorSide Side
		{
			get { return _side; }
		}

		public int Bit
		{
			get { return (int)_side; }
		}

		public FieldDoorState State
		{
			get { return _state; }
		}

		public Vector2 Position
		{
			get { return transform.position; }
		}

		public Vector2 ArrivalPosition
		{
			get { return Position + inward() * ArrivalDepth; }
		}

		public void SetState(FieldDoorState state)
		{
			_state = state;
			if (_openVisual != null)
			{
				_openVisual.SetActive(state == FieldDoorState.Open);
			}

			if (_lockedVisual != null)
			{
				_lockedVisual.SetActive(state == FieldDoorState.Locked);
			}
		}

		// 히어로가 문 구역 안에 있는가 — 숨은 문은 늘 false
		public bool ZoneContains(Vector2 pos)
		{
			if (_state == FieldDoorState.Hidden)
			{
				return false;
			}

			Vector2 dir = inward();
			Vector2 lateral = new Vector2(dir.y, -dir.x);
			Vector2 delta = pos - Position;
			float depth = Vector2.Dot(delta, dir);
			return depth >= -0.1f && depth <= _zoneSize.y && Mathf.Abs(Vector2.Dot(delta, lateral)) <= _zoneSize.x * 0.5f;
		}

		// 방 안쪽을 향하는 단위 벡터
		private Vector2 inward()
		{
			if (_side == FieldDoorSide.North)
			{
				return Vector2.down;
			}

			if (_side == FieldDoorSide.South)
			{
				return Vector2.up;
			}

			if (_side == FieldDoorSide.East)
			{
				return Vector2.left;
			}

			return Vector2.right;
		}

		private void OnDrawGizmos()
		{
			Gizmos.color = Color.cyan;
			Vector2 dir = inward();
			Vector2 lateral = new Vector2(dir.y, -dir.x);
			Vector2 center = Position + dir * (_zoneSize.y * 0.5f);
			Vector3 size = new Vector3(Mathf.Abs(lateral.x) * _zoneSize.x + Mathf.Abs(dir.x) * _zoneSize.y, Mathf.Abs(lateral.y) * _zoneSize.x + Mathf.Abs(dir.y) * _zoneSize.y, 0f);
			Gizmos.DrawWireCube(center, size);
		}
	}
}
