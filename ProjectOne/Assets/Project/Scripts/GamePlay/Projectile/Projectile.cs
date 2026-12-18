using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using ProjectOne.Utils;
using ProjectOne.Unit;
using ProjectOne.Skill;
using ProjectOne.Audio;
using ProjectOne.Map;

namespace ProjectOne.Projectile
{
	// 발사체 — 이동 방식은 같은 GameObject 의 궤적 컴포넌트(ITrajectory)에 위임한다(직선/유도/포물선).
	// 적에 적중하면 발동 스킬의 hitEffect 를 적용한다. 속도/수명/사거리는 프리팹(이 컴포넌트)이 소유한다.
	public class Projectile : MonoBehaviour, IPoolable
	{
		// 이동 파라미터는 프리팹이 소유 (발사 측이 아니라 발사체 종류가 결정)
		[SerializeField] private float _speed = 10f;
		[SerializeField] private float _lifeTime = 3f;
		[SerializeField] private float _maxDistance = 0f;   // 0이면 거리 제한 없음
		// 스프라이트가 향하는 기준축(도): +X=0, +Y(위쪽)=90. 이동 방향으로 회전할 때 이 값만큼 보정한다.
		[SerializeField] private float _spriteForwardAngle = 90f;
		// 튕김(유도 전용) — 적중 지점에서 다음 대상을 찾는 반경. 횟수는 테이블(Bounce), 거리는 발사체 종류마다 고정.
		[SerializeField] private float _bounceRange = 1f;

		// 소환 발사(소환 마검) — 시전자 손이 아니라 등 뒤 _summonBack 거리에 나타나 _summonDelay 동안 떠 있다가 날아간다. 0이면 쓰지 않는다.
		[SerializeField] private float _summonBack = 0f;
		[SerializeField] private float _summonDelay = 0f;
		// 박힘 — 마지막 적중 뒤 맞은 적에게 박힌 채 남아 있는 시간(초). 0이면 바로 사라진다.
		[SerializeField] private float _stickTime = 0f;

		// 소환 발사 — 여러 자루가 나타나는 간격(발사 방향 간격의 배수)과 한 자루씩 어긋나는 각(도)
		private const float SUMMON_SPREAD = 3f;
		private const float SUMMON_JITTER = 25f;

		// 박힌 자리 — 맞은 적 중심에서 날아온 쪽으로 물러난 거리
		private const float STICK_DEPTH = 0.2f;

		// 유도 발사체가 관통을 시작한 뒤 더 날아가는 거리 (사거리 배율을 곱한다)
		private const float HOMING_PIERCE_DISTANCE = 3f;

		// 직선 발사체의 튕김(공용 스킬 도탄) 탐색 반경 — 유도 발사체보다 멀리 날아가므로 넓게 본다.
		private const float DIRECT_BOUNCE_RANGE = 3f;

		private PoolBase<Projectile> _ownerPool;
		private ProjectileData _data;
		private Coroutine _lifeCoroutine;
		// 수명 만료와 충돌이 같은 프레임에 발생할 때 이중 반환 방지
		private bool _isReleased;
		private float _traveledDistance;
		// 적중 누적 수 — _data.pierce 를 넘어서면 소멸한다
		private int _hitCount;
		// 남은 튕김 수와 이미 맞힌 대상 — 같은 대상으로 되돌아가지 않게 한다
		private int _bounceLeft;
		private readonly List<UnitBase> _bouncedUnits = new List<UnitBase>(4);

		// 이동 방식 위임 — Awake 에서 GetComponent 로 캐시. 궤적별 전용 분기를 위해 Homing/Parabolic 캐스팅도 캐시.
		private ITrajectory _trajectory;
		private Trajectory_Homing _homing;
		private Trajectory_Parabolic _parabolic;

		// 적중 효과 적용용 재사용 버퍼 (할당 방지)
		private readonly List<UnitBase> _hitBuffer = new List<UnitBase>(1);

