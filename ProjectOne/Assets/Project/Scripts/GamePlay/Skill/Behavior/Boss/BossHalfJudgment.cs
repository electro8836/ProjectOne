using UnityEngine;
using EDT;
using ProjectOne.Unit;

namespace ProjectOne.Skill
{
	// 반쪽 심판 — 보스 기준 왼쪽 또는 오른쪽 중 무작위 한쪽 전체를 예고한 뒤 EffectID_01 로 친다. 반대쪽으로 피한다.
	// ScanRange = 시전 거리 — 예고 시간 안에 반대쪽으로 걸어갈 수 있게 가까이 붙은 뒤 쓴다.
	// ScanParam = 한쪽 너비(아레나 절반을 덮을 만큼). 세로는 그 2배로 덮는다.
	public sealed class BossHalfJudgment : BossPatternBehavior
	{
		protected override void OnPatternStart()
		{
			Vector2 dir = (Random.value < 0.5f) ? Vector2.left : Vector2.right;
			if (_caster.Mover != null)
			{
				_caster.Mover.SetFacing(dir);
			}

			SpawnTelegraph(_row.EffectID_01, BossTelegraphField.Shape.Rect, _caster.HitCenter, dir, _row.ScanParam, _row.ScanParam * 2f, _telegraph);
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
	}
}
