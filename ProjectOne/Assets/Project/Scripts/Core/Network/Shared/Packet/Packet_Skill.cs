namespace ProjectOne.Shared
{
	// 공용 스킬 패킷 — 슬롯 저장, 레벨업 묶음, 승급 (스킬성장 설계 6·7장). 판정·비용은 서버가 SkillRules 로 직접 한다.

	// 슬롯 4칸의 최종 상태. 값은 CommonSkill.ID, 빈 칸은 0.
	[System.Serializable]
	public class SaveSkillSlotsRequest
	{
		public int[] slots;
	}

	[System.Serializable]
	public class SaveSkillSlotsResponse : ServerResponse
	{
	}

	// 레벨업 묶음 — 펫 강화(PetEnhanceRequest)와 같은 규칙이다.
	// 서버 레벨이 fromLevel 과 다르면 아무것도 하지 않고 현재 상태를 돌려준다.
	// 같으면 최대 count 회 반복하고, 재화가 모자라거나 상한에 닿으면 그 자리에서 멈춘다(부분 적용).
	[System.Serializable]
	public class SkillLevelUpRequest
	{
		public int skillId;
		public int fromLevel;
		public int count;
	}

	[System.Serializable]
	public class SkillPromoteRequest
	{
		public int skillId;
	}

	// 레벨업·승급 공용 응답 — 스킬은 서버 최종 상태, 재화는 차감량만 준다(PetGrowthResponse 와 같은 이유).
	[System.Serializable]
	public class SkillGrowthResponse : ServerResponse
	{
		public OwnedSkillDto skill;
		public CurrencyAmountDto[] spent;
	}
}
