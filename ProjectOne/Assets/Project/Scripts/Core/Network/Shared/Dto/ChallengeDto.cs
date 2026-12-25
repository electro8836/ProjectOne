using System.Collections.Generic;

namespace ProjectOne.Shared
{
	// 증명의 전장 · 콜로세움 · 룬석 광산 저장 DTO — 서버-클라 공유 영속 스키마 (USER_CHALLENGE, 도전콘텐츠 설계 8장).
	[System.Serializable]
	public class ChallengeDto
	{
		public List<ChallengeRecordDto> records = new List<ChallengeRecordDto>();

		// 진행 중인 판 — 콘텐츠를 통틀어 하나다. 닫힌 판은 runId 를 음수로 남긴다(다음 번호를 잇기 위해).
		public ChallengeRunDto run;
	}

	// 콘텐츠 하나의 기록 — challengeId 는 Challenge.ID 다.
	[System.Serializable]
	public class ChallengeRecordDto
	{
		public int challengeId;
		public int highestStage;		// 깬 최고 단계. 0 이면 아직 없다
		public int bestTimeMs;			// 최고 단계를 깬 가장 짧은 시간

		// 큰 보상 — day 는 ResetDay, usedCount 는 그날 쓴 횟수(새 단계를 깨면 1 돌아온다).
		public int day;
		public int usedCount;
	}

	// 판 하나 — 큰 보상 판인지는 입장할 때 정한다.
	[System.Serializable]
	public class ChallengeRunDto
	{
		public int runId;
		public int challengeId;
		public int stage;
		public long seed;
		public long startUnixMs;
		public int day;
		public bool isBig;
	}
}
