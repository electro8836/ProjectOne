namespace ProjectOne.Shared
{
	// 용병단 패킷 — 의뢰 보고·교체, 승급 시험 입장·정산. 의뢰 진행도는 서버가 처치·제단 정산 때 직접 센다.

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

	// 승급 시험 입장 — 지금 계급의 시험 런을 발급한다. 입장은 무료·무제한이다(계급 설계 3.4).
	[System.Serializable]
	public class MercenaryTrialStartRequest
	{
		public int rank;		// 클라가 아는 지금 계급 — 서버 값과 다르면 거절한다
	}

	[System.Serializable]
	public class MercenaryTrialStartResponse : ServerResponse
	{
		public int runId;
	}

	// 승급 시험 종료 — 클리어면 서버가 제한 시간을 확인하고 계급을 올린다. 실패도 보내 런을 닫는다.
	[System.Serializable]
	public class MercenaryTrialSettleRequest
	{
		public int runId;
		public bool cleared;
	}

	[System.Serializable]
	public class MercenaryTrialSettleResponse : ServerResponse
	{
		public bool promoted;
		public MercenaryDto mercenary;
	}
}