		// 프리팹 원래 크기 — 거대화 배율의 기준. 발사 속도는 튕김 재발사에 다시 쓴다.
		private Vector3 _baseScale;
		private Vector3 _activeScale;
		private float _launchSpeed;

		// 이번 발사의 수명·사거리 — 프리팹 값에 공용 스킬 장거리 배율을 곱한 것
		private float _activeLifeTime;
		private float _activeMaxDistance;

		// 공용 스킬 유도 · 분열 · 부메랑 상태
		private TrajectoryBase _trajectoryBase;
		private UnitBase _homingTarget;
		private float _homingTimer;
		private bool _hasSplit;
		private int _returnLeft;
		private bool _returning;
		private Vector2 _lastFacing;

		// 유도 발사체의 관통 — 첫 적중 뒤 직진하는 중인가, 그 전에 튕긴 적이 있는가
		private bool _homingPierce;
		private bool _hasBounced;

		// 소환 발사 대기 · 박힘 상태
		private Collider2D _collider;
		private float _summonTimer;
		private Vector3 _summonOffset;
		private bool _isStuck;
		private float _stickTimer;
		private UnitBase _stuckUnit;
		private Vector3 _stuckOffset;

		// 관통을 시작할 때 이미 겹쳐 있는 적 — 진입 이벤트가 다시 오지 않으므로 한 번 직접 찾는다.
		private static readonly List<Collider2D> _overlaps = new List<Collider2D>(16);

		// 분열 갈래가 서로 같은 적을 쫓지 않게 하는 임시 목록
		private static readonly List<UnitBase> _splitExclude = new List<UnitBase>(4);

		private void Awake()
		{
			_trajectory = GetComponent<ITrajectory>();
			if (_trajectory == null)
			{
				// 궤적 미부착 프리팹은 직진으로 폴백 — 프리팹에 명시적으로 궤적 컴포넌트를 부착해야 한다.
				Debug.LogError($"[Projectile] 궤적 컴포넌트(ITrajectory) 없음 — Direct 로 폴백: {name}");
				_trajectory = gameObject.AddComponent<Trajectory_Direct>();
			}

			_homing = _trajectory as Trajectory_Homing;
			_parabolic = _trajectory as Trajectory_Parabolic;
			_trajectoryBase = _trajectory as TrajectoryBase;
			_baseScale = transform.localScale;
			_collider = GetComponent<Collider2D>();
		}

		private void Update()
		{
			if (_trajectory == null)
			{
				return;
			}

			if (_isStuck == true)
			{
				tickStuck();
				return;
			}

			if (_summonTimer > 0f)
			{
				tickSummon();
				return;
			}

			// 부메랑 — 돌아오는 동안은 궤적 대신 시전자 쪽으로 직접 움직인다.
			if (_returning == true)
			{
				tickReturn();
				return;
			}

			steer(Time.deltaTime);

			Vector3 pos = transform.position;
			Vector2 facing;
			float step = _trajectory.Tick(Time.deltaTime, ref pos, out facing);
			transform.position = pos;
			_traveledDistance += step;

			// 발사체 차단 타일(벽)에 진입하면 소멸 — 직선/유도/포물선 모두 동일. 소멸 연출은 returnToPool 에서 출력.
			if (MapManager.HasInstance == true && MapManager.Instance.IsProjectileBlocked(pos) == true)
			{
				returnToPool("blocked");
				return;
			}

			// 이동 방향으로 머리를 향하게 — 스프라이트 기준축(_spriteForwardAngle)만큼 보정
			if (facing.sqrMagnitude > 1E-06f)
			{
				_lastFacing = facing;
				float angle = Mathf.Atan2(facing.y, facing.x) * Mathf.Rad2Deg - _spriteForwardAngle;
				transform.rotation = Quaternion.Euler(0f, 0f, angle);
			}

			// 궤적 종료(유도=타겟 소실 후 마지막 위치 / 포물선=타겟 지점 도달) — 그 지점에서 피격판정 후 소멸
			if (_trajectory.IsFinished == true)
			{
				applyHitOnFinish();
				returnToPool("finish");
				return;
			}

			if (_activeMaxDistance > 0f && _traveledDistance >= _activeMaxDistance)
			{
				returnToPool("maxdist");
			}
		}

