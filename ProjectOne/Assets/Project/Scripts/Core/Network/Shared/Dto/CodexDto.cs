using System.Collections.Generic;

namespace ProjectOne.Shared
{
	// 도감 저장 DTO — 서버-클라 공유 영속 스키마 (USER_CODEX, 도감 설계 7.2).
	//
	// 몬스터 등록은 처치 수 1 이상이다 — 따로 저장하지 않는다.
	// 장비 등록 집합은 장비가 들어오는 모든 경로가 이미 저장하는 InventoryDto.codexEquipments 에 있다.
	[System.Serializable]
	public class CodexDto
	{
		// 처치한 몬스터만 싣는다. 순서는 의미 없다.
		public List<CodexKillDto> kills = new List<CodexKillDto>();

		// 등록 보상을 받은 장비 행(Equipment.ID)
		public List<int> claimedEquipments = new List<int>();

		// 받은 완성 보너스(CodexCompletion.ID) — 받은 것만 스탯에 들어간다
		public List<int> completions = new List<int>();
	}

	// 몬스터 1종의 누적 처치 수와 수령 기록.
	[System.Serializable]
	public class CodexKillDto
	{
		public int monsterId;
		public int count;
		public bool registerClaimed;	// 등록 보상을 받았는가
		public int claimedStep;			// 받은 처치 단계(0 = 없음, 최대 CodexRules.MaxStep)
	}
}
