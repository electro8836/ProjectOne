namespace ProjectOne.Shared
{
	// 월드보스 패킷 (월드진행 설계 6.7) — 한 판 = 입장(또는 재소환) 1회 + 정산 1회.

	// 입장 · 재소환 — 서버가 무료 입장 기록과 소환석으로 배수 비용을 낼 수 있는지 확인하고 판을 발급한다. 차감은 처치한 정산에서 한다.
	[System.Serializable]
	public class WorldBossStartRequest
	{
		public int bossId;
		public int multiplier;				// Table_WorldBossMultiplier ID (1 · 3 · 5)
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
	}

	[System.Serializable]
	public class WorldBossSettleResponse : ServerResponse
	{
		public bool cleared;				// 서버가 인정한 처치
		public bool firstKill;				// 이번이 첫 처치라 첫 처치 보상을 같이 받았다
		public WorldBossDto boss;			// 무료 입장을 썼으면 freeDay 가 오늘로 바뀐다
		public CurrencyAmountDto[] spent;	// 처치로 쓴 소환석 (무료 1배면 비어 있다)
		public FieldRoomDto[] rooms;		// 첫 처치로 새로 열린 방(다음 월드 첫 층 시작 방)
		public GrantedRewardDto[] rewards;
		public EquipmentInstanceDto[] equipments;
	}
}
