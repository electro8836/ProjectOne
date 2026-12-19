using UnityEngine;
using System.Collections.Generic;
using ProjectOne.Map;
using ProjectOne.Unit;
public class UnitMover : MonoBehaviour
{
	private float _unitRadius = 0.3f;
	private Vector2 _unitOffset;   // 콜라이더 중심 오프셋 — 충돌 판정은 transform.position + _unitOffset(center) 기준
	private float _inverseMass = 1f;
	private float _effectiveDrag = 10f;
	private Vector2 _moveVelocity;
	private bool _moveEnabled = true;
	private Vector2 _impulseVelocity;
	[SerializeField] private float _impulseDrag = 10f;
	private Vector2 _overrideVelocity;
	private bool _hasOverride;
	private bool _facingLocked;   // 캐스팅 중 조준 고정 — SetFacing/자동 갱신 무시
	private bool _overridePierce;   // override 이동 중 유닛 충돌 무시(벽만 차단) — 대시 공격 관통용
	private bool _overrideBlocked;  // override 이동이 다음 위치로 갈 수 없어 막힌 상태(latch) — 코드 버프가 종료 판정에 사용
	private bool _passGate;         // 문 통로 셀을 지나갈 수 있는가 — 유저가 조작하는 히어로만 FieldDirector 가 켠다

	// 거리 넉백 — 정해진 거리를 정해진 시간 동안 등속으로 밀린다(질량 무관). 벽에 닿으면 그 자리에서 멈춘다.
	private Vector2 _knockbackVelocity;
	private float _knockbackRemaining;

	// 차단 거리 배율 — 엘리트·보스에 얼마나 붙을 수 있는지 정한다.
	// 차단 거리 = 내 반경 × 이 값 + 상대 반경. 상대 반경은 배율 없이 그대로 들어가므로
	// 큰 적일수록 자동으로 멀리 선다.
	//
	// 이 값은 히어로 프리팹의 것만 의미가 있다 — 몬스터·소환물은 _collidesWithUnits 가 false 라
	// 이 수식을 타지 않는다.
	//
	// 1.0 을 넘기지 말 것 — 몬스터 AI 정지 거리가 self.Radius + target.Radius(합)라서,
	// 배율이 1.0 을 넘으면 차단 거리가 AI 정지 거리보다 멀어진다. 그러면 몬스터는 계속
	// 전진하려 하는데 히어로는 밀려나지 않아 몬스터가 히어로를 덮은 채 공격하게 된다.
	[SerializeField] private float _blockRadiusMul = 0.5f;
	// 임펄스 배율 — DamageInfo.KnockbackPower 를 실제 속도로 바꾸는 계수. (스킬 Force 효과는 거리 넉백 Knockback 을 쓴다)
	// 이동 배율(_moveSpeedMultiplier)은 제거했지만 이쪽은 데이터가 0행이라 기준 단위를 알 수 없어 남겨 둔다.
	private readonly float _knockbackMultiplier = 0.1f;

	// 공간 해시 조회 결과 재사용 버퍼 — 충돌 검사마다 채워 씀 (할당 방지)
	private readonly List<UnitBase> _queryBuffer = new List<UnitBase>(32);

	// 소유 유닛 — 프레임 캐시(CachedPos)와 유닛 종류를 읽는다.
	private UnitBase _owner;

	// 유닛-유닛 충돌을 검사하는 주체인지 — 히어로만 검사한다 (UnitBase.BlocksMovement 참고).
	// 몬스터·소환물은 후보 조회부터 건너뛰므로 이동 비용이 벽 판정만 남는다.
	private bool _collidesWithUnits;

	// 유닛 충돌을 검사하지 않는 주체가 쓰는 빈 후보 목록 — 아래 판정 루프를 분기 없이 그대로 통과시킨다.
	private static readonly List<UnitBase> _noCandidates = new List<UnitBase>(0);

	public Vector2 Facing { get; private set; } = Vector2.right;
	// 이동이 막혀 있으면 움직이는 게 아니다 — AI 는 차단 중에도 Move() 를 계속 부르고
	// SetMoveEnabled 는 적분만 막으므로, _moveVelocity 만 보면 스턴 중에 제자리걸음이 나온다.
	public bool IsMoving    { get { return _moveEnabled && _moveVelocity.sqrMagnitude > 0.01f; } }
	public bool IsImpulsed  { get { return _impulseVelocity.sqrMagnitude > 0.01f; } }
	public bool MoveEnabled { get { return _moveEnabled; } }
	public bool OverrideBlocked { get { return _overrideBlocked; } }
	public bool IsKnockedBack { get { return _knockbackRemaining > 0f; } }

