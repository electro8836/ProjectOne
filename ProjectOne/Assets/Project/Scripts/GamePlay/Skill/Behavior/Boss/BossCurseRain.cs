using UnityEngine;
using EDT;
using ProjectOne.Unit;

namespace ProjectOne.Skill
{
	// 저주 장판 비 — 원형 장판이 차례로 떨어진다. 첫 장판은 히어로 발밑, 나머지는 히어로 둘레 ScanRange 안 무작위 자리.
	// ScanParam = 장판 반지름. 각 장판은 깔린 뒤 예고 시간이 지나면 EffectID_01 로 터진다.
	public sealed class BossCurseRain : BossPatternBehavior
	{
		private const int Count = 6;
		private const float Interval = 0.3f;

		private UnitBase _target;
		private int _spawned;
		private float _nextSpawn;

		protected override void OnPatternStart()
		{
			_target = FindTarget();
			_spawned = 0;
			_nextSpawn = 0f;
		}

		protected override bool OnPatternTick(float dt)
		{
			while (_spawned < Count && _elapsed >= _nextSpawn)
			{
				spawnOne();
				_spawned++;
				_nextSpawn += Interval;
			}

			// 마지막 장판이 터질 때까지 자리를 지킨다 — 장판 사이로 보스가 걸어 들어오지 않게.
			return _elapsed >= (Count - 1) * Interval + _telegraph;
		}

		private void spawnOne()
		{
			Vector2 anchor = (_target != null && _target.IsDead == false) ? _target.HitCenter : _caster.HitCenter;
			Vector2 center = anchor;
			if (_spawned > 0)
			{
				center = anchor + Random.insideUnitCircle * _row.ScanRange;
			}

			if (_spawned == 0)
			{
				PlayImpactMotion();
			}

			SpawnTelegraph(_row.EffectID_01, BossTelegraphField.Shape.Circle, center, Vector2.right, _row.ScanParam, 0f, _telegraph);
		}
	}
}
