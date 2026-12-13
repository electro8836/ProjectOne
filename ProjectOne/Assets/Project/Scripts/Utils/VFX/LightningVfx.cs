using System.Collections.Generic;
using UnityEngine;
using ProjectOne.Unit;

namespace ProjectOne.Utils
{
	// 번개 줄기 연출 — 한 점에서 대상까지 꺾인 줄을 긋고 짧게 사라진다 (스킬성장 설계 3.5 뇌전 지팡이).
	//
	// 도착점은 그릴 때의 대상 위치를 읽는다 — 메아리처럼 늦게 긋는 줄도 움직인 대상에게 닿는다.
	// 사라지는 동안만 Update 가 돈다. 다 쓴 줄은 숨겨 두었다가 다시 쓴다.
	public sealed class LightningVfx : MonoSingleton<LightningVfx>
	{
		private const string SORTING_LAYER = "Effect";
		private const int SORTING_ORDER = 50;
		private const float LIFE = 0.2f;
		private const float STRIKE_INTERVAL = 0.05f;	// 꺾인 모양을 다시 뽑는 간격
		private const float OUTER_WIDTH = 0.125f;		// 4픽셀
		private const float CORE_WIDTH = 0.0625f;		// 2픽셀
		private const float SEGMENT = 0.25f;			// 한 마디 길이
		private const float JITTER = 0.16f;				// 마디가 옆으로 튀는 최대 폭
		private const int MAX_POINTS = 24;

		// 동시에 긋는 줄기 상한 — 개수를 늘리는 공용 스킬이 겹치면 수백 줄이 된다. 넘치면 그림만 생략하고 피해는 그대로 들어간다.
		private const int MAX_ACTIVE = 60;

		public static readonly Color DEFAULT_COLOR = new Color(1f, 0.78f, 0.16f, 1f);
		private static readonly Color CORE_COLOR = new Color(1f, 1f, 0.88f, 1f);

		private sealed class Bolt
		{
			public GameObject root;
			public LineRenderer outer;
			public LineRenderer core;
			public Vector2 start;
			public Vector2 end;
			public UnitBase target;
			public float time;
			public float nextStrike;
		}

		private readonly List<Bolt> _active = new List<Bolt>(8);
		private readonly Stack<Bolt> _idle = new Stack<Bolt>(8);
		private readonly Vector3[] _points = new Vector3[MAX_POINTS];
		private Material _material;

		// delay 초 뒤에 긋는다. color 는 바깥 줄의 색이다.
		public void Play(Vector2 start, UnitBase target, float delay, Color color)
		{
			if (target == null || _active.Count >= MAX_ACTIVE)
			{
				return;
			}

			Bolt bolt = rent();
			bolt.start = start;
			bolt.end = target.HitCenter;
			bolt.target = target;
			bolt.outer.startColor = color;
			bolt.outer.endColor = color;
			bolt.time = (delay > 0f) ? -delay : 0f;
			bolt.nextStrike = 0f;
			bolt.root.SetActive(false);
			_active.Add(bolt);
			if (bolt.time >= 0f)
			{
				show(bolt);
			}
		}

		private void Update()
		{
			float dt = Time.deltaTime;
			for (int i = _active.Count - 1; i >= 0; i--)
			{
				Bolt bolt = _active[i];
				bolt.time += dt;
				if (bolt.time < 0f)
				{
					continue;
				}

				if (bolt.time >= LIFE)
				{
					bolt.root.SetActive(false);
					bolt.target = null;
					_active.RemoveAt(i);
					_idle.Push(bolt);
					continue;
				}

				show(bolt);
			}
		}

		protected override void OnDestroy()
		{
			if (_material != null)
			{
				Destroy(_material);
			}

			base.OnDestroy();
		}

		private void show(Bolt bolt)
		{
			if (bolt.target != null && bolt.target.IsDead == false)
			{
				bolt.end = bolt.target.HitCenter;
			}

			if (bolt.time >= bolt.nextStrike)
			{
				bolt.nextStrike = bolt.time + STRIKE_INTERVAL;
				strike(bolt);
			}

			float fade = 1f - bolt.time / LIFE;
			bolt.outer.widthMultiplier = OUTER_WIDTH * (0.4f + 0.6f * fade);
			bolt.core.widthMultiplier = CORE_WIDTH * (0.4f + 0.6f * fade);
			if (bolt.root.activeSelf == false)
			{
				bolt.root.SetActive(true);
			}
		}

		// 시작점과 끝점은 고정하고 사이 마디만 옆으로 튀게 한다.
		private void strike(Bolt bolt)
		{
			Vector2 delta = bolt.end - bolt.start;
			float length = delta.magnitude;
			int count = Mathf.Clamp(Mathf.CeilToInt(length / SEGMENT) + 1, 2, MAX_POINTS);
			Vector2 side = (length > 1e-4f) ? new Vector2(-delta.y, delta.x) / length : Vector2.zero;
			for (int i = 0; i < count; i++)
			{
				float t = (float)i / (count - 1);
				Vector2 point = bolt.start + delta * t;
				if (i > 0 && i < count - 1)
				{
					point += side * Random.Range(-JITTER, JITTER);
				}

				_points[i] = new Vector3(point.x, point.y, 0f);
			}

			bolt.outer.positionCount = count;
			bolt.outer.SetPositions(_points);
			bolt.core.positionCount = count;
			bolt.core.SetPositions(_points);
		}

		private Bolt rent()
		{
			if (_idle.Count > 0)
			{
				return _idle.Pop();
			}

			if (_material == null)
			{
				_material = new Material(Shader.Find("Sprites/Default"));
			}

			Bolt bolt = new Bolt();
			bolt.root = new GameObject("Lightning");
			bolt.root.transform.SetParent(transform, false);
			bolt.outer = createLayer(bolt.root.transform, "Outer", DEFAULT_COLOR, SORTING_ORDER);
			bolt.core = createLayer(bolt.root.transform, "Core", CORE_COLOR, SORTING_ORDER + 1);
			return bolt;
		}

		private LineRenderer createLayer(Transform parent, string layerName, Color color, int order)
		{
			GameObject go = new GameObject(layerName);
			go.transform.SetParent(parent, false);
			LineRenderer line = go.AddComponent<LineRenderer>();
			line.sharedMaterial = _material;
			line.useWorldSpace = true;
			line.startColor = color;
			line.endColor = color;
			line.sortingLayerName = SORTING_LAYER;
			line.sortingOrder = order;
			return line;
		}
	}
}
