namespace ProjectOne.Shared
{
	// 필드 처치 배치 정산 패킷.

	// 처치 1건. 서버는 (세션 시드, killIndex, monsterId) 로 같은 추첨을 재현하고 pickedMask 의 보상만 지급한다.
	[System.Serializable]
	public class FieldKillDto
	{
		public int killIndex;
		public int monsterId;
		public int level;
		public int spawnRewardGroupId;		// MonsterSpawn.RewardGroupID (지역 드랍, 0 = 없음)
		public int expBonusPermille;		// 처치 시점의 Stat_ExpBonus (‰)
		public int goldBonusPermille;		// 처치 시점의 Stat_GoldDropBonus (‰)
		public int stageId;					// 처치한 필드 단계(Table_FieldStage ID, 0 = 필드 밖) — 단계 게이지가 쌓인다

		public long pickedMask;				// 획득한 보상 인덱스 비트(추첨 결과 순서 기준)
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

	// 단계 보상 상자 — 서버 게이지가 한 바퀴 찼으면 상자를 지급하고, 도달한 최고 단계였으면 다음 단계(또는 관문)를 연다.
	// kills 는 아직 정산되지 않은 처치 — 드랍 정리(최대 60초)를 기다리지 않고 게이지 몫만 먼저 쌓는다(보상·경험치는 배치 정산이 준다).
	[System.Serializable]
	public class FieldStageBoxRequest
	{
		public int stageId;
		public long sessionSeed;
		public FieldKillDto[] kills;
	}

	[System.Serializable]
	public class FieldStageBoxResponse : ServerResponse
	{
		public GrantedRewardDto[] rewards;
		public EquipmentInstanceDto[] equipments;
		public FieldRegionDto region;			// 상자 지급 후 지역 진행
		public FieldGaugeDto gauge;				// 남은 게이지(서버값)
	}

	// 보물상자(샛길·이벤트 조각) — 개봉 간격만 검증하고 상자 보상 + 게이지를 준다.
	[System.Serializable]
	public class FieldChestRequest
	{
		public int stageId;
	}

	[System.Serializable]
	public class FieldChestResponse : ServerResponse
	{
		public GrantedRewardDto[] rewards;
		public EquipmentInstanceDto[] equipments;
		public FieldGaugeDto gauge;
	}

	// 관문 보스 첫 처치 — 관문이 열려 있고 아직 깨지 않았을 때만 첫 처치 보상을 주고 다음 지역을 연다.
	[System.Serializable]
	public class FieldGateClearRequest
	{
		public int fieldId;
	}

	[System.Serializable]
	public class FieldGateClearResponse : ServerResponse
	{
		public GrantedRewardDto[] rewards;
		public EquipmentInstanceDto[] equipments;
		public FieldRegionDto[] regions;		// 깬 지역과 새로 열린 지역
	}

	[System.Serializable]
	public class FieldSettleRequest
	{
		public long sessionSeed;
		public FieldKillDto[] kills;
	}

	// 로딩(맵 이동) 시점 — 남은 처치를 정산하고 새 세션(시드·epoch)을 받는다.
	[System.Serializable]
	public class FieldRotateRequest
	{
		public long sessionSeed;
		public FieldKillDto[] kills;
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
	}
}
