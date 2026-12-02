using System.Collections.Generic;

namespace ProjectOne.Shared
{
	// 보유한 공용 스킬 1종 (스킬성장 설계 9.1).
	// 공용 스킬은 개별 인스턴스가 없다 — 테이블 ID(= 수집품 아이템 ID)를 키로 쓴다.
	[System.Serializable]
	public class OwnedSkillDto
	{
		public int skillId;		// CommonSkill.ID

		// EDT.ItemGradeType — enum 은 int 로 싣는다(기존 DTO 규약)
		public int grade;

		public int level = 1;

		// 중복으로 얻은 수량 — 해금에 쓰인 1개는 세지 않는다. 승급 재료로 빠진다.
		public int count;
	}

	// 공용 스킬 보유·슬롯 저장 DTO.
	// JsonUtility 가 Dictionary 를 다루지 못해 리스트로 편다.
	[System.Serializable]
	public class SkillDto
	{
		public List<OwnedSkillDto> owned = new List<OwnedSkillDto>();

		// 슬롯 4칸 — 값은 CommonSkill.ID, 빈 칸은 0
		public List<int> slots = new List<int>();
	}
}
