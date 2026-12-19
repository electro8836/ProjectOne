using System.Collections.Generic;

namespace ProjectOne.Shared
{
	// 보유한 룬 1종 (스킬성장 설계 9.1).
	// 룬은 개별 인스턴스가 없다 — 테이블 ID(= 수집품 아이템 ID)를 키로 쓴다. 태생 등급은 테이블이 갖는다.
	[System.Serializable]
	public class OwnedRuneDto
	{
		public int runeId;		// Rune.ID

		public int star = 1;	// 성급 1 ~ 10

		public int level = 1;	// 강화도 — 상한은 성급 × 10

		// 중복으로 얻은 수량 — 해금에 쓰인 1개는 세지 않는다. 성급 승급 재료로 빠진다.
		public int count;
	}

	// 룬 보유 · 슬롯 저장 DTO.
	// JsonUtility 가 Dictionary 를 다루지 못해 리스트로 편다.
	[System.Serializable]
	public class RuneDto
	{
		public List<OwnedRuneDto> owned = new List<OwnedRuneDto>();

		// 슬롯 — 값은 Rune.ID, 빈 칸은 0
		public List<int> slots = new List<int>();
	}
}
