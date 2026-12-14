namespace ProjectOne.Shared
{
	// 게이지 상자(바인딩 보상) 추첨 규칙 — 클라가 바로 열어 보여 주고 서버가 같은 값을 재현한다(월드진행 설계 4.3).
	//
	// 상자는 처치 하나에 실린다. 시드와 장비 UID 를 그 처치의 좌표로 정하므로, 처치 정산과 함께 저장된다.
	public static class FieldBoxRules
	{
		// 장비 UID 의 보상 번호 — 0~63 은 처치 드랍이 쓰고 상자는 그 뒤를 이어 쓴다(EquipmentUid).
		public const int FirstRewardIndex = 64;

		// 처치 하나에 실을 수 있는 상자 수 — 게이지 보너스로 한 번에 두 바퀴 이상 찬 경우.
		public const int MaxBoxesPerKill = 8;

		// ordinal — 그 처치에 실린 몇 번째 상자인가. 처치 드랍(몬스터 ID)의 시드와 겹치지 않게 음수를 쓴다.
		public static IRandomSource CreateRandom(long sessionSeed, int killIndex, int roomId, int ordinal)
		{
			return new DeterministicRandom(KillSeed.Derive(sessionSeed, killIndex, -(roomId * MaxBoxesPerKill + ordinal) - 1));
		}
	}
}
