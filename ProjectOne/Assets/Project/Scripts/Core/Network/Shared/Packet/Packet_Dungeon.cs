namespace ProjectOne.Shared
{
	// 보상 지급 결과 공용 패킷.

	// 서버가 확정한 실제 획득 1건.
	// rewardType = RewardType 정수. Currency 는 itemId=Currency 정수, count=수량.
	[System.Serializable]
	public class GrantedRewardDto
	{
		public int rewardType;
		public int itemId;
		public int count;
		public bool isBonus;
	}
}
