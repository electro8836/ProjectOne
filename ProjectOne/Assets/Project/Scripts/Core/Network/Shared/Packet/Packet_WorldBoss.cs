namespace ProjectOne.Shared
{
	// 월드보스 패킷 (균열 설계 9장) — 한 판 = 입장 1회 + 정산 1회.

	// 입장 — 서버가 개방 · 옵션 · 소환석 조건을 확인하고 판을 발급한다. 소환석 차감은 처치한 정산에서 한다.
	[System.Serializable]
	public class WorldBossStartRequest
	{
		public int bossId;
		public int[] options;				// 켠 균열 옵션 (Table_RiftOption ID)
		public bool useStone;				// 소환석으로 하루 첫 처치 보상을 한 번 더 받는다
	}

	[System.Serializable]
	public class WorldBossStartResponse : ServerResponse
	{
		public WorldBossRunDto run;
		public WorldBossDto boss;
	}

	// 판 종료 — 승리 여부만 보낸다. 경과 시간은 서버가 자기 시계로 잰다.
	[System.Serializable]
	public class WorldBossSettleRequest
	{
		public int runId;
		public bool victory;
		public int chests;					// 통로에서 연 보물상자 수 — 판의 상자 수를 넘으면 서버가 깎는다
	}

	[System.Serializable]
	public class WorldBossSettleResponse : ServerResponse
	{
		public bool cleared;				// 서버가 인정한 처치
		public bool daily;					// 하루 첫 처치 보상(소환석 포함)을 받은 판
		public bool firstKill;				// 이번이 첫 처치라 첫 처치 보상을 같이 받았다
		public long elapsedMs;				// 서버가 잰 걸린 시간(판 시작부터)
		public bool newRecord;				// 이 판으로 옵션 기록을 갱신했다
		public WorldBossDto boss;			// 하루 첫 처치 보상을 받았으면 freeDay 가 오늘로 바뀐다
		public CurrencyAmountDto[] spent;	// 처치로 쓴 소환석 (소환석 판이 아니면 비어 있다)
		public FieldRoomDto[] rooms;		// 첫 처치로 새로 열린 방(다음 월드 첫 층 시작 방)
		public GrantedRewardDto[] rewards;
		public EquipmentInstanceDto[] equipments;
	}
}
