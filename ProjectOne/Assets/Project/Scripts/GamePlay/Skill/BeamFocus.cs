using ProjectOne.Unit;

namespace ProjectOne.Skill
{
	// 집속 — 과충전(소총 2티어 장비 스킬)이 거는 상태 (스킬성장 설계 3.4).
	//
	// 집속 버프가 있는 동안 평타 광선이 같은 적을 연속으로 조준하면 중첩이 쌓이고,
	// 그 적에게 주는 평타 피해가 중첩마다 FOCUS_BONUS_PER_STACK 씩 오른다. 다른 적을 조준하면 처음부터 다시 쌓는다.
	// 집속 버프를 가질 수 있는 유닛은 히어로 하나뿐이라 상태를 하나만 둔다.
	public static class BeamFocus
	{
		private static UnitBase _caster;
		private static UnitBase _target;
		private static int _stacks;

		// 평타 광선을 쏠 때 — aim 은 그 광선이 조준한 적(없으면 null).
		public static void OnNormalBeamFired(UnitBase caster, UnitBase aim)
		{
			if (hasFocus(caster) == false || aim == null)
			{
				reset();
				return;
			}

			if (caster == _caster && aim == _target)
			{
				if (_stacks < SkillConstants.FOCUS_MAX_STACK)
				{
					_stacks++;
				}

				return;
			}

			_caster = caster;
			_target = aim;
			_stacks = 0;
		}

		// 평타 피해에 더할 집속 보너스 — 집속 중이고 지금 조준 중인 적일 때만.
		public static float GetBonus(UnitBase caster, UnitBase target)
		{
			if (_stacks == 0 || caster != _caster || target != _target || hasFocus(caster) == false)
			{
				return 0f;
			}

			return _stacks * SkillConstants.FOCUS_BONUS_PER_STACK;
		}

		private static bool hasFocus(UnitBase caster)
		{
			return caster != null && caster.BuffContainer != null && caster.BuffContainer.Has(SkillConstants.FOCUS_BUFF) == true;
		}

		private static void reset()
		{
			_caster = null;
			_target = null;
			_stacks = 0;
		}
	}
}
