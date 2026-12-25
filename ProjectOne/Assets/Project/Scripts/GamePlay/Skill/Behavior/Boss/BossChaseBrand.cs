using EDT;
using UnityEngine;
using ProjectOne.Unit;

namespace ProjectOne.Skill
{
	// 추격 낙인 — 히어로가 선 자리에 원을 찍고, 터지면 다시 그 순간의 자리에 찍는다. 찍힐 때마다 원 밖으로 걸어 나가면 된다.
	// 한 번에 원 하나만 보인다. ScanParam = 원 반지름, ComboSteps = 찍는 횟수, CastingParam = 원마다의 예고 시간.
	public sealed class BossChaseBrand : BossPatternBehavior
	{
		private UnitBase _target;
		private int _remaining;
		private float _nextSpawn;

		protected override void OnPatternStart()
		{
			_target = FindTarget();
			_remaining = Mathf.Max(1, _row.ComboSteps);
			_nextSpawn = 0f;
			PlayImpactMotion();
		}

		protected override bool OnPatternTick(float dt)
		{
			if (_elapsed < _nextSpawn)
			{
				return false;
			}

			if (_remaining <= 0 || _target == null || _target.IsDead == true)
			{
				return true;
			}

			SpawnTelegraph(_row.EffectID_01, BossTelegraphField.Shape.Circle, _target.HitCenter, Vector2.right, _row.ScanParam, 0f, _telegraph);
			_remaining--;
			_nextSpawn += _telegraph;
			return false;
		}
	}
}
