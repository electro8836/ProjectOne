using System.Collections.Generic;
using UnityEngine;
using EDT;
using ProjectOne.Skill;

namespace ProjectOne.Unit
{
	// 보스 패턴의 예고 장판 (월드진행 설계 6.5).
	//
	// 시전자에 붙는 SkillIndicator 와 달리 월드 좌표에 못 박힌다 — 한 패턴이 여러 개를 흩뿌리고(저주 장판 비),
	// 보스가 움직여도 자리에 남는다. 예고 시간 동안 안쪽 채움이 자라고, 다 차면 그 순간 범위 안의 적에게 효과를 건다.
	// 씬에 하나만 두고 처음 쓸 때 만든다. 씬이 바뀌면 함께 사라진다.
	public sealed class BossTelegraphField : MonoBehaviour
	{
		public enum Shape
		{
			Circle,		// size1 = 반지름
			Sector,		// size1 = 반지름, size2 = 각도 — 중심에서 angle 방향
			Rect,		// size1 = 길이, size2 = 폭 — 중심에서 angle 방향으로 뻗는다
			Ring,		// size1 = 바깥 반지름, size2 = 안전한 안쪽 원의 반지름(초록으로 보인다)
		}

		private sealed class Telegraph
		{
			public Transform area;
			public Transform fill;
			public MeshFilter areaFilter;
			public MeshFilter fillFilter;
			public MeshRenderer fillRenderer;
			public MeshFilter safeFilter;	// 고리 장판을 처음 깔 때만 만든다
			public bool active;

			public UnitBase caster;
			public EDT.Skill skillId;
			public SkillEffect effectId;
			public Shape shape;
			public Vector2 center;
			public Vector2 dir;
			public float size1;
			public float size2;
			public float startTime;
			public float duration;
		}

		private const int Segments = 40;

		private static readonly Color AreaColor = new Color(1f, 0.25f, 0.2f, 0.35f);
		private static readonly Color FillColor = new Color(1f, 0.3f, 0.2f, 0.7f);

		private static readonly Color SafeColor = new Color(0.25f, 1f, 0.4f, 0.4f);
		private static readonly int ColorId = Shader.PropertyToID("_Color");

		private static BossTelegraphField _instance;

		private readonly List<Telegraph> _telegraphs = new List<Telegraph>(16);
		private readonly List<UnitBase> _hitBuffer = new List<UnitBase>(4);
		private Material _areaMaterial;
		private Material _fillMaterial;
		private Material _safeMaterial;
		private MaterialPropertyBlock _mpb;
		private int _activeCount;

		// 장판 하나를 깐다 — duration 뒤에 범위 안의 적에게 effectId 를 건다(시전자가 죽었으면 걸지 않는다).
		public static void Spawn(UnitBase caster, EDT.Skill skillId, SkillEffect effectId, Shape shape, Vector2 center, Vector2 dir, float size1, float size2, float duration)
		{
			if (caster == null)
			{
				return;
			}

			getInstance().spawn(caster, skillId, effectId, shape, center, dir, size1, size2, duration);
		}

		// 시전자의 남은 장판을 효과 없이 걷는다 — 보스가 죽거나 판이 다시 시작될 때.
		public static void CancelAll(UnitBase caster)
		{
			if (_instance == null)
			{
				return;
			}

			_instance.cancel(caster);
		}

		// 범위 판정 — 유닛 반지름만큼 너그럽게 본다(Scanner 와 같은 기준).
		public static bool Contains(Shape shape, Vector2 center, Vector2 dir, float size1, float size2, Vector2 point, float unitRadius)
		{
			Vector2 delta = point - center;
			if (shape == Shape.Circle)
			{
				float reach = size1 + unitRadius;
				return delta.sqrMagnitude <= reach * reach;
			}

			// 고리 — 몸 중심이 안쪽 원에 들어와 있으면 안전하다.
			if (shape == Shape.Ring)
			{
				float reach = size1 + unitRadius;
				return delta.sqrMagnitude > size2 * size2 && delta.sqrMagnitude <= reach * reach;
			}

			if (shape == Shape.Sector)
			{
				float reach = size1 + unitRadius;
				if (delta.sqrMagnitude > reach * reach)
				{
					return false;
				}

				if (delta.sqrMagnitude < 1e-6f)
				{
					return true;
				}

				return Vector2.Angle(dir, delta) <= size2 * 0.5f;
			}

			// 직사각형 — dir 축으로 0 ~ 길이, 수직축으로 ±폭/2
			float along = Vector2.Dot(delta, dir);
			Vector2 normal = new Vector2(-dir.y, dir.x);
			float side = Vector2.Dot(delta, normal);
			return along >= -unitRadius && along <= size1 + unitRadius && Mathf.Abs(side) <= size2 * 0.5f + unitRadius;
		}

