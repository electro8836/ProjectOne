using System.Collections.Generic;

namespace ProjectOne.Shared
{
	// 용병단 저장 DTO — 서버-클라 공유 영속 스키마 (USER_MERCENARY, 계급 설계 6장).
	// 계급은 MercenaryRank.ID(1 = F … 9 = SSS)다.
	[System.Serializable]
	public class MercenaryDto
	{
		public int rank = MercenaryRules.FirstRank;

		// 의뢰 게시판 슬롯 — 순서가 곧 슬롯 번호다. 빈 칸은 서버가 로그인·보고·교체 때 채운다.
		public List<ContractSlotDto> contracts = new List<ContractSlotDto>();

		// 무료 교체 — swapDay(ResetDay 기준 날짜)가 오늘이 아니면 swapsUsed 는 0 으로 본다.
		public int swapDay;
		public int swapsUsed;

		// 진행 중인 승급 시험 — 입장 때 서버가 발급하고 정산 때 지운다. 없으면 null.
		public MercenaryTrialRunDto trialRun;
	}

	// 승급 시험 1판 — rank 는 시험을 볼 때의 계급(MercenaryTrial.ID)이다.
	[System.Serializable]
	public class MercenaryTrialRunDto
	{
		public int runId;
		public int rank;
		public long startUnixMs;
	}

	// 의뢰 한 칸 — Contract.ID 와 진행도.
	[System.Serializable]
	public class ContractSlotDto
	{
		public int contractId;
		public int progress;
	}
}
