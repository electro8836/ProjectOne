namespace ProjectOne.Shared
{
	// 펫·외형 패킷 — 펫 강화·승급, 펫 장착 + 코스튬 착용 저장. 판정·비용은 서버가 PetRules 로 직접 한다.

	[System.Serializable]
	public class PetPromoteRequest
	{
		public int petId;
	}

	// 승급 응답 — 펫은 서버 최종 상태(level·grade), 재화는 차감량만 준다(EquipmentGrowthResponse 와 같은 이유).
	[System.Serializable]
	public class PetGrowthResponse : ServerResponse
	{
		public PetEntryDto pet;
		public CurrencyAmountDto[] spent;
	}

	// 펫 장착 + 코스튬 착용 저장 — 재화가 없는 "보이는 상태"라 화면 닫기·앱 일시정지 때 묶어 보낸다. 0 = 해제.
	[System.Serializable]
	public class SaveAppearanceRequest
	{
		public int equippedPetId;
		public int costumeWeaponId;
		public int costumeBodyId;
	}

	[System.Serializable]
	public class SaveAppearanceResponse : ServerResponse
	{
	}
}
