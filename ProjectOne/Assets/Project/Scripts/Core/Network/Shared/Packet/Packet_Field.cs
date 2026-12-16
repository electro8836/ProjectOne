namespace ProjectOne.Shared
{
	// 필드 처치 배치 정산 패킷.

	// 처치 1건. 서버는 (세션 시드, killIndex, monsterId) 로 같은 추첨을 재현하고 pickedMask 의 보상만 지급한다.
	// 보낼 때는 FieldKillBatch 가 FieldKillBatchDto 로 묶는다.
	public class FieldKillDto
	{
		public int killIndex;
		public int monsterId;
		public int level;
		public int spawnRewardGroupId;		// MonsterSpawn.RewardGroupID (지역 드랍, 0 = 없음)
		public int expBonusPermille;		// 처치 시점의 Stat_ExpBonus (‰)
		public int goldBonusPermille;		// 처치 시점의 Stat_GoldDropBonus (‰)
		public int roomId;					// 처치한 필드 방(Table_FieldRoom ID, 0 = 방 밖) — 방 게이지가 쌓인다

		public long pickedMask;				// 획득한 보상 인덱스 비트(추첨 결과 순서 기준)

		public int boxCount;				// 이 처치에서 연 게이지 상자 수 (FieldBoxRules)
		public int boxDay;					// 상자를 연 갱신일(ResetDay) — 방 변이 배율의 기준
	}

	// 처치 묶음 — 연속된 처치를 한 번에 보내고 기기에 저장하는 형식 (FieldKillBatch).
	[System.Serializable]
	public class FieldKillBatchDto
	{
		public int startIndex;				// 첫 처치의 killIndex
		public FieldKillGroupDto[] groups;	// 서로 다른 처치 조합
		public int[] groupIndexes;			// 처치마다 groups 번호
		public long[] pickedMasks;			// 처치마다 획득한 보상 비트
		public FieldKillBoxDto[] boxes;		// 상자를 연 처치만
	}

	[System.Serializable]
	public class FieldKillGroupDto
	{
		public int monsterId;
		public int level;
		public int spawnRewardGroupId;
		public int expBonusPermille;
		public int goldBonusPermille;
		public int roomId;
	}

	[System.Serializable]
	public class FieldKillBoxDto
	{
		public int killIndex;
		public int count;
		public int day;
	}

	// 필드보스 처치 — 처치 즉시 서버가 하루 1회 제한을 확인하고 경험치·보상을 지급한다(배치 정산에서 빠진다).
	[System.Serializable]
	public class FieldBossKillRequest
	{
		public int fieldId;					// Table_Field ID — 같은 보스라도 필드마다 하루 1회
		public int spawnId;					// MonsterSpawn 행 ID (RespawnType.DailyReset)
		public int monsterId;
		public int level;
		public int expBonusPermille;
		public int goldBonusPermille;
	}

	[System.Serializable]
	public class FieldBossKillResponse : ServerResponse
	{
		public CharacterDto character;			// 정산 후 캐릭터 경험치(서버값) — 경험치 권위값
		public GrantedRewardDto[] rewards;
		public EquipmentInstanceDto[] equipments;
		public FieldBossKillDto kill;			// 저장된 처치 기록 — 리스폰 판정에 반영한다
	}

	// 보스소환석 사용 — 오늘 처치한 보스의 처치 기록을 지워 즉시 리스폰시킨다.
	[System.Serializable]
	public class BossSummonRequest
	{
		public int fieldId;					// Table_Field ID — 히어로가 있는 필드
		public int spawnId;					// MonsterSpawn 행 ID (RespawnType.DailyReset)
		public int itemId;					// 사용한 소모품 (ConsumeEffect.BossSummon)
	}

	[System.Serializable]
	public class BossSummonResponse : ServerResponse
	{
		public int fieldId;
		public int spawnId;
	}

	// 방 입장 — 문 이동·순간이동·층 입장. 방문 기록과 층의 마지막 방을 남긴다.
	[System.Serializable]
	public class FieldRoomEnterRequest
	{
		public int roomId;
	}

	[System.Serializable]
	public class FieldRoomEnterResponse : ServerResponse
	{
		public FieldRoomDto room;
	}

	// 수호자 조우 승리 — 공략 처치 수를 채운 열린 방을 클리어하고 최초 클리어 보상을 준다. 연결된 방이 열린다.
	// kills 는 아직 정산되지 않은 처치 — 드랍 정리를 기다리지 않고 공략 처치 수 · 게이지 몫만 먼저 쌓는다(보상·경험치는 배치 정산이 준다).
	[System.Serializable]
	public class FieldRoomClearRequest
	{
		public int roomId;
		public long sessionSeed;
		public FieldKillBatchDto kills;
	}

	[System.Serializable]
	public class FieldRoomClearResponse : ServerResponse
	{
		public GrantedRewardDto[] rewards;
		public EquipmentInstanceDto[] equipments;
		public FieldRoomDto[] rooms;			// 클리어한 방과 새로 열린 방
	}

	// 층 완주 보상 — 층의 모든 방을 클리어했으면 층마다 1회(Field.CompleteRewardGroupID).
	[System.Serializable]
	public class FieldFloorRewardRequest
	{
		public int fieldId;
	}

	[System.Serializable]
	public class FieldFloorRewardResponse : ServerResponse
	{
		public GrantedRewardDto[] rewards;
		public EquipmentInstanceDto[] equipments;
	}

	// 실패 — 클리어 전 방이면 공략을 처음부터, 클리어한 방(사냥 중 사망)이면 게이지 -20%. 비율로 깎으므로 그 전 처치의 게이지를 먼저 쌓는다(kills).
	[System.Serializable]
	public class FieldRoomFailRequest
	{
		public int roomId;
		public long sessionSeed;
		public FieldKillBatchDto kills;
	}

	[System.Serializable]
	public class FieldRoomFailResponse : ServerResponse
	{
		public FieldRoomDto room;
	}

	[System.Serializable]
	public class FieldSettleRequest
	{
		public long sessionSeed;
		public FieldKillBatchDto kills;
	}

	// 로딩(맵 이동) 시점 — 남은 처치를 정산하고 새 세션(시드·epoch)을 받는다.
	[System.Serializable]
	public class FieldRotateRequest
	{
		public long sessionSeed;
		public FieldKillBatchDto kills;
	}

	// 정산이 폐기돼도 success 이고 새 field 가 온다(error 에 폐기 사유).
	[System.Serializable]
	public class FieldRotateResponse : ServerResponse
	{
		public FieldSessionDto field;
	}

	// 실패해도 nextKillIndex 를 채운다 — 클라가 이미 반영된(또는 버려진) 처치를 정리하는 기준이다.
	[System.Serializable]
	public class FieldSettleResponse : ServerResponse
	{
		public int nextKillIndex;
		public int deniedBoxes;				// 게이지가 모자라 주지 않은 상자 수 — 0 이 정상이다
	}

	// 제단 활성화 — 열린 단계 중 하나를 골라 인장 1개를 쓰고 판을 받는다 (월드진행 설계 10.2).
	[System.Serializable]
	public class FieldAltarStartRequest
	{
		public int altarId;
		public int stage;
	}

	[System.Serializable]
	public class FieldAltarStartResponse : ServerResponse
	{
		public FieldAltarRunDto run;
		public CurrencyAmountDto[] spent;		// 쓴 인장
	}

	// 제단 판 종료 — 성공 여부는 서버가 규칙(FieldAltarRules.IsSuccess)과 자기 시계로 판정한다.
	[System.Serializable]
	public class FieldAltarSettleRequest
	{
		public int runId;
		public int killCount;				// 판에서 처치한 수 (파괴는 대상 제외)
		public bool targetDestroyed;		// 파괴 — 대상을 부쉈는가
	}

	[System.Serializable]
	public class FieldAltarSettleResponse : ServerResponse
	{
		public bool cleared;				// 판 성공
		public bool newStageOpened;		// 처음 깬 단계라 다음 단계가 열렸다
		public FieldAltarDto altar;
		public GrantedRewardDto[] rewards;
		public EquipmentInstanceDto[] equipments;
	}
}
