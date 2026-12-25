using EDT;
using UnityEngine;
using ProjectOne.Unit;
using ProjectOne.Utils;

namespace ProjectOne.Skill
{
	// 안전지대 강타 — 초록 원 안쪽만 안전하고 바깥이 모두 위험하다 (유적 수호 골렘의 지진 고리).
	// CastingParam = 예고 시간, ScanRange = 위험 범위의 바깥 반지름(방 전체를 덮게), ScanParam = 안전한 원의 반지름.
	public sealed class SafeZoneStrike : BossPatternBehavior
	{
		protected override void OnPatternStart()
		{
			_caster.Mover.SetFacing(DirectionTo(FindTarget()));
			SpawnTelegraph(_row.EffectID_01, BossTelegraphField.Shape.Ring, _caster.HitCenter, Vector2.right, _row.ScanRange, _row.ScanParam, _telegraph);
		}

		protected override bool OnPatternTick(float dt)
		{
			if (_elapsed < _telegraph)
			{
				return false;
			}

			PlayImpactMotion();
			if (string.IsNullOrEmpty(_row.SkillVFX) == false)
			{
				VFXManager.Instance.PlayOneShot(_row.SkillVFX, (Vector3)_caster.HitCenter);
			}

			return true;
		}
	}
}