		// 소환 발사 대기 — 시전자를 따라다니며 대상을 겨누고, 커지면서 나타난다. 이 동안은 판정하지 않는다.
		private void tickSummon()
		{
			_summonTimer -= Time.deltaTime;
			if (_data.caster != null)
			{
				transform.position = (Vector3)(Vector2)_data.caster.HitCenter + _summonOffset;
			}

			Vector2 dir = summonAim();
			float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - _spriteForwardAngle;
			transform.rotation = Quaternion.Euler(0f, 0f, angle);

			float grown = 1f - Mathf.Clamp01(_summonTimer / _summonDelay);
			transform.localScale = _activeScale * Mathf.Lerp(0.4f, 1f, grown);
			if (_summonTimer > 0f)
			{
				return;
			}

			// 떠 있는 동안 대상이 움직였으므로 지금 방향으로 다시 쏜다.
			ProjectileData launch = _data;
			launch.startPos = transform.position;
			launch.direction = new Vector3(dir.x, dir.y, 0f);
			_lastFacing = dir;
			_trajectory.OnLaunch(launch, _launchSpeed, _activeMaxDistance, _activeLifeTime);
			_collider.enabled = true;
		}

		// 소환된 자리에서 대상을 겨누는 방향. 대상이 없으면 발사 방향 그대로.
		private Vector2 summonAim()
		{
			if (_data.target != null && _data.target.IsDead == false)
			{
				Vector2 toTarget = _data.target.HitCenter - (Vector2)transform.position;
				if (toTarget.sqrMagnitude > 1E-06f)
				{
					return toTarget.normalized;
				}
			}

			return new Vector2(_data.direction.x, _data.direction.y);
		}

		// 박힘 — 맞은 적을 따라 움직인다. 적이 죽어 사라지면 그 자리에 남는다.
		private void beginStick(UnitBase unit)
		{
			_isStuck = true;
			_stickTimer = _stickTime;
			_stuckUnit = unit;
			_collider.enabled = false;
			if (_lifeCoroutine != null)
			{
				StopCoroutine(_lifeCoroutine);
				_lifeCoroutine = null;
			}

			Vector2 pos = unit.HitCenter - _lastFacing.normalized * STICK_DEPTH;
			transform.position = new Vector3(pos.x, pos.y, transform.position.z);
			_stuckOffset = transform.position - unit.transform.position;
		}

		private void tickStuck()
		{
			_stickTimer -= Time.deltaTime;
			if (_stickTimer <= 0f)
			{
				returnToPool("returned");
				return;
			}

			if (_stuckUnit != null && _stuckUnit.IsDead == false)
			{
				transform.position = _stuckUnit.transform.position + _stuckOffset;
				return;
			}

			_stuckUnit = null;
		}

