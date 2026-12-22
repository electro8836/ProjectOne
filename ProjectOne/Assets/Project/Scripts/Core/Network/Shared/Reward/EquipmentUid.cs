namespace ProjectOne.Shared
{
	// 장비 인스턴스 UID 대역.
	//
	//   [0, 2^32)        — 서버 채번(InventoryDto.nextEquipmentUid). 상점·최초 지급 등
	//   [2^32, 2^62)     — 필드 드랍. (epoch << 32) | (killIndex << 8) | rewardIndex
	//   [2^62, 2^63)     — 균열 드랍. 2^62 | (runId << 22) | 드랍 번호(WorldBossRules.GetDropCode, 22비트)
	//
	// 필드 드랍은 배치 정산이라 클라가 줍는 시점에 UID 가 필요하다. 줍는 순서와 무관하게
	// 클라와 서버가 **각자 같은 값을 계산**하도록 처치 좌표로 UID 를 만든다.
	public static class EquipmentUid
	{
		public const long FieldBase = 1L << 32;

		// 처치 1건에서 나올 수 있는 보상 수 상한(rewardIndex 8비트).
		public const int MaxRewardsPerKill = 256;

		public static long ForFieldDrop(int epoch, int killIndex, int rewardIndex)
		{
			return ((long)epoch << 32) | ((long)killIndex << 8) | (long)rewardIndex;
		}

		// 균열 드랍(통로 처치 · 보물상자 · 보스) — 판 번호 · 드랍 번호. 판이 끝날 때 서버가 같은 값으로 지급한다.
		public const long RiftBase = 1L << 62;

		public static long ForRiftDrop(int runId, int dropCode)
		{
			return RiftBase | ((long)runId << 22) | (long)dropCode;
		}

		// 균열 드랍 장비인가 — 잠근 채로 지급해 자동 분해하지 않는다(균열 설계 7.3).
		public static bool IsRiftDrop(long uid)
		{
			return uid >= RiftBase;
		}

		// 서버 채번 대역 밖(필드 · 균열 드랍)인가
		public static bool IsFieldDrop(long uid)
		{
			return uid >= FieldBase;
		}
	}
}