	// UnitManager.FixedUpdate 가 일괄 구동 — per-MonoBehaviour FixedUpdate 콜백 오버헤드 제거
	public void ManualFixedTick(float dt)
	{
		// 우선순위: Override > 거리 넉백 > Move + Impulse
		Vector2 finalVelocity;

		if (_hasOverride == true)
		{
			finalVelocity = _overrideVelocity;
		}
		else if (_knockbackRemaining > 0f)
		{
			// 넉백 중에는 시선도 고정한다 — 임펄스 넉백과 같은 규칙
			tickKnockback(dt);
			return;
		}
		else
		{
			Vector2 move = Vector2.zero;
			if (_moveEnabled == true)
			{
				move = _moveVelocity;
			}

			// Impulse 감쇄 (mass가 클수록 초기 속도 낮음 + 감쇄도 빠름)
			if (_impulseVelocity.sqrMagnitude > 0f)
			{
				_impulseVelocity = Vector2.MoveTowards(_impulseVelocity, Vector2.zero, _effectiveDrag * dt);
			}

			finalVelocity = move + _impulseVelocity;
		}

		if (finalVelocity.sqrMagnitude > 0.001f)
		{
			ApplyMovement(finalVelocity, dt);
		}

		// Facing 갱신 — override(대시 등) 중엔 이동(override) 방향을 바라봄(입력 기반 Facing 무시), 평소엔 Move 채널 기준
		// 캐스팅 중(_facingLocked) 또는 넉백(임펄스) 중에는 자동 facing 갱신을 멈춰 시선을 고정
		if (_facingLocked == false && IsImpulsed == false)
		{
			if (_hasOverride == true)
			{
				if (_overrideVelocity.sqrMagnitude > 0.01f)
				{
					Facing = _overrideVelocity.normalized;
				}
			}
			else if (_moveVelocity.sqrMagnitude > 0.01f)
			{
				Facing = _moveVelocity.normalized;
			}
		}
	}

	private void ApplyMovement(Vector2 velocity, float dt)
	{
		// 충돌 판정은 콜라이더 중심(center) 기준 — transform 에 기록할 때만 _unitOffset 을 차감해 환원한다.
		// UnitSimulator 가 이 틱의 TickMovers 직전에 RefreshCache 를 돌리므로 CachedPos 가 곧 현재 중심이다.
		Vector2 currentCenter = (_owner != null) ? _owner.CachedPos : (Vector2)transform.position + _unitOffset;
		Vector2 desired       = currentCenter + velocity * dt;

		// 인접 유닛 후보를 프레임당 1회만 조회 — currentCenter 기준 3×3 (이동 스텝이 셀보다 훨씬 작아 desired 커버)
		// 유닛 충돌을 검사하지 않는 주체(몬스터·소환물)는 조회 자체를 건너뛴다.
		List<UnitBase> cands = _noCandidates;
		if (_collidesWithUnits == true)
		{
			cands = QueryNeighbors(currentCenter);
		}

		// override 이동(대시/대시 공격): 슬라이딩 없이 벽에 닿으면 정지하고 막힘 latch
		if (_hasOverride == true)
		{
			Vector2 oResolved = ResolveWalls(desired);
			bool wallHit     = (oResolved - desired).sqrMagnitude > 1e-6f;
			bool unitBlocked = _overridePierce == false && OverlapsNewUnit(cands, currentCenter, desired);
			if (wallHit == true || unitBlocked == true)
			{
				_overrideBlocked = true;
				return;
			}

			transform.position = desired - _unitOffset;
			return;
		}

		// 유닛-유닛: 새로 겹치면 법선 슬라이딩으로 속도 보정 (리지드바디와 동일한 원리)
		Vector2 v = velocity;
		if (OverlapsNewUnit(cands, currentCenter, desired) == true)
		{
			v = ComputeCircleSlide(cands, currentCenter, velocity, dt);
			desired = currentCenter + v * dt;
			if (OverlapsNewUnit(cands, currentCenter, desired) == true)
			{
				desired = currentCenter;   // 유닛에 완전히 막힘 — 위치 이동 없음
				v = Vector2.zero;
			}
		}

		// 벽: 연속 원-AABB 충돌로 밀어내 미끄러진다 (이동 방향+중심 기준으로 법선 자동 결정)
		Vector2 resolved   = ResolveWalls(desired);
		Vector2 correction = resolved - desired;   // 밀어낸 방향 ≈ 접촉 법선

		// 속도 유지: 벽으로 파고든 수직 성분만큼 잃지 않도록, 접선 방향으로 원래 속력만큼 다시 미끄러진다
		if (correction.sqrMagnitude > 1e-8f && v.sqrMagnitude > 1e-8f)
		{
			Vector2 normal  = correction.normalized;
			Vector2 tangent = v - Vector2.Dot(v, normal) * normal;
			if (tangent.sqrMagnitude > 1e-8f)
			{
				Vector2 slideVel = tangent.normalized * v.magnitude;
				resolved = ResolveWalls(currentCenter + slideVel * dt);
			}
		}

		transform.position = resolved - _unitOffset;
	}

