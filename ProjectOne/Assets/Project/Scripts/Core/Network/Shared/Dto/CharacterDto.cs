namespace ProjectOne.Shared
{
	// 캐릭터 진행 저장 DTO (스킬성장 설계 2장).
	// 레벨은 totalExp 에서 파생된다 — level 은 서버가 경험치를 바꿀 때 함께 쓰는 콘솔 표시용 사본이며 클라는 읽지 않는다.
	[System.Serializable]
	public class CharacterDto
	{
		public int totalExp;
		public int level = 1;
	}
}
