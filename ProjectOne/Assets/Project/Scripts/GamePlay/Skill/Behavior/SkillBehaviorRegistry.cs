using System;
using System.Collections.Generic;
using UnityEngine;
using EDT;

namespace ProjectOne.Skill
{
	// 코드 스킬(ISkillBehavior) 생성 registry — 스킬 ID 와 실행 로직을 명시적으로 매핑한다.
	// 리플렉션(Type.GetType by-name)을 대체 — 리네임/IL2CPP 스트리핑에 안전하고, 누락이 등록 시점에 드러난다.
	// 등록 안 된 스킬은 null → SkillExecutor 가 데이터 스킬(테이블 효과) 경로로 처리한다.
	public static class SkillBehaviorRegistry
	{
		// 들판의 포식자가 부르는 들늑대 (Monster.ID)
		private const int WolfId = 10005;

		// 유적 수호 골렘의 봉인석 (Monster.ID)
		private const int SealStoneId = 31133;

		// 독 웅덩이 — 남는 시간(초)과 색. 붉은 자주색이라 안전 표시(초록)와 헷갈리지 않는다.
		private const float VenomPoolLifetime = 20f;
		static readonly Color _venomPoolColor = new Color(0.62f, 0.08f, 0.45f);

		// 화염 사제의 불길 — 짧게 남는 약한 장판
		private const float PriestFireLifetime = 3f;
		static readonly Color _priestFireColor = new Color(1f, 0.55f, 0.1f);

		// 왕의 처형에서 안전한 자리를 알리는 깃발
		private const string RoyalBannerVfx = "PixelFx_royal-banner";