		private static BossTelegraphField getInstance()
		{
			if (_instance == null)
			{
				GameObject go = new GameObject(nameof(BossTelegraphField));
				_instance = go.AddComponent<BossTelegraphField>();
			}

			return _instance;
		}

		private void Awake()
		{
			_areaMaterial = new Material(Shader.Find("Sprites/Default"));
			_areaMaterial.color = AreaColor;
			_fillMaterial = new Material(Shader.Find("Sprites/Default"));
			_fillMaterial.color = FillColor;
			_mpb = new MaterialPropertyBlock();
		}

		private void OnDestroy()
		{
			for (int i = 0; i < _telegraphs.Count; i++)
			{
				releaseMeshes(_telegraphs[i]);
			}

			if (_areaMaterial != null)
			{
				Destroy(_areaMaterial);
			}

			if (_fillMaterial != null)
			{
				Destroy(_fillMaterial);
			}

			if (_safeMaterial != null)
			{
				Destroy(_safeMaterial);
			}

			if (_instance == this)
			{
				_instance = null;
			}
		}

		private void spawn(UnitBase caster, EDT.Skill skillId, SkillEffect effectId, Shape shape, Vector2 center, Vector2 dir, float size1, float size2, float duration)
		{
			Telegraph t = rent();
			t.caster = caster;
			t.skillId = skillId;
			t.effectId = effectId;
			t.shape = shape;
			t.center = center;
			t.dir = (dir.sqrMagnitude > 1e-6f) ? dir.normalized : Vector2.right;
			t.size1 = size1;
			t.size2 = size2;
			t.startTime = Time.time;
			t.duration = Mathf.Max(0f, duration);

			releaseMeshes(t);
			t.areaFilter.sharedMesh = buildMesh(shape, size1, size2);
			t.fillFilter.sharedMesh = buildMesh(shape, size1, size2);

			float angle = Mathf.Atan2(t.dir.y, t.dir.x) * Mathf.Rad2Deg;
			t.area.SetPositionAndRotation(center, Quaternion.Euler(0f, 0f, angle));
			t.fill.SetPositionAndRotation(center, Quaternion.Euler(0f, 0f, angle));
			if (shape == Shape.Ring)
			{
				showSafe(t);
			}

			setFill(t, 0f);
			t.area.gameObject.SetActive(true);
			t.fill.gameObject.SetActive(true);
			t.active = true;
			_activeCount++;
		}

		private void cancel(UnitBase caster)
		{
			for (int i = 0; i < _telegraphs.Count; i++)
			{
				Telegraph t = _telegraphs[i];
				if (t.active == true && t.caster == caster)
				{
					hide(t);
				}
			}
		}

		private void Update()
		{
			if (_activeCount == 0)
			{
				return;
			}

			float now = Time.time;
			for (int i = 0; i < _telegraphs.Count; i++)
			{
				Telegraph t = _telegraphs[i];
				if (t.active == false)
				{
					continue;
				}

				// 시전자가 사라졌으면 효과 없이 걷는다 — 쓰러진 보스의 장판이 뒤늦게 터지지 않게(풀로 돌아간 유닛 포함).
				if (t.caster == null || t.caster.IsDead == true || t.caster.isActiveAndEnabled == false)
				{
					hide(t);
					continue;
				}

				float ratio = (t.duration > 0f) ? Mathf.Clamp01((now - t.startTime) / t.duration) : 1f;
				setFill(t, ratio);
				if (ratio < 1f)
				{
					continue;
				}

				detonate(t);
				hide(t);
			}
		}

		// 채움을 키운다. 고리는 안쪽이 비어 있어 크기 대신 짙기로 차오른다.
		private void setFill(Telegraph t, float ratio)
		{
			if (t.shape != Shape.Ring)
			{
				t.fill.localScale = (t.shape == Shape.Rect) ? new Vector3(ratio, 1f, 1f) : new Vector3(ratio, ratio, 1f);
				return;
			}

			Color color = FillColor;
			color.a *= ratio;
			_mpb.SetColor(ColorId, color);
			t.fill.localScale = Vector3.one;
			t.fillRenderer.SetPropertyBlock(_mpb);
		}

