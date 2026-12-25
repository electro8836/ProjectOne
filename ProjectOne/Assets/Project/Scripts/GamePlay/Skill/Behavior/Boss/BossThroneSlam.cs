using UnityEngine;
using EDT;
using ProjectOne.Unit;

namespace ProjectOne.Skill
{
	// 왕좌 내려찍기 — 히어로가 있던 자리에 큰 원을 예고하고, 예고 시간 동안 그 자리로 뛰어들어 착지한다.
	// 바깥 원(ScanParam 반지름)은 EffectID_01, 가운데 작은 원은 EffectID_02(즉사급)다. 가운데에 서 있으면 둘 다 맞는다. EffectID_02 가 없으면 바깥 원만 쓴다.
	public sealed class BossThroneSlam : BossPatternBehavior
	{
		// 가운데 원 반지름 = 바깥 원 × 이 비율
		private const float CoreRatio = 0.35f;

		protected override void OnPatternStart()
		{
			UnitBase target = FindTarget();
			Vector2 landing = (target != null) ? target.HitCenter : _caster.HitCenter;

			SpawnTelegraph(_row.EffectID_01, BossTelegraphField.Shape.Circle, landing, Vector2.right, _row.ScanParam, 0f, _telegraph);
			if (_row.EffectID_02 != SkillEffect.None)
			{
				SpawnTelegraph(_row.EffectID_02, BossTelegraphField.Shape.Circle, landing, Vector2.right, _row.ScanParam * CoreRatio, 0f, _telegraph);
			}

			// 예고 시간에 맞춰 착지점까지 날아간다 — 유닛은 통과, 벽에 막히면 그 자리에 떨어진다.
			Vector2 travel = landing - _caster.HitCenter;
			if (_caster.Mover != null && travel.sqrMagnitude > 1e-4f)
			{
				_caster.Mover.SetFacing(travel);
				_caster.Mover.SetOverride(travel / _telegraph, pierceUnits: true);
			}
		}

		protected override bool OnPatternTick(float dt)
		{
			if (_elapsed < _telegraph)
			{
				return false;
			}

			PlayImpactMotion();
			return true;
		}

		protected override void OnPatternEnd()
		{
			if (_caster.Mover != null)
			{
				_caster.Mover.ClearOverride();
			}
		}
	}
}
