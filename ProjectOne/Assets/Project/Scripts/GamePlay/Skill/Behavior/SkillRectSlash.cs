using System.Collections.Generic;
using UnityEngine;
using EDT;
using ProjectOne.Unit;
using ProjectOne.Utils;

namespace ProjectOne.Skill
{
	// 적 위치 직사각형 슬래시 — 가장 가까운 적(ScanRange 안)을 가운데에 두고 무작위 각도의 직사각형(길이 ScanRange, 폭 ScanParam)을 벤다 (지침 4.4 절단 대검).
	// 직사각형 안의 적에게 발동 스킬의 효과(EffectID_01/02)를 낸다. SkillVFX 는 직사각형 시작점에서 그 각도로 낸다.
	// 범위 안에 적이 없으면 아무것도 하지 않는다.
	public sealed class SkillRectSlash : ISkillBehavior
	{
		private UnitBase _caster;
		private EDT.Skill _skillId;

		// 직사각형 안의 적 (재사용 버퍼 — 할당 방지)
		private readonly List<UnitBase> _hitList = new List<UnitBase>(8);

		public void SetContext(UnitBase caster, EDT.Skill skillId)
		{
			_caster = caster;
			_skillId = skillId;
		}

		public void OnStart()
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

			Table_Skill.Row row = resolved.Row;
			List<UnitBase> nearest = TargetResolver.ScanByType(SkillScanTypes.Target, row.ApplyTarget, row.ScanRange, 1f, _caster);
			if (nearest.Count == 0)
			{
				return;
			}

			UnitBase target = nearest[0];
			Vector2 toTarget = target.HitCenter - _caster.HitCenter;
			if (toTarget.sqrMagnitude > 1e-6f && _caster.Mover != null)
			{
				_caster.Mover.SetFacing(toTarget);
			}

			// 대상을 가운데에 둔 무작위 각도의 직사각형
			float angle = Random.Range(0f, 360f);
			Vector2 dir = new Vector2(Mathf.Cos(angle * Mathf.Deg2Rad), Mathf.Sin(angle * Mathf.Deg2Rad));
			Vector2 origin = target.HitCenter - dir * (row.ScanRange * 0.5f);

			_hitList.Clear();
			_hitList.AddRange(TargetResolver.ScanByType(SkillScanTypes.Line, row.ApplyTarget, row.ScanRange, row.ScanParam, _caster,
				useOverride: true, centerOverride: origin, facingOverride: dir));

			SkillExecutor.PlayBasicAttackMotion(_caster);
			if (string.IsNullOrEmpty(row.SkillVFX) == false)
			{
				VFXManager.Instance.PlayOneShot(row.SkillVFX, new Vector3(origin.x, origin.y, _caster.transform.position.z), Quaternion.Euler(0f, 0f, angle));
			}

			// 코드 스킬은 자체 타이밍으로 진행하므로 EffectTime 지연 없이 즉시 적용한다. 룬 모듈(잔상 · 메아리 · 검기)도 같은 대상에게 붙인다.
			bool waveFired = false;
			for (int i = 0; i < resolved.Effects.Count; i++)
			{
				SkillEffectApplier.Apply(resolved.Effects[i].ID, _caster, _skillId, _hitList, 0);
				SkillExecutor.ScheduleStrikeModules(resolved, _caster, resolved.Effects[i], _hitList, ref waveFired);
			}
		}

		public bool Tick(float dt)
		{
			return true;
		}

		public void OnEnd()
		{
		}
	}
}