		// 공용 스킬 유도 — 직선 발사체는 가까운 적 쪽으로 꺾고, 유도 발사체는 대상을 잃으면 다음 적으로 갈아탄다.
		// 대상 탐색은 HOMING_RESCAN_INTERVAL 마다 한 번만 한다.
		private void steer(float deltaTime)
		{
			if (_data.homing <= 0f || _data.caster == null || _parabolic != null || _homingPierce == true)
			{
				return;
			}

			_homingTimer -= deltaTime;
			Vector2 pos = transform.position;
			if (_homing != null)
			{
				UnitBase current = _homing.Target;
				bool lost = _homing.IsTargetLost == true || current == null || current.IsDead == true;
				if (lost == true && _homingTimer <= 0f)
				{
					_homingTimer = SkillConstants.HOMING_RESCAN_INTERVAL;
					UnitBase next = TargetResolver.FindNearestEnemy(_data.caster, pos, SkillConstants.HOMING_RANGE, _bouncedUnits);
					if (next != null)
					{
						_homing.Retarget(next, pos);
					}
				}

				return;
			}

			if (_trajectoryBase == null)
			{
				return;
			}

			bool invalid = _homingTarget == null || _homingTarget.IsDead == true || _homingTarget.IsTargetable == false;
			if (invalid == true || _homingTimer <= 0f)
			{
				_homingTimer = SkillConstants.HOMING_RESCAN_INTERVAL;
				_homingTarget = TargetResolver.FindNearestEnemy(_data.caster, pos, SkillConstants.HOMING_RANGE, _bouncedUnits);
			}

			if (_homingTarget != null)
			{
				_trajectoryBase.SteerTowards((Vector2)_homingTarget.HitCenter - pos, _data.homing * Mathf.Deg2Rad * deltaTime);
			}
		}

		// 부메랑 — 시전자에게 닿으면 사라진다. 돌아오는 길에 닿는 적은 한 번씩 다시 맞는다.
		private void tickReturn()
		{
			if (_data.caster == null || _data.caster.IsDead == true)
			{
				returnToPool("returned");
				return;
			}

			Vector2 pos = transform.position;
			Vector2 toCaster = (Vector2)_data.caster.HitCenter - pos;
			float dist = toCaster.magnitude;
			float step = _launchSpeed * Time.deltaTime;
			if (dist <= step || dist < 0.2f)
			{
				returnToPool("returned");
				return;
			}

			Vector2 dir = toCaster / dist;
			transform.position += new Vector3(dir.x, dir.y, 0f) * step;
			float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - _spriteForwardAngle;
			transform.rotation = Quaternion.Euler(0f, 0f, angle);
		}

		private void beginReturn()
		{
			_returnLeft--;
			_returning = true;
			_hitCount = 0;
			_homingPierce = false;
			_bouncedUnits.Clear();
			if (_lifeCoroutine != null)
			{
				StopCoroutine(_lifeCoroutine);
				_lifeCoroutine = null;
			}

			if (_activeLifeTime > 0f)
			{
				_lifeCoroutine = StartCoroutine(lifetimeRoutine());
			}
		}

		// 분열 — 첫 적중 지점에서 진행 방향 양쪽으로 작은 탄을 낸다. 갈래는 다시 갈라지지 않는다.
		// 유도 발사체는 방향 대신 맞은 적을 뺀 가까운 적을 하나씩 쫓는다 (없으면 그 갈래는 나가지 않는다).
		private void trySplit(UnitBase hitUnit)
		{
			if (_data.split <= 0 || _hasSplit == true || string.IsNullOrEmpty(_data.prefabPath) == true)
			{
				return;
			}

			_hasSplit = true;
			Vector2 forward = (_lastFacing.sqrMagnitude > 1E-06f) ? _lastFacing : new Vector2(_data.direction.x, _data.direction.y);
			Vector2 pos = transform.position;
			_splitExclude.Clear();
			_splitExclude.Add(hitUnit);

			for (int i = 0; i < _data.split; i++)
			{
				float angle = (_data.split == 1) ? 0f : -SkillConstants.SPLIT_ANGLE + i * (2f * SkillConstants.SPLIT_ANGLE / (_data.split - 1));
				Vector2 dir = Quaternion.Euler(0f, 0f, angle) * forward;

				ProjectileData child = _data;
				child.split = 0;
				child.returnCount = 0;
				child.bounce = 0;
				child.pierce = 0;
				child.followUp = true;
				child.ignoreUnit = hitUnit;
				child.damageScale = ((_data.damageScale > 0f) ? _data.damageScale : 1f) * SkillConstants.SPLIT_DAMAGE_RATE;
				child.sizeScale = ((_data.sizeScale > 0f) ? _data.sizeScale : 1f) * SkillConstants.SPLIT_SIZE_SCALE;
				child.startPos = transform.position;
				child.direction = new Vector3(dir.x, dir.y, 0f);

				if (_homing != null)
				{
					UnitBase next = TargetResolver.FindNearestEnemy(_data.caster, pos, SkillConstants.HOMING_RANGE, _splitExclude);
					if (next == null)
					{
						continue;
					}

					_splitExclude.Add(next);
					child.target = next;
				}

				ProjectileManager.Instance.Launch(_data.prefabPath, child);
			}

			_splitExclude.Clear();
		}

