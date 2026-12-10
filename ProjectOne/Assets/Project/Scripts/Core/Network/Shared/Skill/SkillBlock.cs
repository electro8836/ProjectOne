namespace ProjectOne.Shared
{
	// 공용 스킬 레벨업이 막힌 이유. 선언 순서가 곧 안내 우선순위다.
	// 버튼 잠금도 실행도 이 판정 하나만 본다 — 두 벌 두면 규칙이 바뀔 때 조용히 갈라진다.
	public enum SkillLevelUpBlock
	{
		None = 0,
		NotOwned,	// 미보유
		MaxLevel,	// 현재 등급의 최대 레벨 — 승급해야 더 올라간다
		NoTable,	// 이 레벨 구간의 CommonSkillGrade 행이 없다(데이터 오류)
		NotEnough	// 스킬 스크롤 부족
	}

	// 공용 스킬 승급이 막힌 이유 (스킬성장 설계 6.2).
	public enum SkillPromoteBlock
	{
		None = 0,
		NotOwned,
		MaxGrade,		// 스킬의 MaxGrade 에 닿았다
		NotMaxLevel,	// 현재 등급의 최대 레벨이 아니다
		NoTable,
		NotEnoughStone,	// 정령석 부족
		NotEnoughCount	// 동일 스킬 수량 부족
	}

	// 슬롯 조작이 막힌 이유.
	public enum SkillSlotBlock
	{
		None = 0,
		InvalidSlot,	// 슬롯 번호가 범위 밖
		NotOwned,		// 보유하지 않은 스킬
		Locked,			// 던전·보스전 안에서는 바꿀 수 없다 (설계 7.2)
		NotUnlocked		// 용병 계급이 아직 열지 않은 칸 (설계 7.4)
	}
}
