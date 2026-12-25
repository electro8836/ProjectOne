using EDT;
using UnityEngine;
using ProjectOne.Map;
using ProjectOne.Unit;
using ProjectOne.Utils;

namespace ProjectOne.Skill
{
	// 안전지대 강타 — 초록 원 안쪽만 안전하고 바깥이 모두 위험하다 (유적 수호 골렘의 지진 고리, 근위대장의 왕의 처형).
	// CastingParam = 예고 시간, ScanRange = 위험 범위의 바깥 반지름(방 전체를 덮게), ScanParam = 안전한 원의 반지름.
	// markerVfx 를 주면 안전한 원이 시전자 둘레가 아니라 히어로가 걸어갈 수 있는 자리에 생기고, 그 자리에 표시(깃발)를 세운다.
	public sealed class SafeZoneStrike : BossPatternBehavior
	{
		private const float MarkerDistance = 2.8f;		// 세로 화면에서 깃발이 화면 안에 들어오는 거리
		private const int MarkerDirections = 8;
		private const float WalkStep = 0.5f;
		private const float WalkClearance = 0.3f;

		private readonly string _markerVfx;

		public SafeZoneStrike(string markerVfx = null)
		{
			_markerVfx = markerVfx;
		}

		protected override void OnPatternStart()
		{
			UnitBase target = FindTarget();
			_caster.Mover.SetFacing(DirectionTo(target));

			Vector2 center = _caster.HitCenter;
			if (string.IsNullOrEmpty(_markerVfx) == false)
			{
				center = pickMarkerPosition(target);
				VFXManager.Instance.PlayOneShot(_markerVfx, (Vector3)center);
			}

			SpawnTelegraph(_row.EffectID_01, BossTelegraphField.Shape.Ring, center, Vector2.right, _row.ScanRange, _row.ScanParam, _telegraph);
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

		// 히어로에게서 조금 떨어진, 곧장 걸어갈 수 있는 자리를 고른다. 없으면 히어로가 선 자리다 — 피할 수 없는 배치가 나오지 않게.
		private Vector2 pickMarkerPosition(UnitBase target)
		{
			if (target == null)
			{
				return _caster.HitCenter;
			}

			Vector2 from = target.HitCenter;
			float startAngle = Random.Range(0f, 360f);
			for (int i = 0; i < MarkerDirections; i++)
			{
				float angle = (startAngle + i * 360f / MarkerDirections) * Mathf.Deg2Rad;
				Vector2 dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
				if (canWalk(from, dir) == true)
				{
					return from + dir * MarkerDistance;
				}
			}

			return from;
		}

		private static bool canWalk(Vector2 from, Vector2 dir)
		{
			// 깃발이 설 끝점까지 빠짐없이 본다.
			int steps = Mathf.CeilToInt(MarkerDistance / WalkStep);
			for (int i = 1; i <= steps; i++)
			{
				Vector3 point = from + dir * (MarkerDistance * i / steps);
				if ((MapManager.Instance.ResolveSpawnPosition(point, WalkClearance) - point).sqrMagnitude > 1e-4f)
				{
					return false;
				}
			}

			return true;
		}
	}
}