		private void showSafe(Telegraph t)
		{
			if (t.safeFilter == null)
			{
				if (_safeMaterial == null)
				{
					_safeMaterial = new Material(Shader.Find("Sprites/Default"));
					_safeMaterial.color = SafeColor;
				}

				createChild("TelegraphSafe", _safeMaterial, 1, out t.safeFilter);
			}

			t.safeFilter.sharedMesh = buildMesh(Shape.Circle, t.size2, 0f);
			t.safeFilter.transform.position = t.center;
			t.safeFilter.gameObject.SetActive(true);
		}

		// 다 찼다 — 지금 범위 안에 있는 시전자의 적에게 효과를 건다.
		private void detonate(Telegraph t)
		{
			if (UnitManager.HasInstance == false || t.effectId == SkillEffect.None)
			{
				return;
			}

			_hitBuffer.Clear();
			IReadOnlyList<UnitBase> units = UnitManager.Instance.All;
			for (int i = 0; i < units.Count; i++)
			{
				UnitBase u = units[i];
				if (u == null || u.IsDead == true || u == t.caster)
				{
					continue;
				}

				if (TargetResolver.IsEnemy(t.caster.Faction, u.Faction) == false)
				{
					continue;
				}

				if (Contains(t.shape, t.center, t.dir, t.size1, t.size2, u.HitCenter, u.Radius) == true)
				{
					_hitBuffer.Add(u);
				}
			}

			if (_hitBuffer.Count > 0)
			{
				SkillEffectApplier.Apply(t.effectId, t.caster, t.skillId, _hitBuffer, 0);
			}

			_hitBuffer.Clear();
		}

		private void hide(Telegraph t)
		{
			t.active = false;
			t.caster = null;
			t.area.gameObject.SetActive(false);
			t.fill.gameObject.SetActive(false);
			if (t.shape == Shape.Ring)
			{
				t.safeFilter.gameObject.SetActive(false);
				t.fillRenderer.SetPropertyBlock(null);
			}

			releaseMeshes(t);
			_activeCount--;
		}

		private Telegraph rent()
		{
			for (int i = 0; i < _telegraphs.Count; i++)
			{
				if (_telegraphs[i].active == false)
				{
					return _telegraphs[i];
				}
			}

			Telegraph t = new Telegraph();
			t.area = createChild("TelegraphArea", _areaMaterial, 0, out t.areaFilter);
			t.fill = createChild("TelegraphFill", _fillMaterial, 1, out t.fillFilter);
			t.fillRenderer = t.fill.GetComponent<MeshRenderer>();
			_telegraphs.Add(t);
			return t;
		}

		private Transform createChild(string name, Material material, int order, out MeshFilter filter)
		{
			MeshRenderer mr = IndicatorMeshBuilder.CreateRenderer(name, this.transform, material, order);
			filter = mr.GetComponent<MeshFilter>();
			mr.gameObject.SetActive(false);
			return mr.transform;
		}

		private static Mesh buildMesh(Shape shape, float size1, float size2)
		{
			if (shape == Shape.Circle)
			{
				return IndicatorMeshBuilder.Get(SkillScanTypes.Circle).Build(size1, 0f, Segments, 0f);
			}

			if (shape == Shape.Sector)
			{
				return IndicatorMeshBuilder.Get(SkillScanTypes.Sector).Build(size1, size2, Segments, 0f);
			}

			if (shape == Shape.Ring)
			{
				return IndicatorMeshBuilder.BuildRing(size2, size1, Segments);
			}

			return IndicatorMeshBuilder.Get(SkillScanTypes.Line).Build(size1, size2, Segments, 0f);
		}

		private static void releaseMeshes(Telegraph t)
		{
			if (t.areaFilter != null && t.areaFilter.sharedMesh != null)
			{
				Destroy(t.areaFilter.sharedMesh);
				t.areaFilter.sharedMesh = null;
			}

			if (t.fillFilter != null && t.fillFilter.sharedMesh != null)
			{
				Destroy(t.fillFilter.sharedMesh);
				t.fillFilter.sharedMesh = null;
			}

			if (t.safeFilter != null && t.safeFilter.sharedMesh != null)
			{
				Destroy(t.safeFilter.sharedMesh);
				t.safeFilter.sharedMesh = null;
			}
		}
	}
}
