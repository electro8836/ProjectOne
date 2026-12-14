namespace ProjectOne.Localizing
{
	// 지원 언어. settings.json 에 숫자로 저장되므로 값을 바꾸지 않는다 — 새 언어는 뒤에 덧붙인다.
	public enum GameLanguage
	{
		None = 0,		// 유저가 아직 고르지 않음 — 기기 언어를 따른다
		Korean = 1,
		Japanese = 2,
		English = 3,
	}
}
