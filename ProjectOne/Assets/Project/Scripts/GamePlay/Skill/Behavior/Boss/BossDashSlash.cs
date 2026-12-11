using System.Collections.Generic;
using UnityEngine;
using EDT;
using ProjectOne.Unit;

namespace ProjectOne.Skill
{
	// 돌진 베기 — 히어로 쪽으로 직선 장판을 예고한 뒤 그 선을 따라 돌진한다. 지나가며 닿은 적에게 EffectID_01 · 02 를 1번씩 건다.
	// ScanRange = 돌진 거리, ScanParam = 장판 폭. 벽에 막히면 거기서 멈춘다.
	// 2연속은 페이즈 행동 순서에 이 스킬을 두 번 이어 둔다.
	public sealed class BossDashSlash : BossPatternBehavior
	{
		private const float DashDuration = 0.3f;

		private readonly HashSet<UnitBase> _hitSet = new HashSet<UnitBase>();
		private readonly List<UnitBase> _hitList = new List<UnitBase>(4);

		private Vector2 _dir;
		private Vector2 _startPos;
		private float _distance;
		private float _halfWidth;
		private bool _dashing;

		protected override void OnPatternStart()
		{
			_dir = DirectionTo(FindTarget());
			_distance = (_row.ScanRange > 0f) ? _row.ScanRange : 6f;
			_halfWidth = ((_row.ScanParam > 0f) ? _row.ScanParam : 1.2f) * 0.5f;
			_hitSet.Clear();
			_dashing = false;

			if (_caster.Mover != null)
			{
				_caster.Mover.SetFacing(_dir);
			}

			SpawnTelegraph(SkillEffect.None, BossTelegraphField.Shape.Rect, _caster.HitCenter, _dir, _distance, _halfWidth * 2f, _telegraph);
		}

		protected override bool OnPatternTick(float dt)
		{
			if (_dashing == false)
			{
				if (_elapsed < _telegraph)
				{
					return false;
				}

				beginDash();
				return false;
			}

			if (_caster.Mover == null || _caster.Mover.OverrideBlocked == true)
			{
				return true;
			}

			damagePath();
			return ((Vector2)_caster.transform.position - _startPos).sqrMagnitude >= _distance * _distance;
		}

		protected override void OnPatternEnd()
		{
			if (_caster.Mover != null)
			{
				_caster.Mover.ClearOverride();
			}
		}

		private void beginDash()
		{
			_dashing = true;
			_startPos = _caster.transform.position;
			PlayImpactMotion();
			if (_caster.Mover != null)
			{
				_caster.Mover.SetOverride(_dir * (_distance / DashDuration), pierceUnits: true);
			}
		}

		// 보스 몸통이 지나는 자리 — 장판 폭 안에 든 적을 1번씩 친다.
		private void damagePath()
		{
			if (UnitManager.HasInstance == false)
			{
				return;
			}

			_hitList.Clear();
			IReadOnlyList<UnitBase> units = UnitManager.Instance.All;
			for (int i = 0; i < units.Count; i++)
			{
				UnitBase u = units[i];
				if (u == null || u.IsDead == true || u == _caster || _hitSet.Contains(u) == true)
				{
					continue;
				}

				if (TargetResolver.IsEnemy(_caster.Faction, u.Faction) == false)
				{
					continue;
				}

				float reach = _halfWidth + u.Radius;
				if ((u.HitCenter - _caster.HitCenter).sqrMagnitude > reach * reach)
				{
					continue;
				}

				_hitSet.Add(u);
				_hitList.Add(u);
			}

			if (_hitList.Count > 0)
			{
				SkillEffectApplier.Apply(_row.EffectID_01, _caster, _skillId, _hitList, 0);
				SkillEffectApplier.Apply(_row.EffectID_02, _caster, _skillId, _hitList, 0);
			}
		}
	}
}