	// 거리 넉백 1스텝 — 벽을 따라 미끄러지지 않는다. 벽에 닿는 순간 벽 앞에서 남은 거리를 버린다.
	// 이미 벽에 붙은 채 벽 쪽으로 밀리면 첫 스텝에서 바로 멈춰 제자리에 남는다.
	// 유닛 충돌은 보지 않는다 — 넉백 대상(일반 몬스터)은 원래 유닛끼리 통과한다.
	private void tickKnockback(float dt)
	{
		float step = Mathf.Min(dt, _knockbackRemaining);
		_knockbackRemaining -= dt;

		Vector2 currentCenter = (_owner != null) ? _owner.CachedPos : (Vector2)transform.position + _unitOffset;
		Vector2 desired = currentCenter + _knockbackVelocity * step;
		Vector2 resolved = ResolveWalls(desired);
		if ((resolved - desired).sqrMagnitude > 1e-6f)
		{
			_knockbackRemaining = 0f;
			_knockbackVelocity = Vector2.zero;
		}

		transform.position = resolved - _unitOffset;
	}

	// 인접 유닛 후보를 _queryBuffer 에 채워 반환 (프레임당 1회 조회 후 충돌 판정들이 공유)
	private List<UnitBase> QueryNeighbors(Vector2 center)
	{
		if (UnitManager.Instance == null)
		{
			_queryBuffer.Clear();
			return _queryBuffer;
		}

		UnitManager.Instance.SpatialHash.Query(center, _queryBuffer);
		return _queryBuffer;
	}

	// 반지름 원을 장애물 밖으로 밀어낸 위치 (맵 없으면 그대로)
	private Vector2 ResolveWalls(Vector2 pos)
	{
		if (MapManager.HasInstance == false)
		{
			return pos;
		}

		return MapManager.Instance.ResolveWallCollision(pos, _unitRadius, _passGate);
	}

	// 원래 velocity로 이동 시 새로 겹치는 유닛들의 충돌 법선을 기준으로 슬라이딩 속도를 계산한다.
	// 각 충돌 유닛에 대해 법선 방향 성분을 제거 → 남은 성분이 미끄러지는 방향.
	// cands 는 호출자가 1회 조회한 인접 후보 — 자체 조회하지 않는다.
	private Vector2 ComputeCircleSlide(List<UnitBase> cands, Vector2 currentPos, Vector2 velocity, float dt)
	{
		Vector2 slideVel = velocity;
		Vector2 nextPos  = currentPos + velocity * dt;

		for (int i = 0; i < cands.Count; i++)
		{
			UnitBase u = cands[i];
			// 차단체가 아니면 통과 — 가장 싼 검사를 앞에 둬 대부분의 후보를 여기서 걸러낸다.
			if (u == null || u.BlocksMovement == false || u.IsDead == true || u.transform == transform)
			{
				continue;
			}

			float min    = _unitRadius * _blockRadiusMul + u.CachedRadius;
			float minSqr = min * min;
			Vector2 up   = u.CachedPos;

			// 이미 겹쳐 있는 유닛은 무시 (끼임에서 빠져나올 수 있게)
			if ((up - currentPos).sqrMagnitude < minSqr)
			{
				continue;
			}

			// 원래 velocity로 이동 시 새로 겹치는 유닛만 처리
			if ((up - nextPos).sqrMagnitude >= minSqr)
			{
				continue;
			}

			// 충돌 법선: 상대 유닛 → 자신 (밀려나야 할 방향)
			Vector2 normal = currentPos - up;
			if (normal.sqrMagnitude < 1e-6f)
			{
				continue;
			}
			normal = normal.normalized;

			// 법선 방향으로 이동 중인 성분만 제거 (충돌체 쪽으로 파고드는 성분)
			float dot = Vector2.Dot(slideVel, normal);
			if (dot < 0f)
			{
				slideVel -= dot * normal;
			}
		}

		return slideVel;
	}

