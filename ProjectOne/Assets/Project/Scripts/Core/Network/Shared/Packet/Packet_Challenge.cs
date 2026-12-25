namespace ProjectOne.Shared
{
	// 증명의 전장 · 콜로세움 · 룬석 광산 패킷 — 시작 · 종료 · 소탕 (도전콘텐츠 설계 8장).

	[System.Serializable]
	public class ChallengeStartRequest
	{
		public int challengeId;
		public int stage;
	}

	[System.Serializable]
	public class ChallengeStartResponse : ServerResponse
	{
		public ChallengeRunDto run;
	}

	// 판 종료 — 클리어면 드랍 지급 · 횟수 · 기록 · 다음 단계를 한 번에 처리하고, 실패면 판만 닫는다. 처치 수는 보내지 않는다.
	[System.Serializable]
	public class ChallengeSettleRequest
	{
		public int runId;
		public bool cleared;
		public int elapsedMs;
	}

	[System.Serializable]
	public class ChallengeSettleResponse : ServerResponse
	{
		public ChallengeRecordDto record;
		public bool newRecord;		// 최고 단계의 시간을 줄였다(처음 깬 단계 포함)
		public GrantedRewardDto[] rewards;
		public EquipmentInstanceDto[] equipments;
	}

	[System.Serializable]
	public class ChallengeSweepRequest
	{
		public int challengeId;
	}

	[System.Serializable]
	public class ChallengeSweepResponse : ServerResponse
	{
		public ChallengeRecordDto record;
		public GrantedRewardDto[] rewards;
		public EquipmentInstanceDto[] equipments;
	}
}
