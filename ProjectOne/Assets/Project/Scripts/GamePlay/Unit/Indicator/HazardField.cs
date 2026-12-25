using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using EDT;
using ProjectOne.Skill;

namespace ProjectOne.Unit
{
	// 한동안 남아 주기마다 효과를 거는 장판 (월드진행 설계 5.5) — 예고 뒤 한 번 터지는 BossTelegraphField 와 짝이다.
	//
	// 같은 스킬의 장판이 겹쳐 있어도 한 번에 한 번만 건다 — 웅덩이가 겹친 자리가 갑자기 치명적이 되지 않게.
	// 시전자가 죽거나 풀로 돌아가면 함께 사라진다.
	// 씬에 하나만 두고 처음 쓸 때 만든다. 씬이 바뀌면 함께 사라진다.
	public sealed class HazardField : MonoBehaviour
	{
		private sealed class Zone
		{
			public GameObject root;
			public MeshRenderer fill;
			public MeshRenderer edge;

			public UnitBase caster;
			public EDT.Skill skillId;
			public SkillEffect effectId;
			public Vector2 center;
			public float radius;
			public float endTime;
			public Color color;
		}

		private const string SortingLayer = "Shadow";	// BossTelegraphField 와 같은 층 — 예고 장판이 위에 보인다
		private const int SortingOrder = -2;
		private const int Segments = 40;
		private const float EdgeWidth = 0.06f;			// 반지름 1 기준
		private const float TickInterval = 0.5f;
		private const float FadeTime = 0.5f;
		private const float FillAlpha = 0.45f;
		private const float EdgeAlpha = 0.85f;

		private static HazardField _instance;

		private readonly List<Zone> _active = new List<Zone>(8);
		private readonly Stack<Zone> _free = new Stack<Zone>(8);
		private readonly List<EDT.Skill> _appliedSkills = new List<EDT.Skill>(4);
		private readonly List<UnitBase> _hitBuffer = new List<UnitBase>(1);
		private Mesh _fillMesh;
		private Mesh _edgeMesh;
		private Material _material;
		private MaterialPropertyBlock _mpb;
		private float _nextTick;

		private static readonly int ColorId = Shader.PropertyToID("_Color");

		// 장판 하나를 남긴다. maxPerCaster 를 넘으면 같은 시전자 · 같은 스킬의 가장 오래된 장판이 사라진다.
		public static void Spawn(UnitBase caster, EDT.Skill skillId, SkillEffect effectId, Vector2 center, float radius, float lifetime, int maxPerCaster, Color color)
		{
			if (_instance == null)
			{
				GameObject go = new GameObject(nameof(HazardField));
				_instance = go.AddComponent<HazardField>();
			}

			_instance.spawn(caster, skillId, effectId, center, radius, lifetime, maxPerCaster, color);
		}

		private void Awake()
		{
			_fillMesh = IndicatorMeshBuilder.BuildRing(0f, 1f, Segments);
			_edgeMesh = IndicatorMeshBuilder.BuildRing(1f - EdgeWidth, 1f, Segments);
			_material = new Material(Shader.Find("Sprites/Default"));
			_mpb = new MaterialPropertyBlock();
		}

		private void OnDestroy()
		{
			Destroy(_fillMesh);
			Destroy(_edgeMesh);
			Destroy(_material);
			if (_instance == this)
			{
				_instance = null;
			}
		}

		private void spawn(UnitBase caster, EDT.Skill skillId, SkillEffect effectId, Vector2 center, float radius, float lifetime, int maxPerCaster, Color color)
		{
			removeOverflow(caster, skillId, maxPerCaster);

			Zone zone = (_free.Count > 0) ? _free.Pop() : createZone();
			zone.caster = caster;
			zone.skillId = skillId;
			zone.effectId = effectId;
			zone.center = center;
			zone.radius = radius;
			zone.endTime = Time.time + lifetime;
			zone.color = color;
			zone.root.transform.position = center;
			zone.root.transform.localScale = new Vector3(radius, radius, 1f);
			setAlpha(zone, 1f);
			zone.root.SetActive(true);
			_active.Add(zone);
		}

