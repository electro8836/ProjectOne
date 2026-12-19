namespace ProjectOne.Shared
{
	// 재능 패킷 (재능 설계 8장).

	// 재능 저장 — 노드 활성화 · 초기화 · 계열 선택을 묶은 최종 상태. 서버가 TalentRules 로 검증한다.
	[System.Serializable]
	public class SaveTalentRequest
	{
		public TalentDto talent;
	}

	[System.Serializable]
	public class SaveTalentResponse : ServerResponse
	{
	}
}
