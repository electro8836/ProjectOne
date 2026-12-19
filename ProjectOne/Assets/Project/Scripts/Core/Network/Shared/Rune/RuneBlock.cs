namespace ProjectOne.Shared
{
	// 룬 강화가 막힌 이유. 선언 순서가 곧 안내 우선순위다.
	// 버튼 잠금도 실행도 이 판정 하나만 본다 — 두 벌 두면 규칙이 바뀔 때 조용히 갈라진다.
	public enum RuneLevelUpBlock
	{
		None = 0,
		NotOwned,	// 미보유
		MaxLevel,	// 강화도 상한(성급 × 10) — 성급을 올려야 더 올라간다
		NoTable,	// 이 강화도 구간의 RuneLevelCost 행이 없다(데이터 오류)
		NotEnough	// 룬 강화석 부족
	}

	// 룬 성급 승급이 막힌 이유 (스킬성장 설계 6.2).
	public enum RunePromoteBlock
	{
		None = 0,
		NotOwned,
		MaxStar,		// 이미 10성
		NoTable,
		NotEnoughStone,	// 룬 승급석 부족
		NotEnoughCount	// 같은 룬 중복 수량 부족
	}

	// 슬롯 조작이 막힌 이유.
	public enum RuneSlotBlock
	{
		None = 0,
		InvalidSlot,	// 슬롯 번호가 범위 밖
		NotOwned,		// 보유하지 않은 룬
		Locked,			// 보스전 안에서는 바꿀 수 없다 (설계 7.2)
		NotUnlocked		// 용병 계급이 아직 열지 않은 칸 (설계 7.4)
	}
}
