namespace ProjectOne.Shared
{
	// 특성 패킷 (특성 설계 7장).

	// 특성 저장 — 점수 넣기 · 초기화를 묶은 최종 상태. 서버가 TalentRules 로 검증한다.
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
