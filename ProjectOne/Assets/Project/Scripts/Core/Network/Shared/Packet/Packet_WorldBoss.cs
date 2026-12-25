namespace ProjectOne.Shared
{
	// 월드보스 패킷 (균열 설계 9장) — 한 판 = 입장 1회 + 정산 1회.
	// 보상은 판 안에서 바닥에 떨어진 것 가운데 주운 것뿐이다. 정산이 주운 드랍 번호를 받아 같은 시드로 다시 굴려 지급한다.

	// 입장 — 서버가 개방 · 옵션 · 소환석 조건을 확인하고 판을 발급한다. 하루 첫 처치 · 첫 처치 여부는 입장 시각으로 정해 판에 적는다.
	// 소환석 차감 · 하루 첫 처치 사용은 처치한 판의 정산에서 한다.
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

	// 판 종료 — 나가거나 다시 열 때, 쓰러져 판이 닫힐 때 한 번. 주운 것만 지급한다(통로 처치 · 보물상자 · 보스).
	// 통로 처치 경험치는 주운 것과 상관없이 칸별 처치 수로 준다.
	// 보스를 쓰러뜨렸으면 처치 시간을 같이 싣는다 — 서버가 시간을 검사해 인정하면 하루 첫 처치 · 소환석 · 첫 처치 · 기록 · 도감을 이때 처리한다.
	[System.Serializable]
	public class WorldBossSettleRequest
	{
		public int runId;
		public int chests;					// 통로에서 연 보물상자 수 — 판의 상자 수를 넘으면 서버가 깎는다
		public int[] kills;					// 통로 처치 칸(등급 × 연쇄 구간)마다 처치 수 (WorldBossRules.KillSlotCount)
		public int[] picked;				// 주운 드랍 번호 (WorldBossRules.GetDropCode)
		public int goldBonusPermille;		// 통로에 들어설 때의 Stat_GoldDropBonus (‰)
		public int expBonusPermille;		// 통로에 들어설 때의 Stat_ExpBonus (‰)
		public bool bossKilled;				// 보스를 쓰러뜨렸다
		public long bossKillMs;				// 판을 시작해 보스를 쓰러뜨리기까지 걸린 시간(클라이언트가 잰 값)
	}

	// 지급한 것은 클라이언트가 주울 때 이미 받았다 — 보상은 싣지 않는다. 처치가 인정된 판이면 바뀐 기록을 돌려준다.
	[System.Serializable]
	public class WorldBossSettleResponse : ServerResponse
	{
		public bool cleared;				// 처치를 인정했다
		public WorldBossDto boss;			// 보스 기록 — 인정되면 하루 첫 처치 사용 · 첫 처치 · 옵션 기록이 반영된 값, 거절됐으면 그대로의 값 (보스를 잡지 않은 판이면 null)
		public CurrencyAmountDto[] spent;	// 쓴 소환석 (소환석 판이 아니면 비어 있다)
		public FieldRoomDto[] rooms;		// 첫 처치로 새로 열린 방(다음 월드 첫 지역 시작 방)
	}
}
