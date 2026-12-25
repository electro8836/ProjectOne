using UnityEngine;
using EDT;
using ProjectOne.Unit;

namespace ProjectOne.Skill
{
	// 남는 장판 — 히어로가 있던 자리에 한동안 피해를 주는 장판을 깐다 (전갈 여왕의 독 웅덩이).
	// EffectID_01 이 없으면 예고 장판 없이 약한 장판만 깐다 — 꼭 피하지 않아도 되는 일반 몬스터용(화염 사제).
	// CastingParam = 예고 시간. 예고가 다 차면 EffectID_01 이 터지고 그 자리에 장판이 남아 EffectID_02 를 주기마다 건다.
	// ScanParam = 반지름, ComboSteps = 이 시전자가 동시에 남길 수 있는 장판 수(넘치면 오래된 것부터 사라진다).
	public sealed class HazardZone : BossPatternBehavior
	{
		private readonly float _lifetime;
		private readonly Color _color;

		private Vector2 _center;

		public HazardZone(float lifetime, Color color)
		{
			_lifetime = lifetime;
			_color = color;
		}

		protected override void OnPatternStart()
		{
			UnitBase target = FindTarget();
			_center = (target != null) ? target.HitCenter : _caster.HitCenter;
			_caster.Mover.SetFacing(DirectionTo(target));
			if (_row.EffectID_01 != SkillEffect.None)
			{
				SpawnTelegraph(_row.EffectID_01, BossTelegraphField.Shape.Circle, _center, Vector2.right, _row.ScanParam, 0f, _telegraph);
			}
		}

		protected override bool OnPatternTick(float dt)
		{
			if (_elapsed < _telegraph)
			{
				return false;
			}

			PlayImpactMotion();
			HazardField.Spawn(_caster, _skillId, _row.EffectID_02, _center, _row.ScanParam, _lifetime, Mathf.Max(1, _row.ComboSteps), _color);
			return true;
		}
	}
}
