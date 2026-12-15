using System;
using UnityEngine;

namespace ProjectOne.Field
{
	// 방 이동 조작감 값 모음 (월드진행 설계 7.1·8장) — 방 이동에 관한 시간·거리는 전부 여기서 바꾼다.
	//
	// 플레이 중에는 Hierarchy 의 FieldDirector 인스펙터(Move Tuning)에서 바로 바꿔 볼 수 있다.
	// 거기서 바꾼 값은 저장되지 않으므로, 정한 값은 아래 기본값에 옮겨 적는다.
	[Serializable]
	public sealed class FieldMoveTuning
	{
		// 문 쪽으로 이만큼(초) 계속 밀면 넘어간다
		[SerializeField] private float _doorPushSeconds = 0.3f;

		// 문 정면에서 이 각도(도) 안으로 밀어야 문 쪽으로 미는 것으로 친다
		[SerializeField] private float _doorPushAngle = 40f;

		// 히어로 몸과 문 사이가 이 거리(월드) 안이면 문에 닿은 것으로 친다
		[SerializeField] private float _doorTouchGap = 0.2f;

		// 화면 전환 시간(초) — 절반은 어두워지고 절반은 밝아진다
		[SerializeField] private float _fadeSeconds = 0.2f;

		// 히어로 몸 중심에서 화살표까지 거리(월드)
		[SerializeField] private float _arrowDistance = 1.5f;

		// 화살표를 누른 채 이만큼(UI 픽셀) 끌면 조이스틱으로 바뀐다
		[SerializeField] private float _arrowDragPixels = 24f;

		// 공략을 마친 뒤 화살표를 크게 띄우는 시간(초)
		[SerializeField] private float _arrowBigSeconds = 5f;

		public float DoorPushSeconds
		{
			get { return _doorPushSeconds; }
		}

		public float DoorPushAngle
		{
			get { return _doorPushAngle; }
		}

		public float DoorTouchGap
		{
			get { return _doorTouchGap; }
		}

		public float FadeSeconds
		{
			get { return _fadeSeconds; }
		}

		public float ArrowDistance
		{
			get { return _arrowDistance; }
		}

		public float ArrowDragPixels
		{
			get { return _arrowDragPixels; }
		}

		public float ArrowBigSeconds
		{
			get { return _arrowBigSeconds; }
		}
	}
}
