namespace ProjectOne.Shared
{
	// 레벨 강화 묶음 — 장비(EquipmentEnhance)·펫(PetEnhance)·룬(RuneLevelUp)이 함께 쓴다.
	// 클라가 미리 적용한 강화를 대상별로 모아 요청 하나로 보낸다.

	// 대상 하나의 강화 — key 는 장비 uid · 펫 ID · 룬 ID.
	// 서버 레벨이 fromLevel 과 다르면 그 대상은 바꾸지 않는다.
	// 같으면 최대 count 회 반복하고, 재화가 모자라거나 상한에 닿으면 그 대상은 그 자리에서 멈춘다(부분 적용).
	[System.Serializable]
	public class GrowthStepDto
	{
		public long key;
		public int fromLevel;
		public int count;
	}

	[System.Serializable]
	public class GrowthStepsRequest
	{
		// 요청 하나에 담는 강화 횟수 합계 상한 — 서버 처리 시간을 묶어 둔다. 클라는 이만큼 모이면 바로 보낸다.
		public const int MaxCount = 100;

		public GrowthStepDto[] steps;
	}

	// levels 는 steps 와 같은 순서의 서버 최종 레벨이다. 보유하지 않은 대상은 -1.
	// 재화는 절대값이 아닌 차감량 합계만 준다(EquipmentGrowthResponse 와 같은 이유).
	[System.Serializable]
	public class GrowthStepsResponse : ServerResponse
	{
		public int[] levels;
		public CurrencyAmountDto[] spent;
	}
}