		// 궤적 종료 지점 피격판정. hitRadius>0 이면 그 위치 원형 범위에, 아니면 잠금된 타겟에 단일 적용.
		// - 포물선 착지: 타겟 생존 → 단일(또는 AoE)
		// - 유도 종료(타겟 소실): 타겟 사망/없음 → 단일 폴백 무효 → AoE(hitRadius>0)일 때만 적용
		private void applyHitOnFinish()
		{
			if (_data.caster == null)
			{
				return;
			}

			SkillEffectApplier.EnterProjectileHit();
			if (_data.hitRadius > 0f)
			{
				SkillEffectApplier.ApplyAtPosition(_data.hitEffect, _data.caster, _data.skillId, transform.position, _data.hitRadius, damageScale(), sizeScale());
			}
			else if (_data.target != null && _data.target.IsTargetable == true)
			{
				// 발사 시점에 잠근 대상이라 그 사이 무적이 됐을 수 있다 — 유도/포물선의 누수 지점이다.
				_hitBuffer.Clear();
				_hitBuffer.Add(_data.target);
				SkillEffectApplier.Apply(_data.hitEffect, _data.caster, _data.skillId, _hitBuffer, 0, damageScale: damageScale());
			}

			SkillEffectApplier.ExitProjectileHit();
		}

		private float damageScale()
		{
			return (_data.damageScale > 0f) ? _data.damageScale : 1f;
		}

		private float sizeScale()
		{
			return (_data.sizeScale > 0f) ? _data.sizeScale : 1f;
		}

		private void OnTriggerEnter2D(Collider2D other)
		{
			// 포물선은 비행 중 접촉 판정을 하지 않는다 — 타겟 지점 도달(IsFinished) 시에만 판정한다.
			if (_parabolic != null)
			{
				return;
			}

			UnitBase unit = other.GetComponentInParent<UnitBase>();
			if (unit != null)
			{
				// 유도 발사체는 비행 중 타겟만 판정 — 타겟 외 유닛은 통과, 타겟 소실 비행 중엔 모두 통과(AoE는 종료 시 처리)
				// 관통을 시작한 뒤에는 직선 발사체처럼 닿는 적을 모두 판정한다.
				if (_homing != null && _returning == false && _homingPierce == false)
				{
					if (_homing.IsTargetLost == true || unit != _homing.Target)
					{
						return;
					}
				}

				// 적이 아니면(아군/캐스터 자신/사망/무적) 무시하고 통과
				if (_data.caster == null || unit.IsTargetable == false || TargetResolver.IsEnemy(_data.caster.Faction, unit.Faction) == false)
				{
					return;
				}

				// 직선 발사체가 튕겨 나온 대상은 다시 맞히지 않는다 (돌아오는 부메랑도 같은 적은 한 번만)
				if ((_homing == null || _returning == true || _homingPierce == true) && _bouncedUnits.Contains(unit) == true)
				{
					return;
				}

				// 부메랑 — 돌아오는 길의 적중은 관통·튕김·분열 없이 후속 적중으로 맞히고 지나간다.
				if (_returning == true)
				{
					_bouncedUnits.Add(unit);
					applyHit(unit, true);
					return;
				}

				if (_homingPierce == true)
				{
					hitWhilePiercing(unit);
					return;
				}

				// 이미 한 번 튕긴 뒤의 적중은 후속 적중이다.
				bool followUp = _bouncedUnits.Count > 0;
				applyHit(unit, followUp);
				if (followUp == false)
				{
					trySplit(unit);
				}

				// 유도는 타겟만 맞힌다 — 튕김이 남았으면 가까운 다음 적으로 갈아타고, 없으면 관통하거나 소멸한다.
				if (_homing != null)
				{
					bounceOrRelease(unit);
					return;
				}

				// 직선 튕김 — 남았으면 가까운 다음 적 쪽으로 방향을 꺾는다. 관통 수는 쓰지 않는다.
				if (_bounceLeft > 0 && redirectToNext(unit) == true)
				{
					return;
				}

				// 관통 — pierce 만큼 더 뚫고 지나간다. 0이면 첫 적중에 소멸한다.
				_hitCount++;
				if (_hitCount > _data.pierce)
				{
					endByHit(unit);
				}

				return;
			}

			// 비유닛(다른 발사체/벽 등)은 통과 — 발사체끼리 충돌로 사라지지 않게 한다.
			// 발사체는 _lifeTime/_maxDistance 로 정리. (벽 차단이 필요하면 발사체 전용 레이어로 후속 처리)
		}

