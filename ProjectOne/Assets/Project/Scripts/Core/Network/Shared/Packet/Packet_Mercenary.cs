namespace ProjectOne.Shared
{
	// 작위 패킷 — 승급 시험 입장 · 정산 (작위 설계 3.5).

	// 승급 시험 입장 — 지금 작위의 시험 런을 발급한다. 앞 시험만 깨면 바로 도전할 수 있다(작위 설계 3.1).
	[System.Serializable]
	public class MercenaryTrialStartRequest
	{
		public int rank;		// 클라가 아는 지금 작위 — 서버 값과 다르면 거절한다
	}

	[System.Serializable]
	public class MercenaryTrialStartResponse : ServerResponse
	{
		public int runId;
	}

	// 승급 시험 종료 — 클리어면 서버가 제한 시간을 확인하고 작위를 올린다. 실패도 보내 런을 닫는다.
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