		// 목록은 깔린 순서다 — 앞에서부터 센다.
		private void removeOverflow(UnitBase caster, EDT.Skill skillId, int maxPerCaster)
		{
			int count = 0;
			int oldest = -1;
			for (int i = 0; i < _active.Count; i++)
			{
				if (_active[i].caster != caster || _active[i].skillId != skillId)
				{
					continue;
				}

				count++;
				if (oldest < 0)
				{
					oldest = i;
				}
			}

			if (count >= maxPerCaster)
			{
				release(oldest);
			}
		}

		private void Update()
		{
			if (_active.Count == 0)
			{
				return;
			}

			float now = Time.time;
			for (int i = _active.Count - 1; i >= 0; i--)
			{
				Zone zone = _active[i];
				float remaining = zone.endTime - now;
				if (remaining <= 0f || zone.caster == null || zone.caster.IsDead == true || zone.caster.isActiveAndEnabled == false)
				{
					release(i);
					continue;
				}

				if (remaining < FadeTime)
				{
					setAlpha(zone, remaining / FadeTime);
				}
			}

			if (now >= _nextTick)
			{
				_nextTick = now + TickInterval;
				applyAll();
			}
		}

		private void applyAll()
		{
			if (UnitManager.HasInstance == false)
			{
				return;
			}

			// 효과를 거는 도중 유닛이 죽어 목록이 바뀔 수 있어 뒤에서부터 본다.
			IReadOnlyList<UnitBase> units = UnitManager.Instance.All;
			for (int i = units.Count - 1; i >= 0; i--)
			{
				if (i < units.Count && units[i] != null)
				{
					applyTo(units[i]);
				}
			}
		}

		private void applyTo(UnitBase unit)
		{
			_appliedSkills.Clear();
			for (int i = _active.Count - 1; i >= 0; i--)
			{
				Zone zone = _active[i];
				if (unit.IsDead == true || TargetResolver.IsEnemy(zone.caster.Faction, unit.Faction) == false || _appliedSkills.Contains(zone.skillId) == true)
				{
					continue;
				}

				// 가장자리를 살짝 밟은 것은 봐준다 — 몸 중심이 들어와야 맞는다.
				if ((unit.HitCenter - zone.center).sqrMagnitude > zone.radius * zone.radius)
				{
					continue;
				}

				_appliedSkills.Add(zone.skillId);
				_hitBuffer.Clear();
				_hitBuffer.Add(unit);
				SkillEffectApplier.Apply(zone.effectId, zone.caster, zone.skillId, _hitBuffer, 0);
				_hitBuffer.Clear();
			}
		}

		private void release(int index)
		{
			Zone zone = _active[index];
			_active.RemoveAt(index);
			zone.caster = null;
			zone.root.SetActive(false);
			_free.Push(zone);
		}

		private Zone createZone()
		{
			Zone zone = new Zone();
			zone.root = new GameObject("Hazard");
			zone.root.transform.SetParent(this.transform, false);
			zone.fill = createRenderer(zone.root.transform, _fillMesh, SortingOrder);
			zone.edge = createRenderer(zone.root.transform, _edgeMesh, SortingOrder + 1);
			return zone;
		}

		private MeshRenderer createRenderer(Transform parent, Mesh mesh, int order)
		{
			GameObject go = new GameObject("Mesh");
			go.transform.SetParent(parent, false);
			go.AddComponent<MeshFilter>().sharedMesh = mesh;
			MeshRenderer mr = go.AddComponent<MeshRenderer>();
			mr.sharedMaterial = _material;
			mr.sortingLayerName = SortingLayer;
			mr.sortingOrder = order;
			mr.shadowCastingMode = ShadowCastingMode.Off;
			mr.receiveShadows = false;
			mr.lightProbeUsage = LightProbeUsage.Off;
			mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
			return mr;
		}

		private void setAlpha(Zone zone, float alpha)
		{
			Color color = zone.color;
			color.a = FillAlpha * alpha;
			_mpb.SetColor(ColorId, color);
			zone.fill.SetPropertyBlock(_mpb);
			color.a = EdgeAlpha * alpha;
			_mpb.SetColor(ColorId, color);
			zone.edge.SetPropertyBlock(_mpb);
		}
	}
}
