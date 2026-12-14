using ProjectOne.Localizing;

namespace ProjectOne.Settings
{
	// 게임 옵션의 직렬화 데이터 — JSON 과 1:1 매핑된다. 옵션이 늘면 여기에 public 필드만 추가.
	// 새 필드는 기본값(초기자)을 가지므로, 구버전 JSON 에 없던 필드도 기본값으로 로드된다.
	[System.Serializable]
	public class GameSettingsData
	{
		public bool showPlayerSkillIndicator = true;
		// 내 캐릭터의 기본공격 사거리 원 표시 여부
		public bool showAttackRangeCircle = true;
		// 조이스틱 유동성(floating) 사용 여부 — true 면 누른 위치로 배경이 이동, false 면 고정
		public bool useFloatingJoystick = true;
		// 궁극기 자동 사용 — true 면 히어로 AI 가 전투 중(평타 사거리 안에 적) 궁극기를 쿨타임마다 쓴다
		public bool useUltimateAuto = false;
		// 자동전투 — true 면 조이스틱을 놓은 동안 히어로가 스스로 적에게 다가가고, 방을 비우면 가까운 문으로 간다
		public bool useAutoBattle = true;
		// 피해·회복 숫자와 MISS·BLOCK·BREAK 문구 표시 여부
		public bool showDamageNumbers = true;
		// 카메라 흔들림 사용 여부
		public bool useCameraShake = true;
		// 목표 프레임(30 또는 60)
		public int frameRate = 60;
		// 화면 언어 — None 이면 유저가 고르지 않은 것이라 기기 언어를 따른다
		public GameLanguage language = GameLanguage.None;
	}
}
