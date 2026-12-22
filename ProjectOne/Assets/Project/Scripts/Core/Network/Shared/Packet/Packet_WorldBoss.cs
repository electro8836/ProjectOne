namespace ProjectOne.Shared
{
	// 월드보스 패킷 (균열 설계 9장) — 한 판 = 입장 1회 + (보스를 쓰러뜨렸으면 처치 판정 1회) + 정산 1회.
	// 보상은 판 안에서 바닥에 떨어진 것 가운데 주운 것뿐이다. 정산이 주운 드랍 번호를 받아 같은 시드로 다시 굴려 지급한다.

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

	// 보스 처치 판정 — 경과 시간은 서버가 자기 시계로 잰다. 인정되면 하루 첫 처치 · 소환석 · 첫 처치 · 기록을 이때 정하고,
	// 보스 보상은 클라이언트가 같은 판정으로 굴려 바닥에 떨어뜨린다(WorldBossRules.RollBoss). 지급은 정산이 한다.
	[System.Serializable]
	public class WorldBossKillRequest
	{
		public int runId;
	}

	[System.Serializable]
	public class WorldBossKillResponse : ServerResponse
	{
		public bool cleared;				// 서버가 인정한 처치
		public bool daily;					// 하루 첫 처치 보상(소환석 포함)으로 굴리는 판
		public bool firstKill;				// 이번이 첫 처치라 첫 처치 보상을 같이 굴린다
		public long elapsedMs;				// 서버가 잰 걸린 시간(판 시작부터)
		public bool newRecord;				// 이 판으로 옵션 기록을 갱신했다
		public WorldBossDto boss;			// 하루 첫 처치 보상을 쓰면 freeDay 가 오늘로 바뀐다
		public CurrencyAmountDto[] spent;	// 처치로 쓴 소환석 (소환석 판이 아니면 비어 있다)
		public FieldRoomDto[] rooms;		// 첫 처치로 새로 열린 방(다음 월드 첫 층 시작 방)
	}

	// 판 종료 — 나가거나 다시 열 때, 쓰러져 판이 닫힐 때 한 번. 주운 것만 지급한다(통로 처치 · 보물상자 · 보스).
	// 통로 처치 경험치는 주운 것과 상관없이 칸별 처치 수로 준다.
	[System.Serializable]
	public class WorldBossSettleRequest
	{
		public int runId;
		public int chests;					// 통로에서 연 보물상자 수 — 판의 상자 수를 넘으면 서버가 깎는다
		public int[] kills;					// 통로 처치 칸(등급 × 연쇄 구간)마다 처치 수 (WorldBossRules.KillSlotCount)
		public int[] picked;				// 주운 드랍 번호 (WorldBossRules.GetDropCode)
		public int goldBonusPermille;		// 통로에 들어설 때의 Stat_GoldDropBonus (‰)
		public int expBonusPermille;		// 통로에 들어설 때의 Stat_ExpBonus (‰)
	}

	// 지급한 것은 클라이언트가 주울 때 이미 받았다 — 응답에는 싣지 않는다.
	[System.Serializable]
	public class WorldBossSettleResponse : ServerResponse
	{
	}
}
