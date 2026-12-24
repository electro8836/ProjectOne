using System.Collections.Generic;

namespace ProjectOne.Shared
{
	// 특성 저장 DTO — 서버-클라 공유 영속 스키마 (USER_TALENT, 특성 설계 9.3).
	//
	// 남은 특성 포인트 · 각인 포인트는 저장하지 않는다 — 캐릭터 레벨과 ClearedQuestId 에서 계산한다 (TalentRules).
	[System.Serializable]
	public class TalentDto
	{
		// 특성마다 넣은 점수. 넣지 않은 특성은 싣지 않는다. 순서는 의미 없다.
		public List<TraitPointDto> traits = new List<TraitPointDto>();

		// 고른 각인 계열(EngraveLine). 0 = 각인 전
		public int line;

		// 각인 보드 활성 노드(TalentNode.ID). 계열을 골랐으면 첫 노드가 반드시 들어 있다.
		public List<int> engraveNodes = new List<int>();
	}

	// 특성 하나(TalentTrait.ID)에 넣은 점수.
	[System.Serializable]
	public class TraitPointDto
	{
		public int id;
		public int point;
	}
}
