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

	// 수호자 조우 승리 — 공략 처치 수를 채운 열린 방을 클리어하고 최초 클리어 보상을 준다. 연결된 방이 열린다.
	// kills 는 아직 정산되지 않은 처치 — 드랍 정리를 기다리지 않고 공략 처치 수 · 게이지 몫만 먼저 쌓는다(보상·경험치는 배치 정산이 준다).
	// deaths 는 아직 반영되지 않은 사냥 중 사망 — 처치 사이 순서대로 게이지를 깎는다.
	[System.Serializable]
	public class FieldRoomClearRequest
	{
		public int roomId;
		public long sessionSeed;
		public FieldKillBatchDto kills;
		public FieldDeathDto[] deaths;
	}

	[System.Serializable]
	public class FieldRoomClearResponse : ServerResponse
	{
		public GrantedRewardDto[] rewards;
		public EquipmentInstanceDto[] equipments;
		public FieldRoomDto[] rooms;			// 클리어한 방과 새로 열린 방
	}

	// 층 보스 재도전 시작 — 첫 처치한 보스 방에서 갱신일마다 1회. [도전] 을 누를 때 그날의 횟수를 쓴다 (월드진행 설계 5.4).
	[System.Serializable]
	public class FieldBossRetryStartRequest
	{
		public int roomId;
	}

	[System.Serializable]
	public class FieldBossRetryStartResponse : ServerResponse
	{
		public int resetDay;				// 횟수를 쓴 갱신일
	}

	// 층 보스 재도전 승리 — 시작한 재도전의 보상(FieldRoom.RetryRewardGroupID)을 한 번 준다.
	[System.Serializable]
	public class FieldBossRetryRequest
	{
		public int roomId;
	}

	[System.Serializable]
	public class FieldBossRetryResponse : ServerResponse
	{
		public GrantedRewardDto[] rewards;
		public EquipmentInstanceDto[] equipments;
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

	// 오프라인 보상 수령 — 받지 않은 시간을 마지막 사냥터 기준으로 계산해 지급하고 비운다 (오프라인보상 설계 3장).
	[System.Serializable]
	public class OfflineClaimRequest
	{
	}

	[System.Serializable]
	public class OfflineClaimResponse : ServerResponse
	{
		public int seconds;						// 계산에 쓴 오프라인 시간(초)
		public int exp;							// 더한 경험치
		public GrantedRewardDto[] rewards;		// 골드 + 바인딩 보상
		public EquipmentInstanceDto[] equipments;
		public int roomId;						// 계산한 사냥터 — 받을 것이 없었으면 0
		public int kills;						// 오프라인 처치 수 — 클라는 이 수로 자기 게이지에 같은 계산을 한다(OfflineRules.CalcBound)
	}

	// 처치 배치 정산 — 어떤 요청이든 본문의 FunctionName.FieldSettleKey 칸에 실려 간다. 서버 진입점이 그 요청보다 먼저 정산한다.
	//   kills  : 드랍 정리가 끝난 처치(없을 수 있다)
	//   visits : 지난 보고 뒤로 들어간 방, 들어간 순서대로 — 방문 기록 · 층의 마지막 방 · 마지막 사냥터 · 제단 발견
	//   deaths : 아직 반영되지 않은 사냥 중 사망
	[System.Serializable]
	public class FieldSettleRequest
	{
		public long sessionSeed;
		public FieldKillBatchDto kills;
		public int[] visits;
		public FieldDeathDto[] deaths;

		// 로그인 전에 보내는 지난 접속의 처치(기기 기록) — 마지막 접속 시각을 바꾸지 않는다. 바꾸면 그 접속의 오프라인 시간이 0 이 된다.
		public bool resume;
	}

	// 사냥 중 사망 1회 — 그 방 게이지 -20%. killIndex 는 사망 때 다음 처치 번호라 그 앞 처치까지 쌓은 뒤에 깎는다.
	// deathIndex 는 세션 안에서 0 부터 이어지는 번호 — 서버가 같은 사망을 두 번 깎지 않게 한다.
	[System.Serializable]
	public class FieldDeathDto
	{
		public int deathIndex;
		public int killIndex;
		public int roomId;
	}

	// 정산 결과 — 정산을 실은 요청의 응답 본문 fieldSettle 칸에 붙어 온다.
	// 실패해도 nextKillIndex 를 채운다 — 클라가 이미 반영된(또는 버려진) 처치를 정리하는 기준이다. 0 이면 처리되지 않았다.
	[System.Serializable]
	public class FieldSettleResult
	{
		public bool success;
		public string error;
		public int nextKillIndex;
		public int nextDeathIndex;
		public int deniedBoxes;				// 게이지가 모자라 주지 않은 상자 수 — 0 이 정상이다
	}

	// 응답 본문에서 정산 결과만 꺼낼 때 쓴다.
	[System.Serializable]
	public class FieldSettleEnvelope
	{
		public FieldSettleResult fieldSettle;
	}

	// 로딩(맵 이동) 시점 — 남은 처치를 정산하고 새 세션(시드·epoch)을 받는다. visits · deaths 는 FieldSettleRequest 와 같다.
	[System.Serializable]
	public class FieldRotateRequest
	{
		public long sessionSeed;
		public FieldKillBatchDto kills;
		public int[] visits;
		public FieldDeathDto[] deaths;
	}

	// 정산이 폐기돼도 success 이고 새 field 가 온다(error 에 폐기 사유).
	[System.Serializable]
	public class FieldRotateResponse : ServerResponse
	{
		public FieldSessionDto field;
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
