using System.Collections.Generic;

namespace ProjectOne.Shared
{
	// 용병단 저장 DTO — 서버-클라 공유 영속 스키마 (USER_MERCENARY, 계급 설계 6장).
	// 계급은 MercenaryRank.ID(1 = F … 9 = SSS)다.
	[System.Serializable]
	public class MercenaryDto
	{
		public int rank = MercenaryRules.FirstRank;

		// 누적 공적 — 의뢰 보고로 쌓이고 쓰지 않는다. 승급 시험 도전 조건이다(계급 설계 4.7).
		public int merit;

		// 의뢰 구조 버전 — ContractRules.Version 보다 낮으면 서버가 게시판을 전부 다시 뽑는다.
		public int contractVersion;

		// 의뢰 게시판 슬롯 — 순서가 곧 슬롯 번호다. 빈 칸은 서버가 로그인·보고·교체 때 채운다.
		public List<ContractSlotDto> contracts = new List<ContractSlotDto>();

		// 무료 교체 — swapDay(ResetDay 기준 날짜)가 오늘이 아니면 swapsUsed 는 0 으로 본다.
		public int swapDay;
		public int swapsUsed;

		// 진행 중인 승급 시험 — 입장 때 서버가 발급하고 정산 때 지운다. 없으면 null.
		public MercenaryTrialRunDto trialRun;

		// 진행 중인 수배 — 수배 몬스터가 나올 때 서버가 발급하고 처치 정산 때 닫는다. 없으면 null.
		public ContractBountyRunDto bountyRun;
	}

	// 승급 시험 1판 — rank 는 시험을 볼 때의 계급(MercenaryTrial.ID)이다.
	[System.Serializable]
	public class MercenaryTrialRunDto
	{
		public int runId;
		public int rank;
		public long startUnixMs;
	}

	// 수배 1판 — slot 은 수배 의뢰가 걸린 게시판 칸이다. 닫힌 런은 runId 를 음수로 남긴다.
	[System.Serializable]
	public class ContractBountyRunDto
	{
		public int runId;
		public int slot;
		public long startUnixMs;
	}

	// 의뢰 한 칸 (계급 설계 4장). contractId 0 은 걸 방이 없어 비어 있는 칸이다.
	[System.Serializable]
	public class ContractSlotDto
	{
		public int contractId;			// Contract.ID — 등급 · 종류 · 목표량
		public int roomId;				// 걸린 방 (FieldRoom.ID). 걸린 뒤에는 바뀌지 않는다
		public bool accepted;			// 받은 의뢰만 진행된다
		public int progress;			// 처치 · 제단 수. 수배는 출현 전 처치 수

		// 수배 — 뽑을 때 정해져 카드에 보인다
		public int bountyMonsterId;
		public List<int> bountyTraits = new List<int>();	// MonsterTrait 값
		public bool bountyKilled;
	}
}