		// registry 표는 "콜백 등록"이 아니라 "데이터 선언"이며 액션 조합은 메서드 그룹화가 불가능 → 인라인 델리게이트 사용.
		static readonly Dictionary<EDT.Skill, Func<ISkillBehavior>> _factories = new Dictionary<EDT.Skill, Func<ISkillBehavior>>
		{
			{ EDT.Skill.Skill_SummonSpark_Attack, () => new Skill_SummonSpark_Attack() },
			{ EDT.Skill.Skill_Common_Charge, () => new SkillDash() },

			// 무기 특수공격 (지침 4.6) — 차원 가르기(직각 띠 3초) · 환영참(X자) · 공간참(1 · 2 · 3줄 단계) · 바람 칼날(여러 적 각각 3연속)
			{ EDT.Skill.Skill_GreatSword_Sp_Rift, () => new SkillRiftBand() },
			{ EDT.Skill.Skill_Blade_Sp_Phantom, () => new SkillCrossSlash() },
			{ EDT.Skill.Skill_Blade_Sp_Space, () => new SkillSpaceCut() },
			{ EDT.Skill.Skill_Dagger_Sp_WindBlade, () => new SkillWindBlades() },

			// 타락한 왕 (월드진행 설계 6.5) — 페이즈별 행은 예고 시간만 다르다
			{ EDT.Skill.Skill_Monster_FallenKing_Dash_P1, () => new BossDashSlash() },
			{ EDT.Skill.Skill_Monster_FallenKing_Dash_P2, () => new BossDashSlash() },
			{ EDT.Skill.Skill_Monster_FallenKing_CurseRain_P1, () => new BossCurseRain() },
			{ EDT.Skill.Skill_Monster_FallenKing_CurseRain_P2, () => new BossCurseRain() },
			{ EDT.Skill.Skill_Monster_FallenKing_Judgment_P1, () => new BossHalfJudgment() },
			{ EDT.Skill.Skill_Monster_FallenKing_Judgment_P2, () => new BossHalfJudgment() },
			{ EDT.Skill.Skill_Monster_FallenKing_ThroneSlam, () => new BossThroneSlam() },
			{ EDT.Skill.Skill_Monster_FallenKing_ChaseBrand, () => new BossChaseBrand() },
			{ EDT.Skill.Skill_Colosseum_LeapSlam, () => new BossThroneSlam() },
			{ EDT.Skill.Skill_Colosseum_Rush, () => new BossDashSlash() },
			{ EDT.Skill.Skill_Colosseum_CurseRain, () => new BossCurseRain() },

			// 월드 1 몬스터 · 미니 보스 · 지역 보스 (월드진행 설계 5.5)
			{ EDT.Skill.Skill_Monster_GoblinChief_Cleave, () => new KnightSlash() },
			{ EDT.Skill.Skill_Monster_GoblinChief_Slam, () => new KnightSlash() },
			{ EDT.Skill.Skill_Monster_PlainsPredator_Sweep, () => new KnightSlash() },
			{ EDT.Skill.Skill_Monster_PlainsPredator_Leap, () => new BossThroneSlam() },
			{ EDT.Skill.Skill_Monster_PlainsPredator_Howl, () => new BossSummonPack(WolfId, EDT.Buff.BUFF_PlainsPredator_PackFury) },
			{ EDT.Skill.Skill_Monster_Sandworm_Burrow, () => new BossDashSlash(true) },
			{ EDT.Skill.Skill_Monster_BanditCaptain_Rush, () => new BossDashSlash() },
			{ EDT.Skill.Skill_Monster_BanditKing_Rush, () => new BossDashSlash() },
			{ EDT.Skill.Skill_Monster_BanditKing_Cleave, () => new KnightSlash() },
			{ EDT.Skill.Skill_Monster_ScorpionQueen_Claw, () => new KnightSlash() },
			{ EDT.Skill.Skill_Monster_ScorpionQueen_Tail, () => new KnightSlash() },
			{ EDT.Skill.Skill_Monster_ScorpionQueen_Pool, () => new HazardZone(VenomPoolLifetime, _venomPoolColor) },

			{ EDT.Skill.Skill_Monster_SlabSentinel_Slam, () => new KnightSlash() },
			{ EDT.Skill.Skill_Monster_AncientSentinel_Slam, () => new KnightSlash() },
			{ EDT.Skill.Skill_Monster_AncientSentinel_Shatter, () => new KnightSlash() },
			{ EDT.Skill.Skill_Monster_RuinsGolem_Slam, () => new KnightSlash() },
			{ EDT.Skill.Skill_Monster_RuinsGolem_Quake, () => new SafeZoneStrike() },
			{ EDT.Skill.Skill_Monster_RuinsGolem_StoneArmor, () => new BossSummonPack(SealStoneId, EDT.Buff.BUFF_RuinsGolem_StoneArmor, SkillEffect.SE_RuinsGolem_SealBreak_Stun) },

			{ EDT.Skill.Skill_Monster_FlamePriest_Fire, () => new HazardZone(PriestFireLifetime, _priestFireColor) },
			{ EDT.Skill.Skill_Monster_FallenKnight_Rush, () => new BossDashSlash() },
			{ EDT.Skill.Skill_Monster_FallenKnight_Cleave, () => new KnightSlash() },
			{ EDT.Skill.Skill_Monster_FallenCommander_Rush, () => new BossDashSlash() },
			{ EDT.Skill.Skill_Monster_FallenCommander_Cleave, () => new KnightSlash() },
			{ EDT.Skill.Skill_Monster_FallenCommander_Slam, () => new KnightSlash() },
			{ EDT.Skill.Skill_Monster_GuardCaptain_Cleave, () => new KnightSlash() },
			{ EDT.Skill.Skill_Monster_GuardCaptain_Rush, () => new BossDashSlash() },
			{ EDT.Skill.Skill_Monster_GuardCaptain_Shield, () => new ShieldStance() },
			{ EDT.Skill.Skill_Monster_GuardCaptain_Execution, () => new SafeZoneStrike(RoyalBannerVfx) },

			// 승급 시험 기사 (작위 설계 3.3)
			{ EDT.Skill.Skill_Knight_Cleave, () => new KnightSlash() },
			{ EDT.Skill.Skill_Knight_TripleSlash, () => new KnightSlash() },
			{ EDT.Skill.Skill_Knight_Whirl, () => new KnightSlash() },
			{ EDT.Skill.Skill_Knight_GrandSlash, () => new KnightSlash() },
			{ EDT.Skill.Skill_Knight_DashSlash, () => new BossDashSlash() },
			{ EDT.Skill.Skill_Knight_DashChain, () => new BossDashSlash() },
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
