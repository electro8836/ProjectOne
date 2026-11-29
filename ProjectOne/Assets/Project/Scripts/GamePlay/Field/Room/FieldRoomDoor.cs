using UnityEngine;

namespace ProjectOne.Field
{
	// 방 모듈에 미리 배치된 문 하나 (월드진행 설계 3.2).
	//
	// 문은 벽 위에 그린 그림일 뿐 통행 판정이 없다 — 벽 타일은 문 자리도 막혀 있다.
	// 열린 문 앞 원(_enterRadius) 안으로 히어로가 들어오면 FieldDirector 가 다음 방으로 넘긴다.
	public sealed class FieldRoomDoor : MonoBehaviour
	{
		[Tooltip("이 문이 붙은 면")]
		[SerializeField] private FieldRoomSide _side;

		[Tooltip("닫힘 그림 (쇠창살)")]
		[SerializeField] private GameObject _closedVisual;

		[Tooltip("열림 그림")]
		[SerializeField] private GameObject _openVisual;

		[Tooltip("이 문으로 들어온 히어로가 서는 자리 (방 안쪽)")]
		[SerializeField] private Transform _arrival;

		[Tooltip("보상 표시가 뜨는 자리")]
		[SerializeField] private Transform _marker;

		[Tooltip("열린 문으로 들어가는 판정 반경 — 히어로는 벽 충돌로 문 중심에서 1.5 안팎에서 멈추므로 그보다 커야 한다")]
		[SerializeField] private float _enterRadius = 1.6f;

		private bool _isOpen;

		public FieldRoomSide Side
		{
			get { return _side; }
		}

		public bool IsOpen
		{
			get { return _isOpen; }
		}

		public Vector3 ArrivalPosition
		{
			get { return (_arrival != null) ? _arrival.position : transform.position; }
		}

		public Vector3 MarkerPosition
		{
			get { return (_marker != null) ? _marker.position : transform.position; }
		}

		public void SetOpen(bool open)
		{
			_isOpen = open;
			if (_closedVisual != null)
			{
				_closedVisual.SetActive(open == false);
			}

			if (_openVisual != null)
			{
				_openVisual.SetActive(open);
			}
		}

		public bool Contains(Vector2 pos)
		{
			Vector2 delta = pos - (Vector2)transform.position;
			return delta.sqrMagnitude <= _enterRadius * _enterRadius;
		}

		private void OnDrawGizmos()
		{
			Gizmos.color = Color.cyan;
			Gizmos.DrawWireSphere(transform.position, _enterRadius);
		}
	}
}
