using UnityEngine;
using ProjectOne.Combat;

namespace ProjectOne.Unit
{
	// 정면 방패 — 앞쪽 호 안에서 들어온 피해를 줄인다 (월드진행 설계 5.5 왕성의 방패병 · 근위대장). 몬스터 프리펩에 붙인다.
	// 막는 방향은 바닥의 푸른 회색 호로 보인다. 몸이 바라보는 쪽을 천천히 따라 돌기 때문에 옆이나 뒤로 돌아가면 온전한 피해가 들어간다.
	// 지속 피해는 막지 않는다(SkillEffectApplier 가 거른다).
	public sealed class DirectionalGuard : MonoBehaviour
	{
		private const float GuardAngle = 140f;
		private const float ArcThickness = 0.14f;		// 반지름 1 기준
		private const int Segments = 24;
		private const int SortingOrder = 2;				// 예고 장판 위에 보인다

		private static readonly Color ArcColor = new Color(0.55f, 0.72f, 0.95f, 0.85f);

		// 모든 방패가 같은 메시 · 머티리얼을 쓴다 — 크기만 트랜스폼으로 다르다.
		private static Mesh _sharedMesh;
		private static Material _sharedMaterial;

		[Tooltip("정면에서 받는 피해 감소 비율")]
		[SerializeField]
		private float _reduction = 0.6f;

		[Tooltip("바닥에 보이는 호의 반지름")]
		[SerializeField]
		private float _arcRadius = 0.7f;

		[Tooltip("바라보는 쪽을 따라 도는 속도(도/초)")]
		[SerializeField]
		private float _turnSpeed = 60f;

		[Tooltip("늘 방패를 든다 — 끄면 기술(ShieldStance)이 들 때만 막는다")]
		[SerializeField]
		private bool _alwaysRaised = true;

		private UnitBase _owner;
		private MeshRenderer _arc;
		private float _angle;
		private bool _raised;
		private bool _locked;
		private bool _snapFacing;

		private void Awake()
		{
			_owner = GetComponent<UnitBase>();
			if (_sharedMesh == null)
			{
				_sharedMesh = IndicatorMeshBuilder.BuildArc(1f - ArcThickness, 1f, GuardAngle, Segments);
			}

			if (_sharedMaterial == null)
			{
				_sharedMaterial = new Material(Shader.Find("Sprites/Default"));
				_sharedMaterial.color = ArcColor;
			}

			_arc = IndicatorMeshBuilder.CreateRenderer("GuardArc", transform, _sharedMaterial, SortingOrder);
			_arc.GetComponent<MeshFilter>().sharedMesh = _sharedMesh;
			_arc.transform.localScale = new Vector3(_arcRadius, _arcRadius, 1f);
			_arc.gameObject.SetActive(false);
		}

		// 풀에서 나올 때마다 처음 상태로 — 방향은 타겟이 처음 잡힌 순간 타겟 쪽으로 바로 맞춘다.
		private void OnEnable()
		{
			_raised = false;
			_locked = false;
			if (_alwaysRaised == true)
			{
				raise(false);
				_snapFacing = true;
			}
		}

		private void OnDisable()
		{
			Lower();
		}

		// 지금 바라보는 쪽으로 방패를 들고 그 방향에 고정한다 (근위대장의 방패 태세).
		public void RaiseLocked()
		{
			raise(true);
		}

		public void Lower()
		{
			_raised = false;
			_arc.gameObject.SetActive(false);
		}

		// 공격자가 정면 호 안에 있으면 줄어든 피해를 돌려준다.
		public int Reduce(int damage, Vector2 attackerPos)
		{
			if (_raised == false || damage <= 0)
			{
				return damage;
			}

			Vector2 delta = attackerPos - _owner.HitCenter;
			float attackAngle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
			if (Mathf.Abs(Mathf.DeltaAngle(_angle, attackAngle)) > GuardAngle * 0.5f)
			{
				return damage;
			}

			return Mathf.Max(DamageCalculator.MIN_DAMAGE, Mathf.RoundToInt(damage * (1f - _reduction)));
		}

		private void raise(bool locked)
		{
			_raised = true;
			_locked = locked;
			setAngle(getFacingAngle());
			_arc.transform.localPosition = _owner.ColliderOffset;
			_arc.gameObject.SetActive(true);
		}

		private void Update()
		{
			if (_raised == false)
			{
				return;
			}

			if (_owner.IsDead == true)
			{
				Lower();
				return;
			}

			if (_locked == true)
			{
				return;
			}

			if (_snapFacing == true)
			{
				snapToTarget();
				return;
			}

			float target = getFacingAngle();

			if (Mathf.Approximately(Mathf.DeltaAngle(_angle, target), 0f) == false)
			{
				setAngle(Mathf.MoveTowardsAngle(_angle, target, _turnSpeed * Time.deltaTime));
			}
		}

		// 스폰 직후에는 타겟이 없어 바라보는 쪽이 이전 생의 방향이다 — 타겟이 잡힐 때까지 기다렸다가 한 번에 맞춘다.
		private void snapToTarget()
		{
			UnitBase target = (_owner.Brain != null) ? _owner.Brain.Blackboard.Target : null;
			if (target == null)
			{
				return;
			}

			_snapFacing = false;
			Vector2 delta = target.HitCenter - _owner.HitCenter;
			setAngle(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
		}

		private float getFacingAngle()
		{
			Vector2 facing = (_owner.Mover != null) ? _owner.Mover.Facing : Vector2.right;
			return Mathf.Atan2(facing.y, facing.x) * Mathf.Rad2Deg;
		}

		private void setAngle(float angle)
		{
			_angle = angle;
			_arc.transform.localRotation = Quaternion.Euler(0f, 0f, angle);
		}
	}
}
