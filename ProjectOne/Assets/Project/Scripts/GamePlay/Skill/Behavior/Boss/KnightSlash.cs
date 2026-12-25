using UnityEngine;
using EDT;
using ProjectOne.Unit;
using ProjectOne.Utils;

namespace ProjectOne.Skill
{
	// 기사 특수공격 — 예고 장판을 깔고 터지는 순간 벤다 (작위 설계 3.3). 연속이면 벨 때마다 히어로를 다시 조준한다.
	// ScanType = 모양(Sector · Circle · Line), ScanRange = 반지름(Line 은 길이), ScanParam = 각도(Sector) · 폭(Line), ComboSteps = 연속 횟수.
	// 첫 번째 예고는 CastingParam 초, 이어지는 예고는 FollowUpTelegraph 초다.
	public sealed class KnightSlash : BossPatternBehavior
	{
		// 이어지는 베기의 예고 시간 — 돌진(BossDashSlash)의 연속도 같은 값을 쓴다
		public const float FollowUpTelegraph = 0.55f;

		private Vector2 _dir;
		private float _impactAt;
		private int _remaining;

		protected override void OnPatternStart()
		{
			_remaining = Mathf.Max(1, _row.ComboSteps);
			aim(_telegraph);
		}

		protected override bool OnPatternTick(float dt)
		{
			if (_elapsed < _impactAt)
			{
				return false;
			}

			PlayImpactMotion();
			playSlashVfx();
			_remaining--;
			if (_remaining <= 0)
			{
				return true;
			}

			aim(FollowUpTelegraph);
			return false;
		}

		private void aim(float duration)
		{
			_dir = DirectionTo(FindTarget());
			_caster.Mover.SetFacing(_dir);
			_impactAt = _elapsed + duration;

			SpawnTelegraph(_row.EffectID_01, getShape(), _caster.HitCenter, _dir, _row.ScanRange, _row.ScanParam, duration);
		}

		private BossTelegraphField.Shape getShape()
		{
			if (_row.ScanType == SkillScanTypes.Circle)
			{
				return BossTelegraphField.Shape.Circle;
			}

			return (_row.ScanType == SkillScanTypes.Line) ? BossTelegraphField.Shape.Rect : BossTelegraphField.Shape.Sector;
		}

		private void playSlashVfx()
		{
			if (string.IsNullOrEmpty(_row.SkillVFX) == true)
			{
				return;
			}

			float angle = Mathf.Atan2(_dir.y, _dir.x) * Mathf.Rad2Deg;
			Vector2 center = _caster.HitCenter;
			VFXManager.Instance.PlayOneShot(_row.SkillVFX, new Vector3(center.x, center.y, _caster.transform.position.z), Quaternion.Euler(0f, 0f, angle));
		}
	}
}
