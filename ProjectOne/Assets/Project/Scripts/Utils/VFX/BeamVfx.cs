using System.Collections.Generic;
using UnityEngine;

namespace ProjectOne.Utils
{
	// 광선 연출 — 시작점에서 끝점까지 곧게 그리고 짧게 사라진다 (스킬성장 설계 3.4).
	//
	// 길이·굵기가 공격마다(거대화·관통 모듈) 달라서 고정 프리팹 대신 늘인 스프라이트 두 겹(바깥 빛 + 안쪽 심)으로 그린다.
	// 사라지는 동안만 Update 가 돈다. 다 쓴 줄은 숨겨 두었다가 다시 쓴다.
	public sealed class BeamVfx : MonoSingleton<BeamVfx>
	{
		private const string SORTING_LAYER = "Effect";
		private const int SORTING_ORDER = 50;
		private const float LIFE = 0.15f;
		private const float CORE_RATIO = 0.4f;		// 안쪽 심 굵기 / 바깥 빛 굵기

		private static readonly Color OUTER_COLOR = new Color(0.35f, 0.85f, 1f, 0.7f);
		private static readonly Color CORE_COLOR = new Color(1f, 1f, 1f, 1f);

		private sealed class Line
		{
			public Transform root;
			public SpriteRenderer outer;
			public SpriteRenderer core;
			public float width;
			public float time;
		}

		private readonly List<Line> _active = new List<Line>(8);
		private readonly Stack<Line> _idle = new Stack<Line>(8);
		private Sprite _sprite;
		private Material _material;

		public void Play(Vector2 start, Vector2 end, float width, float z)
		{
			Play(start, end, width, z, 0f);
		}

		// delay 초 뒤에 그린다 — 공용 스킬 연사·메아리가 같은 줄을 늦게 다시 긋는다.
		public void Play(Vector2 start, Vector2 end, float width, float z, float delay)
		{
			Vector2 delta = end - start;
			float length = delta.magnitude;
			if (length < 1e-4f)
			{
				return;
			}

			Line line = rent();
			line.width = width;
			line.time = (delay > 0f) ? -delay : 0f;
			line.root.position = new Vector3(start.x, start.y, z);
			line.root.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
			line.root.localScale = new Vector3(length, 1f, 1f);
			apply(line, 0f);
			line.root.gameObject.SetActive(line.time >= 0f);
			_active.Add(line);
		}

		private void Update()
		{
			float dt = Time.deltaTime;
			for (int i = _active.Count - 1; i >= 0; i--)
			{
				Line line = _active[i];
				line.time += dt;
				if (line.time < 0f)
				{
					continue;
				}

				if (line.root.gameObject.activeSelf == false)
				{
					line.root.gameObject.SetActive(true);
				}

				if (line.time >= LIFE)
				{
					line.root.gameObject.SetActive(false);
					_active.RemoveAt(i);
					_idle.Push(line);
					continue;
				}

				apply(line, line.time / LIFE);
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

		// t 0 → 1 동안 가늘어지며 투명해진다.
		private void apply(Line line, float t)
		{
			float fade = 1f - t;
			float w = line.width * (0.5f + 0.5f * fade);
			line.outer.transform.localScale = new Vector3(1f, w, 1f);
			line.core.transform.localScale = new Vector3(1f, w * CORE_RATIO, 1f);

			Color outer = OUTER_COLOR;
			outer.a *= fade;
			line.outer.color = outer;

			Color core = CORE_COLOR;
			core.a *= fade;
			line.core.color = core;
		}

		private Line rent()
		{
			if (_idle.Count > 0)
			{
				return _idle.Pop();
			}

			ensureAssets();

			Line line = new Line();
			GameObject root = new GameObject("Beam");
			root.transform.SetParent(transform, false);
			line.root = root.transform;
			line.outer = createLayer(root.transform, "Outer", SORTING_ORDER);
			line.core = createLayer(root.transform, "Core", SORTING_ORDER + 1);
			return line;
		}

		private SpriteRenderer createLayer(Transform parent, string name, int order)
		{
			GameObject go = new GameObject(name);
			go.transform.SetParent(parent, false);
			SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
			renderer.sprite = _sprite;
			renderer.sharedMaterial = _material;
			renderer.sortingLayerName = SORTING_LAYER;
			renderer.sortingOrder = order;
			return renderer;
		}

		// 가로 1 · 세로 1 크기, 왼쪽 가운데 기준점의 흰 스프라이트 — 루트 x 스케일이 길이, 자식 y 스케일이 굵기다.
		private void ensureAssets()
		{
			if (_sprite != null)
			{
				return;
			}

			Texture2D tex = Texture2D.whiteTexture;
			_sprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0f, 0.5f), tex.width);
			_material = new Material(Shader.Find("Sprites/Default"));
		}
	}
}
