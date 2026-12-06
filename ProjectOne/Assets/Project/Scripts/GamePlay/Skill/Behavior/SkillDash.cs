using System.Collections.Generic;
using UnityEngine;
using EDT;
using ProjectOne.Unit;

namespace ProjectOne.Skill
{
	// 돌진 — 발동 스킬의 ScanRange 를 탐지 반경으로 가장 가까운 적을 찾아 밀착 위치까지 이동한 뒤 공격한다.
	// 이동 거리 = 적까지 거리 − 적 반경 − 시전자 반경. 고정 속도로 이동하므로 가까울수록 빨리 끝난다.
	// 거리 도달·막힘 시 이동을 멈추고 발동 스킬의 효과(EffectID_01/02)를 적용한다 — 공격 형태는 테이블이 정한다.
	// 이미 붙어 있으면 이동 없이 바로 공격한다.
	// SkillBehaviorRegistry 가 Skill ID ↔ 클래스를 명시 매핑한다.
	public sealed class SkillDash : ISkillBehavior
	{
		private const float _fallbackDetectRange = 8f;     // 발동 스킬 Row 가 없을 때 폴백 탐지 반경
		private const float _dashSpeed = 20f;              // 대시 이동 속도 (초당 거리) — 대시 시간 = 이동 거리 / 이 값
		private const float _arriveTolerance = 0.01f;      // 도착 판정 허용 오차

		private UnitBase _caster;
		private EDT.Skill _skillId;

		private bool _finished;
		private bool _moving;
		private float _targetDistance;
		private Vector2 _startPos;
		private Vector2 _dir;
		private UnitBase _target;

		// 효과 적용용 대상 목록 재사용 버퍼 (할당 방지)
		private readonly List<UnitBase> _targetBuffer = new List<UnitBase>(1);

		public void SetContext(UnitBase caster, EDT.Skill skillId)
		{
			_caster = caster;
			_skillId = skillId;
		}

		public void OnStart()
		{
			if (_caster == null || _caster.Mover == null)
			{
				_finished = true;
				return;
			}

			// 발동 스킬 데이터에서 탐지 반경 확보 (없으면 폴백)
			float detectRange = _fallbackDetectRange;
			Table_Skill.Row skillRow = Table_Skill.Get(_skillId);
			if (skillRow != null && skillRow.ScanRange > 0f)
			{
				detectRange = skillRow.ScanRange;
			}

			// 탐지 반경 내 가장 가까운 적 1명
			List<UnitBase> scanned = TargetResolver.ScanByType(SkillScanTypes.Target, SkillApplyTarget.Enemy, detectRange, 1f, _caster);
			if (scanned.Count == 0)
			{
				_finished = true;
				return;
			}

			_target = scanned[0];
			Vector2 toTarget = (Vector2)_target.HitCenter - _caster.HitCenter;
			float dist = toTarget.magnitude;

			// 두 유닛 표면이 닿도록 적 반경 + 시전자 반경만큼 당겨 목표 거리 산출 (적 바로 앞 밀착)
			_targetDistance = Mathf.Max(0f, dist - _target.Radius - _caster.Radius);

			// 대시 직전 진행 중이던 스킬(평타 등)의 예약 효과 취소 — 대시 중 공격 발동 방지
			if (_caster.SkillContainer != null)
			{
				_caster.SkillContainer.CancelPendingEffects();
			}

			if (dist > Mathf.Epsilon)
			{
				_caster.Mover.SetFacing(toTarget / dist);
			}

			// 이미 붙어 있으면 이동 없이 공격만 한다
			if (_targetDistance <= Mathf.Epsilon)
			{
				strike();
				_finished = true;
				return;
			}

			_dir = toTarget / dist;
			_startPos = _caster.transform.position;

			applyDashVelocity(_targetDistance);
			_caster.BlockMove(nameof(SkillDash));   // 대시 중 이동 입력(플레이어/자동전투) 무시
			_caster.BlockSkill(nameof(SkillDash));
			_moving = true;
		}

		public bool Tick(float dt)
		{
			if (_finished == true || _caster == null || _caster.Mover == null)
			{
				return true;
			}

			// 막힘 — 다음 이동 위치를 다른 유닛이 막거나 갈 수 없는 지역(벽)이면 정지 (UnitMover 충돌 판정 결과)
			// 목표 거리(적 바로 앞) 도달 — 둘 다 그 자리에서 공격한다
			bool blocked = _caster.Mover.OverrideBlocked;
			float remaining = _targetDistance - ((Vector2)_caster.transform.position - _startPos).magnitude;
			if (blocked == true || remaining <= _arriveTolerance)
			{
				stopMoving();
				strike();
				return true;
			}

			applyDashVelocity(remaining);
			return false;
		}

		// 대시 속도 적용 — 남은 거리가 고정 틱 한 번 이동량보다 짧으면 그 거리만큼만 가도록 속도를 줄인다(적을 지나쳐 겹침 방지).
		private void applyDashVelocity(float remaining)
		{
			float speed = Mathf.Min(_dashSpeed, remaining / Time.fixedDeltaTime);
			_caster.Mover.SetOverride(_dir * speed);
		}

		// 발동 스킬의 효과를 돌진 대상에게 적용한다 — 효과 ID 는 테이블에서 참조(하드코딩 없음).
		// 평타 재타격(NormalAttack) 효과면 장착 무기의 평타 범위로 다시 판정하므로 대상 목록은 기준점일 뿐이다.
		private void strike()
		{
			if (_caster == null || _caster.IsDead == true)
			{
				return;
			}

			ResolvedSkill resolved = _caster.Resolve(_skillId);
			if (resolved == null || resolved.IsValid == false)
			{
				return;
			}

			// 공격 방향 = 대상 방향 (막혀서 멈췄어도 대상을 보고 친다)
			if (_target != null && _target.IsDead == false)
			{
				Vector2 toTarget = (Vector2)_target.HitCenter - _caster.HitCenter;
				_caster.Mover.SetFacing(toTarget);
			}

			SkillExecutor.PlayBasicAttackMotion(_caster);

			_targetBuffer.Clear();
			if (_target != null && _target.IsDead == false)
			{
				_targetBuffer.Add(_target);
			}

			// 코드 스킬은 자체 타이밍으로 진행하므로 EffectTime 지연 없이 즉시 적용한다.
			for (int i = 0; i < resolved.Effects.Count; i++)
			{
				SkillEffectApplier.Apply(resolved.Effects[i].ID, _caster, _skillId, _targetBuffer, 0);
			}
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

			_caster.UnblockMove(nameof(SkillDash));
			_caster.UnblockSkill(nameof(SkillDash));
		}

		public void OnEnd()
		{
			// 취소(기절 등)로 끝나도 이동·스킬 차단을 반드시 푼다
			stopMoving();
		}
	}
}
