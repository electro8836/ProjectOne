namespace ProjectOne.Shared
{
	// 도감 패킷 — 등록 · 처치 수는 정산 경로가 같이 쌓고, 여기서는 수령만 한다(도감 설계 5.3).

	// [모두 받기] — 받을 수 있는 등록 보상 · 처치 단계 보상 · 완성 보너스를 서버가 계산해 한 번에 준다.
	[System.Serializable]
	public class CodexClaimRequest
	{
	}

	[System.Serializable]
	public class CodexClaimResponse : ServerResponse
	{
		public CodexDto codex;						// 수령 기록이 반영된 도감
		public int[] completions;					// 이번에 받은 완성 보너스(CodexCompletion.ID)
		public GrantedRewardDto[] rewards;			// 스택 아이템·재화
		public EquipmentInstanceDto[] equipments;	// 장비 — 서버가 UID·등급·품질을 확정한 인스턴스
	}
}
