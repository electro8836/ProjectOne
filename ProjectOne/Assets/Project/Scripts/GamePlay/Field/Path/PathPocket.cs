using UnityEngine;

namespace ProjectOne.Field
{
	// 샛길 끝 · 이벤트 조각의 목적물 — 보물상자 / 축복의 제단 / 정예 무리 (월드진행 설계 3.4·3.5).
	//
	// 상자·제단은 히어로가 _useRadius 안에 들어서면 한 번 쓰인다. 정예 무리는 _packRadius 안에 들어서면 꺼낸다.
	// 자동 이동은 큰길만 따라가므로 샛길 끝에는 직접 와야 한다.
	public sealed class PathPocket : MonoBehaviour
	{
		[Tooltip("Random 이면 켤 때 셋 중 하나로 정한다 (샛길). 이벤트 조각은 종류를 고정한다")]
		[SerializeField] private PathPocketKind _kind = PathPocketKind.Random;

		[SerializeField] private GameObject _chestVisual;
		[SerializeField] private GameObject _altarVisual;

		[Tooltip("상자·제단을 쓰는 거리")]
		[SerializeField] private float _useRadius = 1.2f;

		[Tooltip("정예 무리를 꺼내는 거리")]
		[SerializeField] private float _packRadius = 5f;

		private PathPocketKind _resolved;
		private bool _used;

		public PathPocketKind Kind
		{
			get { return _resolved; }
		}

		public bool Used
		{
			get { return _used; }
		}

		public Vector2 Position
		{
			get { return transform.position; }
		}

		// 켤 때마다 종류를 다시 정하고 그림을 맞춘다.
		public void ResetState()
		{
			_used = false;
			_resolved = _kind;
			if (_resolved == PathPocketKind.Random)
			{
				_resolved = (PathPocketKind)Random.Range((int)PathPocketKind.Chest, (int)PathPocketKind.ElitePack + 1);
			}

			refreshVisual();
		}

		public void MarkUsed()
		{
			_used = true;
			refreshVisual();
		}

		public bool IsInRange(Vector2 pos)
		{
			float radius = (_resolved == PathPocketKind.ElitePack) ? _packRadius : _useRadius;
			return (pos - Position).sqrMagnitude <= radius * radius;
		}

		private void refreshVisual()
		{
			if (_chestVisual != null)
			{
				_chestVisual.SetActive(_resolved == PathPocketKind.Chest && _used == false);
			}

			if (_altarVisual != null)
			{
				_altarVisual.SetActive(_resolved == PathPocketKind.Altar && _used == false);
			}
		}

		private void OnDrawGizmos()
		{
			Gizmos.color = Color.green;
			Gizmos.DrawWireSphere(transform.position, _useRadius);
		}
	}
}
