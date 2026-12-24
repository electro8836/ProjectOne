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

		// 장비 효과 "주기 방호" — 이 버프가 있는 히어로는 몬스터 투사체 1발을 무효로 하고 버프를 잃는다.
		public const EDT.Buff ARROW_WARD_BUFF = EDT.Buff.BUFF_Eq_ArrowWard;

		// 장비 효과 "주기 방호" — 이 버프가 있는 동안 히어로는 지속 피해를 받지 않는다 (정화 직후).
		public const EDT.Buff DOT_IMMUNE_BUFF = EDT.Buff.BUFF_Eq_Purify;

		// 장비 효과 "급소 표식" — 히어로의 다음 치명이 소모하고 그 피해를 버프 배율(ValueScale)만큼 키운다.
		public const EDT.Buff VITAL_MARK_BUFF = EDT.Buff.BUFF_Eq_VitalMark;

		// 체력이 이 비율 이상이면 Stat_HighHpDefRate 가 방어율에 더해진다 (성채 갑주)
		public const float HIGH_HP_RATIO = 0.8f;

		// 신속 특성 연타 — 원래 평타 뒤에 한 번 더 나가기까지의 간격(초, 공속 1 기준)
		public const float REPEAT_SWING_DELAY = 0.12f;

		// 체력 비율이 이 값 이하인 대상에게 Stat_LowHpTargetDamageBonus 가 붙는다 (단검 처형자)
		public const float LOW_HP_TARGET_RATIO = 0.5f;

		// 히어로의 체력 비율이 이 값 이하이면 룬 피의 대가 각성이 받는 피해 증가를 없앤다
		public const float LOW_HP_GUARD_RATIO = 0.5f;
	}
}
