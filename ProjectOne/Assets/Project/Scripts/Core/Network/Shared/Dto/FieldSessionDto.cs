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

		// 처치 수 상한 검증에서 이미 쓴 시간의 끝(UTC, ms) — 정산한 처치 수만큼 앞으로 간다. 서버만 쓴다.
		public long lastSettleUnixMs;

		// 이 번호 미만 처치는 게이지가 이미 쌓였다 — 방 클리어·실패 요청이 드랍 정리 전 처치의 게이지를 먼저 반영한다. 서버만 쓴다.
		public int gaugeKillIndex;

		// 게이지를 먼저 쌓으면서 연 것으로 확인된 상자 — 보상은 그 처치를 정산할 때 준다. 서버만 쓴다.
		public List<FieldAheadBoxDto> aheadBoxes = new List<FieldAheadBoxDto>();

		// 이 번호 미만 사냥 중 사망은 게이지에 반영했다 — 정산에 실려 오는 사망을 두 번 깎지 않게 한다. 세션마다 0 부터. 서버만 쓴다.
		public int nextDeathIndex;

		// 방 진행 — 열렸거나 방문한 방만 담는다. 없는 방은 잠김이다 (월드진행 설계 4장)
		public List<FieldRoomDto> rooms = new List<FieldRoomDto>();

		// 층별 마지막으로 있던 방 — 층에 다시 들어가면 그 방에서 시작한다 (설계 7.3). 층 완주 보상 수령 여부도 여기 둔다.
		public List<FieldFloorDto> floors = new List<FieldFloorDto>();

		// 마지막으로 머문 사냥터(클리어한 방) — 공략 · 수호자 · 층 보스에서 지면 여기서 부활한다 (설계 4.5). 없으면 0.
		public int huntRoomId;

		// 마지막 접속 시각(서버 시각, UTC ms) — 필드 정산 · 세션 교체 · 로그인 때 적는다. 0 이면 아직 없다 (오프라인보상 설계 2.1).
		public long lastSeenUnixMs;

		// 받지 않은 오프라인 시간(초), 최대 OfflineRules.MaxSeconds — 로그인 때 쌓고 OfflineClaim 이 비운다.
		public int offlineSeconds;

		// 발견한 제단과 열린 최고 단계 (설계 10장). 없는 제단은 발견 전이다.
		public List<FieldAltarDto> altars = new List<FieldAltarDto>();

		// 제단 판 — 활성화마다 새로 발급하고 정산하면 settled. 정산 전 판은 다음 활성화가 덮는다(쓴 인장은 유실).
		public int altarRunCounter;
		public FieldAltarRunDto altarRun;

		// 월드보스 (설계 6장) — 보스별 무료 입장 · 첫 처치 기록과 진행 중인 판. 판은 입장 · 재소환마다 새로 발급한다.
		public List<WorldBossDto> worldBosses = new List<WorldBossDto>();
		public int worldBossRunCounter;
		public WorldBossRunDto worldBossRun;
	}

	[System.Serializable]
	public class FieldAheadBoxDto
	{
		public int killIndex;
		public int count;
		public int countPermille;		// 확인 당시의 수량 배율(방 변이·재능)
		public int bonusGroupId;		// 확인 당시의 방 변이 추가 보상 그룹 — 없으면 0
	}

	[System.Serializable]
	public class WorldBossDto
	{
		public int bossId;				// Table_WorldBoss ID
		public int freeDay;				// 하루 첫 처치 보상을 받은 갱신일(ResetDay). 오늘과 다르면 남아 있다
		public bool firstKilled;		// 첫 처치 보상을 받았다
		public int recordOptions;		// 옵션 기록 — 가장 많이 켜고 깬 판의 옵션 수 (균열 설계 5.4)
		public long recordMs;			// 그 판의 걸린 시간(밀리초). 0 이면 기록 없음
	}

	[System.Serializable]
	public class WorldBossRunDto
	{
		public int runId;				// = 발급 당시 worldBossRunCounter
		public int bossId;
		public int[] options;			// 켠 균열 옵션 (Table_RiftOption ID)
		public bool useStone;			// 소환석으로 하루 첫 처치 보상을 한 번 더 받는 판
		public long seed;				// 보상 굴림 시드
		public int chests;				// 통로에 놓인 보물상자 수 (WorldBossRules.GetChestCount)
		public long startUnixMs;
		public int day;					// 입장한 날(ResetDay) — 자정을 넘겨 처치해도 하루 첫 처치 사용은 이 날로 남긴다
		public bool daily;				// 입장 때 정한 하루 첫 처치 판(남아 있었거나 소환석 판) — 처치하면 하루 첫 처치 보상으로 굴린다
		public bool firstKill;			// 입장 때 그 보스를 아직 잡은 적 없다 — 처치하면 첫 처치 보상을 같이 굴린다
		public bool settled;
	}

	[System.Serializable]
	public class FieldAltarDto
	{
		public int altarId;				// Table_FieldAltar ID
		public int openStage;			// 열린 최고 단계 (발견 = 1)
	}

	[System.Serializable]
	public class FieldAltarRunDto
	{
		public int runId;				// = 발급 당시 altarRunCounter
		public int altarId;
		public int stage;
		public long startUnixMs;
		public bool settled;
	}

	public enum FieldRoomState
	{
		Locked = 0,
		Open = 1,		// 문이 열렸고 최초 클리어 전
		Cleared = 2,	// 수호자 조우 승리 — 바인딩 보상 파밍
	}

	[System.Serializable]
	public class FieldRoomDto
	{
		public int roomId;				// Table_FieldRoom ID
		public FieldRoomState state;
		public bool visited;			// 한 번이라도 들어가 봤다 — 지도 공개 + 순간이동
		public int gauge;
		public int clearKills;			// 지금 공략의 처치 수 (클리어 전 방) — 방에 다시 들어오거나 지면 0
	}

	[System.Serializable]
	public class FieldFloorDto
	{
		public int fieldId;
		public int roomId;
		public bool rewarded;			// 층 완주 보상(모든 방 클리어)을 받았다
	}
}