		// 적중 — 범위공격(hitRadius>0)이면 적중 위치 원형 범위에, 아니면 적중 대상 단일에 효과 적용
		// followUp: 튕겨서 맞힌 적중 — 평타 적중 통지(콤보·OnSwingHit)와 온히트를 다시 일으키지 않는다.
		private void applyHit(UnitBase unit, bool followUp)
		{
			int outerSwing = SkillEffectApplier.EnterSwing(_data.swingId);
			SkillEffectApplier.EnterProjectileHit();
			followUp = followUp || _data.followUp;
			if (followUp == true)
			{
				SkillEffectApplier.EnterFollowUpHit();
			}

			if (_data.hitRadius > 0f)
			{
				SkillEffectApplier.ApplyAtPosition(_data.hitEffect, _data.caster, _data.skillId, transform.position, _data.hitRadius, damageScale(), sizeScale());
			}
			else
			{
				_hitBuffer.Clear();
				_hitBuffer.Add(unit);
				SkillEffectApplier.Apply(_data.hitEffect, _data.caster, _data.skillId, _hitBuffer, 0, damageScale: damageScale());
			}

			if (followUp == true)
			{
				SkillEffectApplier.ExitFollowUpHit();
			}

			SkillEffectApplier.ExitProjectileHit();
			SkillEffectApplier.ExitSwing(outerSwing);
		}

		// 맞힌 대상 기준 _bounceRange 안의 가장 가까운 적으로 튕긴다. 대상이 없거나 횟수가 다 됐으면 관통하거나 소멸.
		// 다음 대상과 이미 겹쳐 있으면 충돌(진입) 이벤트가 오지 않으므로 그 자리에서 바로 적중시킨다.
		private void bounceOrRelease(UnitBase hitUnit)
		{
			UnitBase from = hitUnit;
			while (true)
			{
				_bouncedUnits.Add(from);
				UnitBase next = null;
				if (_bounceLeft > 0)
				{
					next = TargetResolver.FindNearestEnemy(_data.caster, from.HitCenter, _bounceRange, _bouncedUnits);
				}

				if (next == null)
				{
					if (_data.pierce > 0)
					{
						beginHomingPierce(from);
						return;
					}

					endByHit(from);
					return;
				}

				_bounceLeft--;
				_hasBounced = true;
				Vector2 pos = transform.position;
				if ((next.HitCenter - pos).sqrMagnitude > next.Radius * next.Radius)
				{
					_homing.Retarget(next, pos);
					return;
				}

				applyHit(next, true);
				from = next;
			}
		}