	// nextPos 에서 다른 유닛과 "새로" 겹치는지 — 이미 겹친 유닛은 무시(끼임에서 빠져나올 수 있게)
	// cands 는 호출자가 1회 조회한 인접 후보 — 자체 조회하지 않는다.
	private bool OverlapsNewUnit(List<UnitBase> cands, Vector2 currentPos, Vector2 nextPos)
	{
		for (int i = 0; i < cands.Count; i++)
		{
			UnitBase u = cands[i];
			// 차단체가 아니면 통과 — 가장 싼 검사를 앞에 둬 대부분의 후보를 여기서 걸러낸다.
			if (u == null || u.BlocksMovement == false || u.IsDead == true || u.transform == transform)
			{
				continue;
			}

			float min = _unitRadius * _blockRadiusMul + u.CachedRadius;
			float minSqr = min * min;
			Vector2 up = u.CachedPos;

			// 이미 겹쳐 있던 유닛은 무시 — 그쪽에서 빠져나오는 이동은 허용
			if ((up - currentPos).sqrMagnitude < minSqr)
			{
				continue;
			}

			// 이동 후 새로 겹치게 되면 차단
			if ((up - nextPos).sqrMagnitude < minSqr)
			{
				return true;
			}
		}

		return false;
	}

	public void Initialize(UnitBase owner, float radius, Vector2 offset, float mass)
	{
		_owner = owner;

		// 유닛 충돌 검사는 히어로만 수행한다 — 몬스터·소환물은 서로를 통과한다.
		_collidesWithUnits = (owner != null && owner.GetUnitType() == UnitType.Hero);

		_unitRadius = radius;
		_unitOffset = offset;

		float safeMass = Mathf.Max(0.01f, mass);
		_inverseMass = 1f / safeMass;
		_effectiveDrag = _impulseDrag * safeMass;
	}

	// speed 가 곧 초당 이동 거리(월드 유닛)다. ApplyMovement 가 velocity * dt 로 적분한다.
	public void Move(Vector2 direction, float speed)
	{
		_moveVelocity = direction.normalized * speed;
	}

	public void Stop()
	{
		_moveVelocity = Vector2.zero;
	}

	public void SetFacing(Vector2 direction)
	{
		if (_facingLocked == true)
		{
			return;
		}

		if (direction.sqrMagnitude < 0.01f)
		{
			return;
		}

		Facing = direction.normalized;
	}

	public bool IsFacingLocked
	{
		get { return _facingLocked; }
	}

	// 캐스팅 중 조준 고정 토글 — 잠금 시 SetFacing/자동 facing 갱신을 무시한다
	public void SetFacingLocked(bool locked)
	{
		_facingLocked = locked;
	}

	public void SetPassGate(bool pass)
	{
		_passGate = pass;
	}

	// 이 자리(콜라이더 중심)가 벽 · 문에 걸리지 않는가 — 돌진 착지 판정용
	public bool IsWallFreeAt(Vector2 center)
	{
		return (ResolveWalls(center) - center).sqrMagnitude <= 1e-6f;
	}

	// 이 자리(콜라이더 중심)에서 막는 유닛(정예 · 보스)과 겹치는가 — 돌진 착지 판정용
	public bool IsBlockedByUnitAt(Vector2 center)
	{
		List<UnitBase> cands = QueryNeighbors(center);
		for (int i = 0; i < cands.Count; i++)
		{
			UnitBase u = cands[i];
			if (u == null || u.BlocksMovement == false || u.IsDead == true || u.transform == transform)
			{
				continue;
			}

			float min = _unitRadius * _blockRadiusMul + u.CachedRadius;
			if ((u.CachedPos - center).sqrMagnitude < min * min)
			{
				return true;
			}
		}

		return false;
	}

	public void SetMoveEnabled(bool enabled)
	{
		_moveEnabled = enabled;
		if (_moveEnabled == false)
		{
			_moveVelocity = Vector2.zero;
		}
	}

	public void AddImpulse(Vector2 force)
	{
		Vector2 newVelocity = force * _inverseMass * _knockbackMultiplier;
		if (newVelocity.sqrMagnitude > _impulseVelocity.sqrMagnitude)
		{
			_impulseVelocity = newVelocity;
		}
	}

	public void ClearImpulse()
	{
		_impulseVelocity = Vector2.zero;
	}

	// distance 만큼 duration 동안 등속으로 민다. 진행 중이던 넉백은 새 것으로 덮어쓴다.
	public void Knockback(Vector2 direction, float distance, float duration)
	{
		if (distance <= 0f || duration <= 0f || direction.sqrMagnitude < 1e-6f)
		{
			return;
		}

		_knockbackVelocity = direction.normalized * (distance / duration);
		_knockbackRemaining = duration;
	}

	public void ClearKnockback()
	{
		_knockbackVelocity = Vector2.zero;
		_knockbackRemaining = 0f;
	}

	public void SetOverride(Vector2 velocity, bool pierceUnits = false)
	{
		_overrideVelocity = velocity;
		_hasOverride      = true;
		_overridePierce   = pierceUnits;
		_overrideBlocked  = false;
	}

	public void ClearOverride()
	{
		_overrideVelocity = Vector2.zero;
		_hasOverride      = false;
		_overridePierce   = false;
	}
}
