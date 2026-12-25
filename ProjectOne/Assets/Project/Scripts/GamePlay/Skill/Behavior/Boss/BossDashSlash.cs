using System.Collections.Generic;
using UnityEngine;
using EDT;
using ProjectOne.Unit;
using ProjectOne.Utils;

namespace ProjectOne.Skill
{
	// 돌진 베기 — 히어로 쪽으로 직선 장판을 예고한 뒤 그 선을 따라 돌진한다. 지나가며 닿은 적에게 EffectID_01 · 02 를 1번씩 건다.
	// ScanRange = 돌진 거리, ScanParam = 장판 폭. 벽에 막히면 거기서 멈춘다.
	// ComboSteps = 연속 횟수(비우면 1번). 이어지는 돌진은 멈춘 자리에서 다시 조준해 짧게 예고한다.
	// burrow 면 장판 대신 그 시간 동안 땅속에 숨었다가 솟으며 돌진한다(모래벌레). SkillVFX = 숨고 솟을 때의 먼지.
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
		private float _dashAt;
		private int _remaining;

		private readonly bool _burrow;

		public BossDashSlash(bool burrow = false)
		{
			_burrow = burrow;
		}

		protected override void OnPatternStart()
		{
			_remaining = Mathf.Max(1, _row.ComboSteps);
			aim(_telegraph);
		}

		private void aim(float duration)
		{
			_dashAt = _elapsed + duration;
			_dir = DirectionTo(FindTarget());
			_distance = (_row.ScanRange > 0f) ? _row.ScanRange : 6f;
			_halfWidth = ((_row.ScanParam > 0f) ? _row.ScanParam : 1.2f) * 0.5f;
			_hitSet.Clear();
			_dashing = false;

			if (_caster.Mover != null)
			{
				_caster.Mover.SetFacing(_dir);
			}

			if (_burrow == true)
			{
				setHidden(true);
				return;
			}

			SpawnTelegraph(SkillEffect.None, BossTelegraphField.Shape.Rect, _caster.HitCenter, _dir, _distance, _halfWidth * 2f, duration);
		}

		protected override bool OnPatternTick(float dt)
		{
			if (_dashing == false)
			{
				if (_elapsed < _dashAt)
				{
					return false;
				}

				beginDash();
				return false;
			}

			if (_caster.Mover == null)
			{
				return true;
			}

			if (_caster.Mover.OverrideBlocked == false)
			{
				damagePath();
				if (((Vector2)_caster.transform.position - _startPos).sqrMagnitude < _distance * _distance)
				{
					return false;
				}
			}

			_remaining--;
			if (_remaining <= 0)
			{
				return true;
			}

			_caster.Mover.ClearOverride();
			aim(KnightSlash.FollowUpTelegraph);
			return false;
		}

		protected override void OnPatternEnd()
		{
			if (_burrow == true)
			{
				setVisible(true);
			}

			if (_caster.Mover != null)
			{
				_caster.Mover.ClearOverride();
			}
		}

		private void beginDash()
		{
			_dashing = true;
			_startPos = _caster.transform.position;
			if (_burrow == true)
			{
				// 숨어 있는 동안 히어로가 움직였으므로 솟는 순간 다시 겨눈다.
				_dir = DirectionTo(FindTarget());
				setHidden(false);
			}

			PlayImpactMotion();
			if (_caster.Mover != null)
			{
				_caster.Mover.SetOverride(_dir * (_distance / DashDuration), pierceUnits: true);
			}
		}

		private void setHidden(bool hidden)
		{
			setVisible(hidden == false);
			if (string.IsNullOrEmpty(_row.SkillVFX) == false)
			{
				VFXManager.Instance.PlayOneShot(_row.SkillVFX, _caster.transform.position, Quaternion.identity);
			}
		}

		private void setVisible(bool visible)
		{
			UnitAnimator anim = _caster.GetComponent<UnitAnimator>();
			if (anim != null)
			{
				anim.SetVisible(visible);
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
