namespace ProjectOne.Shared
{
	// 룬 패킷 — 슬롯 저장, 강화 묶음, 성급 승급, 소환 (스킬성장 설계 4.6 · 6 · 7장). 판정·비용은 서버가 RuneRules 로 직접 한다.

	// 슬롯의 최종 상태. 값은 Rune.ID, 빈 칸은 0.
	[System.Serializable]
	public class SaveRuneSlotsRequest
	{
		public int[] slots;
	}

	[System.Serializable]
	public class SaveRuneSlotsResponse : ServerResponse
	{
	}

	// 강화 묶음 — 펫 강화(PetEnhanceRequest)와 같은 규칙이다.
	// 서버 강화도가 fromLevel 과 다르면 아무것도 하지 않고 현재 상태를 돌려준다.
	// 같으면 최대 count 회 반복하고, 재화가 모자라거나 상한에 닿으면 그 자리에서 멈춘다(부분 적용).
	[System.Serializable]
	public class RuneLevelUpRequest
	{
		public int runeId;
		public int fromLevel;
		public int count;
	}

	[System.Serializable]
	public class RunePromoteRequest
	{
		public int runeId;
	}

	// 강화·승급 공용 응답 — 룬은 서버 최종 상태, 재화는 차감량만 준다(PetGrowthResponse 와 같은 이유).
	[System.Serializable]
	public class RuneGrowthResponse : ServerResponse
	{
		public OwnedRuneDto rune;
		public CurrencyAmountDto[] spent;
	}

	// 소환 — count 는 1 또는 10. 소환권이 count 장 이상이면 소환권을, 아니면 다이아를 쓴다.
	[System.Serializable]
	public class RuneSummonRequest
	{
		public int count;
	}

	// 소환 결과 — 뽑힌 룬 ID(순서대로)와 재화 차감량. 클라는 같은 규칙(ApplyGrant)으로 직접 더한다
	[System.Serializable]
	public class RuneSummonResponse : ServerResponse
	{
		public int[] runeIds;
		public CurrencyAmountDto[] spent;
	}
}
