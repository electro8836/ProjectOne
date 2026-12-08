namespace ProjectOne.Shared
{
	// 용병단 패킷 — 의뢰 보고·교체. 진행도는 서버가 처치·제단 정산 때 직접 센다.

	// 완료한 의뢰 칸(슬롯 번호)을 보고해 보상을 받는다. 그 칸은 새 의뢰로 채워진다.
	[System.Serializable]
	public class ContractReportRequest
	{
		public int slot;
	}

	[System.Serializable]
	public class ContractReportResponse : ServerResponse
	{
		public MercenaryDto mercenary;				// 새 의뢰가 걸린 게시판
		public GrantedRewardDto[] rewards;			// 스택 아이템·재화
		public EquipmentInstanceDto[] equipments;	// 장비 — 서버가 UID·등급·품질을 확정한 인스턴스
	}

	// 의뢰 칸을 새로 뽑는다. 무료 횟수를 다 썼으면 다이아를 쓴다.
	[System.Serializable]
	public class ContractSwapRequest
	{
		public int slot;
	}

	[System.Serializable]
	public class ContractSwapResponse : ServerResponse
	{
		public MercenaryDto mercenary;
		public int diaSpent;							// 이번 교체에 쓴 다이아(무료면 0)
	}
}