		// 유도 발사체의 관통 — 유도를 멈추고 날아온 방향으로 곧게 나아가며 관통 수만큼 더 맞힌다 (스킬성장 설계 12.4).
		private void beginHomingPierce(UnitBase hitUnit)
		{
			_homingPierce = true;
			_hitCount = 1;
			_traveledDistance = 0f;
			_activeMaxDistance = HOMING_PIERCE_DISTANCE * ((_data.rangeScale > 0f) ? _data.rangeScale : 1f);
			_homing.GoStraight();

			ContactFilter2D filter = ContactFilter2D.noFilter;
			filter.useTriggers = true;
			_overlaps.Clear();
			_collider.Overlap(filter, _overlaps);
			for (int i = 0; i < _overlaps.Count && _isReleased == false && _isStuck == false && _returning == false; i++)
			{
				UnitBase unit = _overlaps[i].GetComponentInParent<UnitBase>();
				if (unit != null && unit.IsTargetable == true && _bouncedUnits.Contains(unit) == false
					&& TargetResolver.IsEnemy(_data.caster.Faction, unit.Faction) == true)
				{
					hitWhilePiercing(unit);
				}
			}
		}

		private void hitWhilePiercing(UnitBase unit)
		{
			_bouncedUnits.Add(unit);
			_hitCount++;
			applyHit(unit, _hasBounced);
			if (_hitCount > _data.pierce)
			{
				endByHit(unit);
			}
		}

		// 마지막 적중으로 끝난다 — 박히는 발사체는 잠깐 남았다가 사라진다. 돌아올 부메랑이면 박히지 않는다.
		private void endByHit(UnitBase unit)
		{
			if (_stickTime > 0f && _returnLeft <= 0 && unit != null)
			{
				beginStick(unit);
				return;
			}

			returnToPool("hit");
		}

		// 직선 발사체 튕김 — 맞힌 대상 기준 가장 가까운 다른 적 쪽으로 그 자리에서 다시 쏜다.
		private bool redirectToNext(UnitBase hitUnit)
		{
			_bouncedUnits.Add(hitUnit);
			UnitBase next = TargetResolver.FindNearestEnemy(_data.caster, hitUnit.HitCenter, DIRECT_BOUNCE_RANGE, _bouncedUnits);
			if (next == null)
			{
				return false;
			}

			_bounceLeft--;
			Vector2 pos = transform.position;
			Vector2 dir = next.HitCenter - pos;
			ProjectileData relaunch = _data;
			relaunch.direction = new Vector3(dir.x, dir.y, 0f);
			relaunch.startPos = transform.position;
			_trajectory.OnLaunch(relaunch, _launchSpeed, _activeMaxDistance, _activeLifeTime);
			_traveledDistance = 0f;
			return true;
		}

		// PoolBase 의 Spawn()이 GetFromPool() → Initialize() → OnActivate() 순서로 호출
		public void Initialize(ProjectileData data, PoolBase<Projectile> pool)
		{
			_data = data;
			_ownerPool = pool;
			_isReleased = false;
			_traveledDistance = 0f;
			_hitCount = 0;
			_bounceLeft = data.bounce;
			_bouncedUnits.Clear();
			if (data.ignoreUnit != null)
			{
				_bouncedUnits.Add(data.ignoreUnit);
			}

			float rangeScale = (data.rangeScale > 0f) ? data.rangeScale : 1f;
			_activeLifeTime = _lifeTime * rangeScale;
			_activeMaxDistance = _maxDistance * rangeScale;
			_homingTarget = null;
			_homingTimer = 0f;
			_hasSplit = false;
			_returnLeft = data.returnCount;
			_returning = false;
			_lastFacing = new Vector2(data.direction.x, data.direction.y);
			transform.position = data.startPos;
			_activeScale = (data.sizeScale > 0f) ? _baseScale * data.sizeScale : _baseScale;
			transform.localScale = _activeScale;
			_homingPierce = false;
			_hasBounced = false;
			_isStuck = false;
			_stuckUnit = null;
			_summonTimer = 0f;
			_collider.enabled = true;

			// 이동 방식 초기화 — 회전은 Update 에서 궤적이 제공하는 facing 으로 매 프레임 갱신
			if (_trajectory != null)
			{
				// SkillEffect 의 SpeedRate 로 프리팹 속도를 배율 조정한다 (설계 5.5).
				float speed = (data.speedRate > 0f) ? _speed * data.speedRate : _speed;
				_launchSpeed = speed;
				_trajectory.OnLaunch(data, speed, _activeMaxDistance, _activeLifeTime);
			}

			// 분열 갈래는 맞은 자리에서 바로 갈라져 나간다 — 소환 대기를 거치지 않는다.
			if (_summonBack > 0f && data.ignoreUnit == null)
			{
				beginSummon();
			}
		}

