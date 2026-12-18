namespace ProjectOne.Skill
{
	// 스킬 시스템의 코드 상수 (설계 15.2).
	// 밸런싱 대상이 아니라 구조가 요구하는 값이므로 테이블에 두지 않는다.
	public static class SkillConstants
	{
		// 애니메이션 재생 속도 클램프. Stat_AtkSpeed 의 Min/Max(상한 증가 포함)를 덮는 범위로 둔다.
		public const float ANIM_SPEED_MIN = 0.1f;
		public const float ANIM_SPEED_MAX = 5.0f;

		// OnLowHP 스킬의 체력 검사 주기(초)
		public const float LOWHP_CHECK_INTERVAL = 0.5f;

		// 주변에 적이 없어 미룬 Aura 스킬을 다시 시도하는 간격(초)
		public const float AURA_RETRY_INTERVAL = 0.5f;

		// ChainEffectIDs 순환 참조 방지 깊이
		public const int CHAIN_DEPTH_LIMIT = 5;

		// 출혈 — 무기와 무관한 공통 상태이상. 출혈 전용 스탯(최대 중첩·피해량·중첩당 평타 피해)이 이 버프를 가리킨다.
		public const EDT.Buff BLEED_BUFF = EDT.Buff.BUFF_Bleed;

		// 장비 효과 "주기 방호" — 이 버프가 있는 히어로는 몬스터 기술 공격 1회의 피해를 Stat_SkillHitGuard 만큼 줄이고 버프를 잃는다.
		public const EDT.Buff EQUIP_GUARD_BUFF = EDT.Buff.BUFF_Eq_Guard;

		// 기술 공격 방호의 상한 — 1회 피해를 완전히 없애지 않는다.
		public const float MAX_SKILL_HIT_GUARD = 0.9f;

		// 체력 비율이 이 값 이하인 대상에게 Stat_LowHpTargetDamageBonus 가 붙는다 (단검 처형자)
		public const float LOW_HP_TARGET_RATIO = 0.5f;

		// 공용 스킬 다중 발사 — 원래 부채꼴이 없는 공격에 갈래를 벌리는 간격(도) (스킬성장 설계 12.4)
		public const float MODULE_SPREAD_ANGLE = 12f;

		// 공용 스킬 다중 발사 — 타격의 잔상 타격이 원래 타격 뒤에 따라붙는 간격(초)
		public const float AFTERIMAGE_INTERVAL = 0.12f;

		// 공용 스킬 모듈 고정값 (스킬성장 설계 12.4, 가안)
		public const float SPLASH_DAMAGE_RATE = 0.5f;		// 충격파 — 주변에 퍼지는 피해 비율
		public const float REPEAT_INTERVAL = 0.12f;			// 연사 — 반복 간격(초)
		public const float ECHO_DELAY = 0.5f;				// 메아리 — 반복 간격(초)
		public const float ECHO_DAMAGE_RATE = 0.5f;			// 메아리 — 반복 피해 비율
		public const float BACKSHOT_SIDE_ANGLE = 90f;		// 사방 발사 — 양옆 방향(도)
		public const float SPLIT_ANGLE = 40f;				// 분열 — 갈래가 벌어지는 각(도)
		public const float SPLIT_DAMAGE_RATE = 0.5f;		// 분열 — 갈래 피해 비율
		public const float SPLIT_SIZE_SCALE = 0.7f;			// 분열 — 갈래 탄 크기 배율
		public const float SPLIT_BEAM_LENGTH_RATE = 0.5f;	// 분열 — 광선 갈래 길이 비율
		public const float HOMING_RANGE = 5f;				// 유도 — 따라갈 적을 찾는 반경
		public const float HOMING_RESCAN_INTERVAL = 0.15f;	// 유도 — 대상 재탐색 간격(초)
		public const float PULL_DURATION = 0.15f;			// 흡인 — 끌려오는 시간(초)
		public const EDT.SkillEffect CHILL_EFFECT = EDT.SkillEffect.SE_Module_Chill_Buff;
		public const EDT.SkillEffect WAVE_EFFECT = EDT.SkillEffect.SE_Module_SwordWave_Projectile;
		public const EDT.Projectile WAVE_PROJECTILE = EDT.Projectile.PJT_Module_SwordWave;
		public const float WAVE_RANGE_SCALE = 0.25f;		// 검기 — 투사체 프리팹 사거리 대비 비율
		public const string SPLASH_VFX = "PixelFx_crit-hit";
	}
}
