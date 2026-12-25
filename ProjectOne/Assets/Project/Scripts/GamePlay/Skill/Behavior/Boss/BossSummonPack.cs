using UnityEngine;
using Cysharp.Threading.Tasks;
using EDT;
using ProjectOne.Unit;

namespace ProjectOne.Skill
{
	// 무리 부르기 — 시전 자세를 취하고 나서 둘레에 졸개를 부르고 자신을 강화한다 (월드진행 설계 5.5).
	// CastingParam = 시전 시간, ComboSteps = 마릿수, ScanParam = 부르는 반지름.
	// EffectID_01 = 자신에게 거는 강화 버프(지속시간이 곧 끝나는 시간), SkillVFX = 강화 동안 두르는 오라.
	// breakEffect 를 주면 부서야 하는 대상(봉인석)이다 — 다 부수면 보스에게 이 효과를 걸고, 강화가 먼저 끝나면 남은 것을 걷는다.
	// 졸개를 다 잡으면 강화가 바로 풀리는 것은 BossPack 이 맡는다 — 이 스킬은 부르고 나면 끝난다.
	public sealed class BossSummonPack : BossPatternBehavior
	{
		private readonly int _monsterId;
		private readonly EDT.Buff _empowerBuff;
		private readonly SkillEffect _breakEffect;

		public BossSummonPack(int monsterId, EDT.Buff empowerBuff, SkillEffect breakEffect = SkillEffect.None)
		{
			_monsterId = monsterId;
			_empowerBuff = empowerBuff;
			_breakEffect = breakEffect;
		}

		protected override void OnPatternStart()
		{
			// 시전하는 동안 풀을 준비해 부르는 순간에 바로 나오게 한다.
			MonsterPoolHub.Instance.GetOrCreatePoolAsync(_monsterId).Forget();
		}

		protected override bool OnPatternTick(float dt)
		{
			if (_elapsed < _telegraph)
			{
				return false;
			}

			PlayImpactMotion();
			ApplyToSelf(_row.EffectID_01);
			BossPack.Summon(_caster, _monsterId, Mathf.Max(1, _row.ComboSteps), _row.ScanParam, _empowerBuff, _breakEffect, _row.SkillVFX);
			return true;
		}
	}
}