		// 등 뒤 자리 — 발사 방향의 반대쪽이다. 다중 발사의 부채꼴은 넓게 벌려 자루가 겹치지 않게 하고,
		// 한 자루일 때도 매번 조금씩 다른 곳에서 나타나게 어긋낸다.
		private void beginSummon()
		{
			Vector2 dir = new Vector2(_data.direction.x, _data.direction.y);
			Vector2 toTarget = (_data.target != null) ? _data.target.HitCenter - (Vector2)_data.startPos : dir;
			float spread = Vector2.SignedAngle(toTarget, dir) * SUMMON_SPREAD + Random.Range(-SUMMON_JITTER, SUMMON_JITTER);
			Vector2 back = Quaternion.Euler(0f, 0f, spread) * -toTarget.normalized;

			_summonTimer = _summonDelay;
			_summonOffset = new Vector3(back.x * _summonBack, back.y * _summonBack, _data.startPos.z);
			_collider.enabled = false;
			tickSummon();
		}

		public void OnActivate()
		{
			// _lifeTime 0 이하 = 수명 무한 (코루틴 미시작). maxDistance 0 = 사거리 무한.
			if (_activeLifeTime > 0f)
			{
				_lifeCoroutine = StartCoroutine(lifetimeRoutine());
			}
		}

		public void OnDeactivate()
		{
			if (_lifeCoroutine != null)
			{
				StopCoroutine(_lifeCoroutine);
				_lifeCoroutine = null;
			}

			_data = default;
			_bouncedUnits.Clear();
			_homingTarget = null;
			_stuckUnit = null;
		}

		private void returnToPool(string reason)
		{
			if (_isReleased)
			{
				return;
			}

			// 부메랑 — 벽에 막힌 것 말고는 사라지는 대신 시전자에게 돌아온다.
			if (_returnLeft > 0 && _returning == false && reason != "blocked" && _data.caster != null && _data.caster.IsDead == false)
			{
				beginReturn();
				return;
			}

			_isReleased = true;

			// 적중 외(수명/사거리 만료)로 사라질 때 소멸 연출 — 효과 행에서 받은 VFX/SFX 출력.
			// 적중은 hitEffect 의 EffectVFX 가 대상에 출력하므로 여기선 내지 않는다.
			if (reason != "hit" && reason != "returned")
			{
				if (string.IsNullOrEmpty(_data.expireVFX) == false)
				{
					VFXManager.Instance.PlayOneShot(_data.expireVFX, transform.position);
				}

				if (string.IsNullOrEmpty(_data.expireSFX) == false)
				{
					AudioManager.Instance.PlaySFX(_data.expireSFX);
				}
			}

			_ownerPool.Release(this);
		}

		private IEnumerator lifetimeRoutine()
		{
			yield return new WaitForSeconds(_activeLifeTime);
			returnToPool("lifetime");
		}
	}
}
