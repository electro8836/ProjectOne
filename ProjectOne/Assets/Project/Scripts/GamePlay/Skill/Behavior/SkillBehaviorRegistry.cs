using System;
using System.Collections.Generic;
using EDT;

namespace ProjectOne.Skill
{
	// 코드 스킬(ISkillBehavior) 생성 registry — 스킬 ID 와 실행 로직을 명시적으로 매핑한다.
	// 리플렉션(Type.GetType by-name)을 대체 — 리네임/IL2CPP 스트리핑에 안전하고, 누락이 등록 시점에 드러난다.
	// 등록 안 된 스킬은 null → SkillExecutor 가 데이터 스킬(테이블 효과) 경로로 처리한다.
	public static class SkillBehaviorRegistry
	{
		// registry 표는 "콜백 등록"이 아니라 "데이터 선언"이며 액션 조합은 메서드 그룹화가 불가능 → 인라인 델리게이트 사용.
		static readonly Dictionary<EDT.Skill, Func<ISkillBehavior>> _factories = new Dictionary<EDT.Skill, Func<ISkillBehavior>>
		{
			{ EDT.Skill.Skill_SummonSpark_Attack, () => new Skill_SummonSpark_Attack() },
			{ EDT.Skill.Skill_Common_Charge, () => new SkillDash() },

			// 단검 특수기 — 질주(가까운 적에게 달려들어 평타) · 관통 돌진(경로의 적을 꿰뚫고 지나감) · 성광(정예 · 보스 5연타 빛기둥)
			{ EDT.Skill.Skill_Dagger_Sp_Rush, () => new SkillDash() },
			{ EDT.Skill.Skill_Dagger_Sp_Pierce, () => new SkillDashAttack() },
			{ EDT.Skill.Skill_Dagger_Sp_Radiance, () => new SkillRadiance() },

			// 대검 특수기 — 절단(적 위치 무작위 각도 직사각형)
			{ EDT.Skill.Skill_GreatSword_Sp_Sever, () => new SkillRectSlash() },

			// 타락한 왕 (월드진행 설계 6.5) — 페이즈별 행은 예고 시간만 다르다
			{ EDT.Skill.Skill_Monster_FallenKing_Dash_P1, () => new BossDashSlash() },
			{ EDT.Skill.Skill_Monster_FallenKing_Dash_P2, () => new BossDashSlash() },
			{ EDT.Skill.Skill_Monster_FallenKing_CurseRain_P1, () => new BossCurseRain() },
			{ EDT.Skill.Skill_Monster_FallenKing_CurseRain_P2, () => new BossCurseRain() },
			{ EDT.Skill.Skill_Monster_FallenKing_Judgment_P1, () => new BossHalfJudgment() },
			{ EDT.Skill.Skill_Monster_FallenKing_Judgment_P2, () => new BossHalfJudgment() },
			{ EDT.Skill.Skill_Monster_FallenKing_ThroneSlam, () => new BossThroneSlam() },
			{ EDT.Skill.Skill_Monster_FallenKing_ChaseBrand, () => new BossChaseBrand() },
		};

		// 접근 스킬 — 적에게 다가가 치는 스킬. 히어로 자동전투가 평타 사거리 밖에서도 자기 사거리 기준으로 시전한다.
		static readonly HashSet<EDT.Skill> _approachSkills = new HashSet<EDT.Skill>
		{
			EDT.Skill.Skill_Common_Charge,
		};

		public static bool IsApproachSkill(EDT.Skill id)
		{
			return _approachSkills.Contains(id);
		}

		public static ISkillBehavior Create(EDT.Skill id)
		{
			Func<ISkillBehavior> factory;
			if (_factories.TryGetValue(id, out factory) == false)
			{
				return null;
			}

			return factory();
		}
	}
}
