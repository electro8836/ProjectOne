using UnityEngine;
using ProjectOne.Audio;
using ProjectOne.Unit;
using ProjectOne.Utils;

namespace ProjectOne.Skill
{
	// 방패 태세 — 지금 히어로 쪽으로 방패를 세우고 버틴다. 그동안 정면 피해를 거의 막으므로 뒤로 돌아가 쳐야 한다 (월드진행 설계 5.5 근위대장).
	// CastingParam = 버티는 시간. 막는 각도와 비율은 프리펩의 DirectionalGuard 가 정한다.
	public sealed class ShieldStance : BossPatternBehavior
	{
		private DirectionalGuard _guard;

		protected override void OnPatternStart()
		{
			_caster.Mover.SetFacing(DirectionTo(FindTarget()));
			_guard = _caster.GetComponent<DirectionalGuard>();
			if (_guard == null)
			{
				Debug.LogError($"[ShieldStance] 몬스터 {_caster.GetTableID()} 프리펩에 DirectionalGuard 가 없습니다.");
				return;
			}

			_guard.RaiseLocked();
			if (string.IsNullOrEmpty(_row.SkillVFX) == false)
			{
				VFXManager.Instance.PlayOneShot(_row.SkillVFX, (Vector3)_caster.HitCenter);
			}

			// 버티는 내내 시전 자세를 유지하므로 PlayImpactMotion 대신 소리만 낸다.
			if (string.IsNullOrEmpty(_row.SkillSFX) == false)
			{
				AudioManager.Instance.PlaySFX(_row.SkillSFX);
			}
		}

		protected override bool OnPatternTick(float dt)
		{
			return _guard == null || _elapsed >= _telegraph;
		}

		protected override void OnPatternEnd()
		{
			if (_guard != null)
			{
				_guard.Lower();
			}
		}
	}
}
