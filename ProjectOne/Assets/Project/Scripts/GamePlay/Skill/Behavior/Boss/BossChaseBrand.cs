using EDT;
using ProjectOne.Unit;

namespace ProjectOne.Skill
{
	// 추격 낙인 — 히어로 발밑에 작은 원이 0.4초 간격으로 따라온다. 멈추면 맞는다.
	// ScanParam = 원 반지름. 각 원은 예고 시간 뒤 EffectID_01 로 터진다.
	public sealed class BossChaseBrand : BossPatternBehavior
	{
		private const int Count = 5;
		private const float Interval = 0.4f;

		private UnitBase _target;
		private int _spawned;
		private float _nextSpawn;

		protected override void OnPatternStart()
		{
			_target = FindTarget();
			_spawned = 0;
			_nextSpawn = 0f;
			PlayImpactMotion();
		}

		protected override bool OnPatternTick(float dt)
		{
			while (_spawned < Count && _elapsed >= _nextSpawn)
			{
				if (_target != null && _target.IsDead == false)
				{
					SpawnTelegraph(_row.EffectID_01, BossTelegraphField.Shape.Circle, _target.HitCenter, UnityEngine.Vector2.right, _row.ScanParam, 0f, _telegraph);
				}

				_spawned++;
				_nextSpawn += Interval;
			}

			return _elapsed >= (Count - 1) * Interval + _telegraph;
		}
	}
}
