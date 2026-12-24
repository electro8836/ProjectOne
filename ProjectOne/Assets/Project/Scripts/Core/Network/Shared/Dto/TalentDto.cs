using System.Collections.Generic;

namespace ProjectOne.Shared
{
	// 특성 저장 DTO — 서버-클라 공유 영속 스키마 (USER_TALENT, 특성 설계 6.3).
	//
	// 남은 특성 포인트는 저장하지 않는다 — 캐릭터 레벨에서 계산한다 (TalentRules).
	[System.Serializable]
	public class TalentDto
	{
		// 특성마다 넣은 점수. 넣지 않은 특성은 싣지 않는다. 순서는 의미 없다.
		public List<TraitPointDto> traits = new List<TraitPointDto>();
	}

	// 특성 하나(TalentTrait.ID)에 넣은 점수.
	[System.Serializable]
	public class TraitPointDto
	{
		public int id;
		public int point;
	}
}
