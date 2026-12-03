using UnityEngine;
using EDT;

namespace ProjectOne.Field
{
	// 길 조각 한 변의 입구·출구 자리 (월드진행 설계 3.2).
	//
	// 조각은 네 변 가운데에 같은 폭의 구멍을 미리 뚫어 둔다. 쓰지 않는 구멍은 막힘(_seal, MapBlocker)으로 닫는다.
	// 트랜스폼은 변 위, 구멍 가운데에 둔다 — 이웃 조각의 맞은편 소켓과 같은 월드 좌표가 된다.
	public sealed class PathSocket : MonoBehaviour
	{
		// 판정선 — 변에서 이만큼 안쪽 선을 넘으면 그 출구로 나간 것으로 본다 (갈림길 선택).
		private const float ThresholdDepth = 1.2f;

		// 자동 이동이 출구 앞에서 멈추지 않고 밀고 나가는 거리
		private const float ApproachDepth = 1.6f;

		[Tooltip("이 소켓이 붙은 변")]
		[SerializeField] private PathSide _side;

		[Tooltip("구멍 폭(월드) — 판정선의 가로 범위")]
		[SerializeField] private float _width = 2.56f;

		[Tooltip("구멍을 닫는 막힘 (MapBlocker + 그림). 켜져 있으면 닫힘")]
		[SerializeField] private GameObject _seal;

		[Tooltip("갈림길 큰길 표지판")]
		[SerializeField] private GameObject _mainSign;

		[Tooltip("갈림길 이벤트 표지판")]
		[SerializeField] private GameObject _eventSign;

		public PathSide Side
		{
			get { return _side; }
		}

		public bool IsSealed
		{
			get { return _seal != null && _seal.activeSelf == true; }
		}

		public Vector2 Position
		{
			get { return transform.position; }
		}

		// 조각 안쪽, 구멍 바로 앞 — 자동 이동의 목표이자 이웃 조각 몬스터의 플로우필드 목표
		public Vector2 InnerPosition
		{
			get { return Position - outward() * ApproachDepth; }
		}

		// 조각 밖으로 한 걸음 — 이 자리까지 걸어가면 다음 조각에 들어선다
		public Vector2 OuterPosition
		{
			get { return Position + outward() * ApproachDepth; }
		}

		public void SetSealed(bool sealedOn)
		{
			if (_seal != null)
			{
				_seal.SetActive(sealedOn);
			}
		}

		public void SetSign(bool main, bool evt)
		{
			if (_mainSign != null)
			{
				_mainSign.SetActive(main);
			}

			if (_eventSign != null)
			{
				_eventSign.SetActive(evt);
			}
		}

		// 히어로가 판정선을 넘어 구멍 쪽에 있는가
		public bool IsCrossing(Vector2 pos)
		{
			Vector2 dir = outward();
			Vector2 delta = pos - Position;
			float depth = Vector2.Dot(delta, dir);
			if (depth < -ThresholdDepth)
			{
				return false;
			}

			Vector2 lateral = new Vector2(dir.y, -dir.x);
			return Mathf.Abs(Vector2.Dot(delta, lateral)) <= _width * 0.5f + 0.3f;
		}

		private Vector2 outward()
		{
			Vector2Int offset = PathSides.ToOffset(_side);
			return new Vector2(offset.x, offset.y);
		}

		private void OnDrawGizmos()
		{
			Gizmos.color = Color.yellow;
			Vector2 dir = outward();
			Vector2 lateral = new Vector2(dir.y, -dir.x) * (_width * 0.5f);
			Vector2 line = Position - dir * ThresholdDepth;
			Gizmos.DrawLine(line - lateral, line + lateral);
		}
	}
}
