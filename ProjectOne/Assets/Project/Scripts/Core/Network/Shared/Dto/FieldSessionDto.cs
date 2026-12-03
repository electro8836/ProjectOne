using System.Collections.Generic;

namespace ProjectOne.Shared
{
	// 필드 처치 배치 정산 세션 (USER_FIELD 저장 + GetUserData 응답).
	//
	// 서버가 로그인마다 seed 를 새로 발급하고 epoch 를 올린다. killIndex 는 세션 안에서 0 부터 단조 증가하며
	// 서버는 nextKillIndex 부터 이어지는 배치만 받는다(재전송·순서 조작 차단).
	[System.Serializable]
	public class FieldSessionDto
	{
		public long seed;
		public int epoch;
		public int nextKillIndex;

		// 마지막 정산 시각(UTC, ms) — 처치 수 상한 검증용. 서버만 쓴다.
		public long lastSettleUnixMs;

		// 필드보스(DailyReset 스폰) 처치 기록 — 같은 (fieldId, spawnId) 는 resetDay 가 바뀌기 전까지 다시 잡을 수 없다.
		public List<FieldBossKillDto> bossKills = new List<FieldBossKillDto>();

		// 지역 진행 — 도달한 최고 단계 · 관문 개방 · 관문 보스 첫 처치 (월드진행 설계 2.1·5장)
		public List<FieldRegionDto> regions = new List<FieldRegionDto>();

		// 단계 게이지 — 정산된 처치로 쌓이고, 한 바퀴(GaugeMax)마다 단계 보상 상자로 바뀐다 (설계 4장)
		public List<FieldGaugeDto> gauges = new List<FieldGaugeDto>();

		// 마지막 보물상자 개봉 시각(UTC, ms) — 개봉 간격 검증용. 서버만 쓴다.
		public long lastChestUnixMs;

		// 이 번호 미만 처치는 게이지가 이미 쌓였다 — 단계 상자 요청이 드랍 정리 전 처치의 게이지를 먼저 반영한다. 서버만 쓴다.
		public int gaugeKillIndex;
	}

	[System.Serializable]
	public class FieldRegionDto
	{
		public int fieldId;
		public int highestStage;		// 도달한 최고 단계(1~10). 0 이면 아직 열리지 않은 지역이다
		public bool gateOpen;			// 10단계 게이지가 처음 다 찼다 — [도전] 버튼이 계속 남는다
		public bool gateCleared;		// 관문 보스 첫 처치 — 다음 지역이 열린다
	}

	[System.Serializable]
	public class FieldGaugeDto
	{
		public int stageId;				// Table_FieldStage ID
		public int points;
	}

	[System.Serializable]
	public class FieldBossKillDto
	{
		public int fieldId;
		public int spawnId;
		public int resetDay;
	}
}
