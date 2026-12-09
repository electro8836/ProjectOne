namespace ProjectOne.Shared
{
	// 용병단 패킷 — 의뢰 수락 · 포기 · 교체 · 보고, 수배 출현 · 처치, 승급 시험 입장 · 정산.
	// 의뢰 진행도는 서버가 처치 · 제단 정산 때 직접 센다.

	// 받지 않은 의뢰 칸을 받는다. 동시 수락 수를 넘으면 거절한다.
	[System.Serializable]
	public class ContractAcceptRequest
	{
		public int slot;
	}

	[System.Serializable]
	public class ContractAcceptResponse : ServerResponse
	{
		public MercenaryDto mercenary;
	}

	// 받은 의뢰를 포기한다. 받지 않은 상태로 게시판에 남고 진행도는 사라진다.
	[System.Serializable]
	public class ContractAbandonRequest
	{
		public int slot;
	}

	[System.Serializable]
	public class ContractAbandonResponse : ServerResponse
	{
		public MercenaryDto mercenary;
	}

	// 완료한 의뢰 칸(슬롯 번호)을 보고해 보상과 공적을 받는다. 그 칸은 새 의뢰로 채워진다.
	[System.Serializable]
	public class ContractReportRequest
	{
		public int slot;
	}

	[System.Serializable]
	public class ContractReportResponse : ServerResponse
	{
		public MercenaryDto mercenary;				// 새 의뢰가 걸린 게시판
		public int merit;							// 이번 보고로 쌓인 공적
		public GrantedRewardDto[] rewards;			// 스택 아이템·재화
		public EquipmentInstanceDto[] equipments;	// 장비 — 서버가 UID·등급·품질을 확정한 인스턴스
	}

	// 받지 않은 의뢰 칸을 새로 뽑는다. 무료 횟수를 다 썼으면 다이아를 쓴다.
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

	// 수배 몬스터 출현 — 받은 수배 의뢰 칸의 수배 런을 발급한다(계급 설계 4.6).
	[System.Serializable]
	public class ContractBountyStartRequest
	{
		public int slot;
	}

	[System.Serializable]
	public class ContractBountyStartResponse : ServerResponse
	{
		public int runId;
	}

	// 수배 몬스터 처치 — 서버가 런 · 최소 시간 · 정산된 출현 처치 수로 검증해 완료 처리한다.
	// 출현 처치가 아직 정산되지 않았으면 pending 으로 돌려준다 — 클라는 잠시 뒤 다시 보낸다.
	[System.Serializable]
	public class ContractBountySettleRequest
	{
		public int runId;
	}

	[System.Serializable]
	public class ContractBountySettleResponse : ServerResponse
	{
		public bool pending;
		public MercenaryDto mercenary;
	}

	// 승급 시험 입장 — 지금 계급의 시험 런을 발급한다. 누적 공적이 필요 공적 이상이어야 한다(계급 설계 3.1).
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
