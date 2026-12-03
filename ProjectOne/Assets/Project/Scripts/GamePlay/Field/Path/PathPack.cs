using UnityEngine;

namespace ProjectOne.Field
{
	// 길 위에 미리 배치된 무리 자리 (월드진행 설계 3.6).
	//
	// 무엇이 나올지는 FieldDirector 가 정한다(지역의 일반·정예 스폰 그룹). 히어로가 가까워지면 한 번만 꺼낸다 —
	// 조각이 켜질 때 바로 꺼내면 앞 조각의 무리가 벽 너머에서 히어로를 쫓아온다.
	public sealed class PathPack : MonoBehaviour
	{
		[Tooltip("무리를 흩뿌리는 반경")]
		[SerializeField] private float _radius = 1.6f;

		[Tooltip("항상 정예 무리 (정예 습격 조각)")]
		[SerializeField] private bool _forceElite;

		private bool _spawned;

		public float Radius
		{
			get { return _radius; }
		}

		public bool ForceElite
		{
			get { return _forceElite; }
		}

		public bool Spawned
		{
			get { return _spawned; }
		}

		public Vector2 Position
		{
			get { return transform.position; }
		}

		public void ResetState()
		{
			_spawned = false;
		}

		public void MarkSpawned()
		{
			_spawned = true;
		}

		public Vector3 RandomPosition()
		{
			Vector2 offset = Random.insideUnitCircle * _radius;
			return transform.position + new Vector3(offset.x, offset.y, 0f);
		}

		private void OnDrawGizmos()
		{
			Gizmos.color = (_forceElite == true) ? new Color(1f, 0.5f, 0f) : Color.red;
			Gizmos.DrawWireSphere(transform.position, _radius);
		}
	}
}
