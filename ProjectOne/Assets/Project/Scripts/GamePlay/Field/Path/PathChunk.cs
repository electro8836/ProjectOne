using UnityEngine;
using EDT;
using ProjectOne.Map;

namespace ProjectOne.Field
{
	// 길 조각 프리펩 루트 (월드진행 설계 3.2).
	//
	// 크기는 모든 조각이 같다(SizeCells × SizeCells 칸). 그리드 원점(셀 0,0의 왼쪽 아래)이 트랜스폼 위치이고,
	// 네 변 가운데에 소켓이 있다. 다음 조각의 위치는 칸 좌표 하나로 정해진다 — 좌표 × WorldSize.
	//
	// 조각은 풀에서 꺼내 위치만 옮겨 재사용한다. 켤 때마다 ResetState 로 막힘·표지판·무리·샛길을 처음 상태로 되돌린다.
	public sealed class PathChunk : MonoBehaviour
	{
		public const int SizeCells = 24;
		public const float CellSize = 0.64f;
		public const float WorldSize = SizeCells * CellSize;

		[SerializeField] private PathChunkKind _kind;
		[SerializeField] private TilemapGrid _grid;
		[SerializeField] private PathSocket[] _sockets;
		[SerializeField] private PathPack[] _packs;
		[SerializeField] private PathPocket[] _pockets;

		[Tooltip("관문 조각의 입구 — 여기에 들어서면 관문 보스 아레나로 간다")]
		[SerializeField] private Transform _gate;

		[Tooltip("관문 입구 판정 반경")]
		[SerializeField] private float _gateRadius = 1.4f;

		// ── 런타임 ────────────────────────────────────────────────────

		private string _address;
		private Vector2Int _coord;
		private PathSide _entry = PathSide.None;
		private PathSide _mainExit = PathSide.None;
		private PathSide _eventExit = PathSide.None;
		private PathSide _takenExit = PathSide.None;

		public PathChunkKind Kind
		{
			get { return _kind; }
		}

		public TilemapGrid Grid
		{
			get { return _grid; }
		}

		public PathPack[] Packs
		{
			get { return _packs; }
		}

		public PathPocket[] Pockets
		{
			get { return _pockets; }
		}

		public string Address
		{
			get { return _address; }
		}

		public Vector2Int Coord
		{
			get { return _coord; }
		}

		public PathSide Entry
		{
			get { return _entry; }
		}

		// 자동 이동이 가는 출구 (큰길)
		public PathSide MainExit
		{
			get { return _mainExit; }
		}

		// 갈림길의 이벤트 출구. 갈림길이 아니면 None
		public PathSide EventExit
		{
			get { return _eventExit; }
		}

		// 실제로 다음 조각이 붙은 출구. 아직이면 None
		public PathSide TakenExit
		{
			get { return _takenExit; }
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

		public bool HasGate
		{
			get { return _gate != null; }
		}

		public void SetAddress(string address)
		{
			_address = address;
		}

		// 배치 + 상태 초기화. 셀 캐시 등록(MapManager.AddGrid)은 호출자가 이 뒤에 한다 — 위치가 정해진 뒤여야 한다.
		public void Place(Vector2Int coord, PathSide entry, PathSide mainExit, PathSide eventExit)
		{
			_coord = coord;
			_entry = entry;
			_mainExit = mainExit;
			_eventExit = eventExit;
			_takenExit = PathSide.None;

			transform.position = new Vector3(coord.x * WorldSize, coord.y * WorldSize, 0f);

			// 입구와 출구만 열고 나머지는 닫는다.
			for (int i = 0; i < _sockets.Length; i++)
			{
				PathSide side = _sockets[i].Side;
				bool open = side == entry || side == mainExit || side == eventExit;
				_sockets[i].SetSealed(open == false);

				bool fork = _eventExit != PathSide.None;
				_sockets[i].SetSign(fork == true && side == mainExit, fork == true && side == eventExit);
			}

			for (int i = 0; i < _packs.Length; i++)
			{
				_packs[i].ResetState();
			}

			for (int i = 0; i < _pockets.Length; i++)
			{
				_pockets[i].ResetState();
			}
		}

		// 다음 조각이 붙은 출구를 기록하고, 갈림길이면 반대쪽 출구를 닫는다 (설계 3.4).
		public void TakeExit(PathSide side)
		{
			_takenExit = side;
			for (int i = 0; i < _sockets.Length; i++)
			{
				PathSocket socket = _sockets[i];
				if (socket.Side == _mainExit || socket.Side == _eventExit)
				{
					if (socket.Side != side)
					{
						socket.SetSealed(true);
					}

					socket.SetSign(false, false);
				}
			}

			refreshBlockers();
		}

		// 뒤쪽 조각이 지워지면 이 조각의 입구를 막는다 — 그 이상은 되돌아갈 수 없다 (설계 3.2).
		public void SealEntry()
		{
			PathSocket socket = GetSocket(_entry);
			if (socket == null || socket.IsSealed == true)
			{
				return;
			}

			socket.SetSealed(true);
			refreshBlockers();
		}

		public PathSocket GetSocket(PathSide side)
		{
			for (int i = 0; i < _sockets.Length; i++)
			{
				if (_sockets[i] != null && _sockets[i].Side == side)
				{
					return _sockets[i];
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

		public bool IsAtGate(Vector2 pos)
		{
			if (_gate == null)
			{
				return false;
			}

			return (pos - (Vector2)_gate.position).sqrMagnitude <= _gateRadius * _gateRadius;
		}

		public Vector2 GatePosition
		{
			get { return (_gate != null) ? (Vector2)_gate.position : Center; }
		}

		private void refreshBlockers()
		{
			if (_grid != null)
			{
				_grid.RefreshBlockers();
			}
		}
	}
}
