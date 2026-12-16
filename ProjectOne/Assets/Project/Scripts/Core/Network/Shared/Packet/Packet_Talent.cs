namespace ProjectOne.Shared
{
	// 재능 패킷 (재능 설계 10장).

	// 재능 저장 — 노드 활성화 · 초기화 · 계열 선택을 묶은 최종 상태. 서버가 TalentRules 로 검증한다.
	// kills 는 아직 정산되지 않은 처치 — 수확 노드가 방 게이지를 바꾸므로, 바꾸기 전 재능으로 게이지 몫을 먼저 쌓는다.
	// deaths 는 그 사이에 끼인 사냥 중 사망 — 처치와 같은 순서로 깎는다.
	[System.Serializable]
	public class SaveTalentRequest
	{
		public TalentDto talent;
		public long sessionSeed;
		public FieldKillBatchDto kills;
		public FieldDeathDto[] deaths;
	}

	[System.Serializable]
	public class SaveTalentResponse : ServerResponse
	{
	}
}
