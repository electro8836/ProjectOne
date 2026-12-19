using System.Collections.Generic;
using UnityEngine;
using EDT;
using ProjectOne.Unit;

namespace ProjectOne.Skill
{
	// 대시 공격 — 시전자가 바라보는 방향으로 발동 스킬의 ScanRange 만큼 적을 관통하며 직진한다.
	// 피해 범위는 항상 같다 — 시전 자리에서 그 방향으로 뻗은 직선(길이 ScanRange, 폭 ScanParam)이고, 이동은 연출이다 (지침 2장).
	// 이동은 벽 · 문 앞에서 멈추고, 멈출 자리가 막는 유닛(정예 · 보스)과 겹치면 제자리에서 시전한다.
	// 피해는 이동을 마친 순간 한 번 낸다. 효과 ID는 테이블에서 참조(하드코딩 없음).
	public sealed class SkillDashAttack : ISkillBehavior
	{
		private const float _fallbackDistance = 6f;        // 발동 스킬 Row 가 없을 때 폴백 거리
		private const float _fallbackHitWidth = 0.6f;      // ScanParam 미설정 시 폴백 폭
		private const float _attackDuration = 0.15f;       // 거리 주파 시간 (속도 = 거리 / 이 값)
		private const float _landingStep = 0.1f;           // 착지 자리를 찾을 때 경로를 나누는 간격
		private const float _arriveTolerance = 0.01f;      // 도착 판정 허용 오차

		private UnitBase _caster;
		private EDT.Skill _skillId;
		private Table_Skill.Row _row;

		private bool _moving;
		private bool _struck;
		private float _travel;
		private float _speed;
		private Vector2 _dir;
		private Vector2 _startPos;

		// 시전 순간 직선 안의 적 (재사용 버퍼 — 할당 방지)
		private readonly List<UnitBase> _hitList = new List<UnitBase>(8);

		public void SetContext(UnitBase caster, EDT.Skill skillId)
		{
			_caster = caster;
			_skillId = skillId;
		}

		public void OnStart()
		{
			if (_caster == null || _caster.Mover == null)
			{
				_struck = true;
				return;
			}

			// 발동 스킬 데이터에서 거리(ScanRange)/폭(ScanParam) 확보 (없으면 폴백) — 장비 · 룬이 바꾼 크기가 반영된 리졸브 사본을 쓴다
			ResolvedSkill resolved = _caster.Resolve(_skillId);
			_row = (resolved != null && resolved.IsValid == true) ? resolved.Row : null;
			float distance = _fallbackDistance;
			float hitWidth = _fallbackHitWidth;
			SkillApplyTarget applyTarget = SkillApplyTarget.Enemy;
			if (_row != null)
			{
				if (_row.ScanRange > 0f)
				{
					distance = _row.ScanRange;
				}

				if (_row.ScanParam > 0f)
				{
					hitWidth = _row.ScanParam;
				}

				applyTarget = _row.ApplyTarget;
			}

			_dir = _caster.Mover.Facing;
			if (_dir.sqrMagnitude < 1e-6f)
			{
				_dir = Vector2.right;
			}

			_dir.Normalize();
			_caster.Mover.SetFacing(_dir);

			// 대시 직전 진행 중이던 스킬(평타 등)의 예약 효과 취소 — 대시 중 공격 발동 방지
			if (_caster.SkillContainer != null)
			{
				_caster.SkillContainer.CancelPendingEffects();
			}

			// 피해 범위 — 시전 자리의 직선. 이동이 어디서 멈추든 이 대상들을 친다.
			_hitList.Clear();
			_hitList.AddRange(TargetResolver.ScanByType(SkillScanTypes.Line, applyTarget, distance, hitWidth, _caster));

			_travel = findTravel(distance);
			if (_travel <= _arriveTolerance)
			{
				strike();
				return;
			}

			_startPos = _caster.transform.position;
			_speed = distance / _attackDuration;
			applyDashVelocity(_travel);
			_caster.BlockMove(nameof(SkillDashAttack));   // 대시 중 이동 입력(플레이어/자동전투) 무시
			_caster.BlockSkill(nameof(SkillDashAttack));
			_moving = true;
		}

		// 실제로 갈 거리 — 벽 · 문 앞까지 나아가고, 그 자리가 막는 유닛과 겹치면 0(제자리).
		private float findTravel(float distance)
		{
			Vector2 start = _caster.CachedPos;
			float travel = 0f;
			for (float d = _landingStep; d <= distance + 1e-4f; d += _landingStep)
			{
				if (_caster.Mover.IsWallFreeAt(start + _dir * d) == false)
				{
					break;
				}

				travel = d;
			}

			if (travel > 0f && _caster.Mover.IsBlockedByUnitAt(start + _dir * travel) == true)
			{
				return 0f;
			}

			return travel;
		}

		public bool Tick(float dt)
		{
			if (_struck == true || _caster == null || _caster.Mover == null)
			{
				return true;
			}

			// 예상 못 한 막힘(벽) 또는 착지 자리 도달 — 그 자리에서 친다
			// 한 프레임에 고정 틱이 여러 번 돌면 착지 자리를 지나칠 수 있으므로 지나친 만큼 착지 자리로 되돌린다.
			float remaining = _travel - ((Vector2)_caster.transform.position - _startPos).magnitude;
			if (_caster.Mover.OverrideBlocked == true || remaining <= _arriveTolerance)
			{
				if (remaining < 0f)
				{
					Vector2 landing = _startPos + _dir * _travel;
					_caster.transform.position = new Vector3(landing.x, landing.y, _caster.transform.position.z);
				}

				stopMoving();
				strike();
				return true;
			}

			applyDashVelocity(remaining);
			return false;
		}

		// 대시 속도 적용 — 남은 거리가 고정 틱 한 번 이동량보다 짧으면 그 거리만큼만 가도록 속도를 줄인다(착지 자리 지나침 방지).
		private void applyDashVelocity(float remaining)
		{
			float speed = Mathf.Min(_speed, remaining / Time.fixedDeltaTime);
			_caster.Mover.SetOverride(_dir * speed, pierceUnits: true);
		}

		// 시전 순간 직선 안에 있던 적에게 스킬의 효과를 낸다 — 한 번만.
		// 코드 스킬은 자체 타이밍으로 진행하므로 EffectTime 지연 없이 즉시 적용한다.
		private void strike()
		{
			if (_struck == true)
			{
				return;
			}

			_struck = true;
			if (_caster == null || _caster.IsDead == true || _row == null || _hitList.Count == 0)
			{
				return;
			}

			SkillEffectApplier.Apply(_row.EffectID_01, _caster, _skillId, _hitList, 0);
			SkillEffectApplier.Apply(_row.EffectID_02, _caster, _skillId, _hitList, 0);
		}

		private void stopMoving()
		{
			if (_moving == false || _caster == null)
			{
				return;
			}

			_moving = false;
			if (_caster.Mover != null)
			{
				_caster.Mover.ClearOverride();
			}

			_caster.UnblockMove(nameof(SkillDashAttack));
			_caster.UnblockSkill(nameof(SkillDashAttack));
		}

		public void OnEnd()
		{
			// 취소(기절 등)로 끝나도 이동·스킬 차단을 반드시 풀고, 피해 범위는 그대로 친다
			stopMoving();
			strike();
		}
	}
}
