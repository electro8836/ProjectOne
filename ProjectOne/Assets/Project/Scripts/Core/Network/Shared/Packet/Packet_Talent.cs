namespace ProjectOne.Shared
{
	// 특성 패킷 (특성 설계 8장).

	// 특성 저장 — 특성 점수 · 각인 노드 · 초기화 · 계열 선택을 묶은 최종 상태. 서버가 TalentRules 로 검증한다.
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
