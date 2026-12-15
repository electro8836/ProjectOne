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
		Open,		// 이웃 방이 열렸거나 클리어됐다 — 유저가 문 쪽으로 밀면 넘어간다
		Locked		// 이웃 방이 잠겼거나 조우 중이다
	}

	// 방 한 변 가운데의 문 (설계 7.1).
	//
	// 통로 없는 문 : 문 자리도 벽 셀이라 자동전투·돌진·대시·밀려남은 벽처럼 막힌다.
	//                 유저가 문에 닿은 채 문 쪽으로 밀 때만 FieldDirector 가 다음 방으로 넘긴다.
	// 통로 있는 문 : 문 밖으로 튀어나온 통로(TilemapGrid 의 gate 셀)가 있다. 몬스터·자동 이동은 들어갈 수 없고,
	//                 유저가 밀어 들어가면 끝까지 걸어가 다음 방으로 넘어간다.
	//                 통로 끝의 포탈이 켜져 있으면 열린 문, 꺼져 있으면 잠긴 문이다.
	// 트랜스폼은 벽 안쪽 면, 변 가운데에 둔다.
	public sealed class FieldDoor : MonoBehaviour
	{
		// 다른 방에서 이 문으로 들어올 때 서는 자리 — 문에서 방 안쪽으로 이만큼
		private const float ArrivalDepth = 2.2f;

		// 잠긴 포탈 — 어둡게, 느리게 일렁인다
		private static readonly Color PortalLockedTint = new Color(0.3f, 0.3f, 0.36f, 0.75f);
		private const float PortalLockedSpeed = 0.25f;

		[SerializeField] private FieldDoorSide _side;

		[Tooltip("문 폭(월드) — 변을 따라")]
		[SerializeField] private float _width = 2.56f;

		[Tooltip("문 밖으로 튀어나온 통로 길이(셀) — 0 이면 통로 없음")]
		[SerializeField] private int _corridorCells;

		[SerializeField] private GameObject _openVisual;
		[SerializeField] private GameObject _lockedVisual;

		[Tooltip("통로 끝 포탈 — 열리면 밝게, 잠기면 어둡고 느리게 일렁인다")]
		[SerializeField] private ParticleSystem _portal;

		private FieldDoorState _state = FieldDoorState.Hidden;
		private bool _stateApplied;
		private ParticleSystem.Particle[] _portalParticles;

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

		public bool HasCorridor
		{
			get { return _corridorCells > 0; }
		}

		// 통로 길이(월드)
		public float CorridorLength
		{
			get { return _corridorCells * FieldRoom.CellSize; }
		}

		public Vector2 ArrivalPosition
		{
			get { return Position + Inward * ArrivalDepth; }
		}

		public void SetState(FieldDoorState state)
		{
			// 처치 때마다 다시 불린다 — 같은 상태면 건너뛴다.
			if (_stateApplied == true && _state == state)
			{
				return;
			}

			_stateApplied = true;
			_state = state;
			if (_openVisual != null)
			{
				_openVisual.SetActive(state == FieldDoorState.Open);
			}

			if (_lockedVisual != null)
			{
				_lockedVisual.SetActive(state == FieldDoorState.Locked);
			}

			if (_portal != null)
			{
				applyPortal(state);
			}
		}

		private void applyPortal(FieldDoorState state)
		{
			bool shown = state != FieldDoorState.Hidden;
			_portal.gameObject.SetActive(shown);
			if (shown == false)
			{
				return;
			}

			bool open = state == FieldDoorState.Open;
			Color tint = open == true ? Color.white : PortalLockedTint;
			ParticleSystem.MainModule main = _portal.main;
			main.simulationSpeed = open == true ? 1f : PortalLockedSpeed;
			main.startColor = tint;

			// 이미 떠 있는 장에도 바로 반영한다 — startColor 는 다음 장부터라서.
			// SetParticles 는 버퍼에 못 담은 파티클을 지우므로 버퍼는 최대 개수만큼 잡는다.
			if (_portalParticles == null)
			{
				_portalParticles = new ParticleSystem.Particle[main.maxParticles];
			}

			int count = _portal.GetParticles(_portalParticles);
			for (int i = 0; i < count; i++)
			{
				_portalParticles[i].startColor = tint;
			}

			_portal.SetParticles(_portalParticles, count);
			if (_portal.isPlaying == false)
			{
				_portal.Play();
			}
		}

		// 문 앞 depth 안, 문 폭 안에 있는가 — pos 는 유닛 몸 중심
		public bool IsTouching(Vector2 pos, float depth)
		{
			Vector2 dir = Inward;
			Vector2 lateral = new Vector2(dir.y, -dir.x);
			Vector2 delta = pos - Position;
			return Vector2.Dot(delta, dir) <= depth && Mathf.Abs(Vector2.Dot(delta, lateral)) <= _width * 0.5f;
		}

		// 문선을 넘어 통로 안에 있는가 — outward 는 문선에서 바깥쪽으로 간 거리
		public bool InCorridor(Vector2 pos, out float outward)
		{
			Vector2 dir = Inward;
			Vector2 lateral = new Vector2(dir.y, -dir.x);
			Vector2 delta = pos - Position;
			outward = -Vector2.Dot(delta, dir);
			return HasCorridor == true && outward > 0f && Mathf.Abs(Vector2.Dot(delta, lateral)) <= _width * 0.5f;
		}

		// 방 안쪽을 향하는 단위 벡터
		public Vector2 Inward
		{
			get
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
		}

		private void OnDrawGizmos()
		{
			Gizmos.color = Color.cyan;
			Vector2 lateral = new Vector2(Inward.y, -Inward.x);
			Gizmos.DrawLine(Position - lateral * (_width * 0.5f), Position + lateral * (_width * 0.5f));
		}
	}
}
