using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 공용 스킬 규칙 중 테이블만 보고 판단하는 부분 (스킬성장 설계 4~7장). 클라·서버 공용.
	//
	// 클라는 버튼 상태·비용 표시와 로컬 선반영에, 서버는 같은 규칙으로 요청을 검증한 뒤 차감·변경하는 데 쓴다.
	// 재화 보유량은 호출자가 넘긴다 — 클라는 로컬 지갑, 서버는 저장값.
	public static class SkillRules
	{
		// 공용 스킬 슬롯 — 최대 6칸, 처음엔 4칸. 5·6번째 칸은 용병 계급이 연다 (설계 7.1·7.4)
		public const int SlotCount = 6;
		public const int BaseSlotCount = 4;

		public const EDT.Currency LevelUpCurrency = EDT.Currency.SkillScroll;
		public const EDT.Currency PromoteCurrency = EDT.Currency.SpiritStone;

		// 등급 -> 등급 행. 레벨업 비용 구간은 MaxLevel 오름차순 목록으로 읽는다.
		private static Dictionary<ItemGradeType, Table_CommonSkillGrade.Row> _grades;
		private static List<Table_CommonSkillGrade.Row> _tiers;

		// ── 테이블 조회 ───────────────────────────────────────────────

		public static Table_CommonSkill.Row Get(int skillId)
		{
			return Table_CommonSkill.Get(skillId);
		}

		public static Table_CommonSkillGrade.Row GetGrade(ItemGradeType grade)
		{
			ensureBuilt();

			Table_CommonSkillGrade.Row row;
			_grades.TryGetValue(grade, out row);
			return row;
		}

		// 등급이 허용하는 최대 레벨. 행이 없으면 0.
		public static int GetMaxLevel(ItemGradeType grade)
		{
			Table_CommonSkillGrade.Row row = GetGrade(grade);
			return row != null ? row.MaxLevel : 0;
		}

		// 다음 등급. 신화 다음은 None.
		public static ItemGradeType NextGrade(ItemGradeType grade)
		{
			if (grade == ItemGradeType.None || grade >= ItemGradeType.Mythic)
			{
				return ItemGradeType.None;
			}

			return grade + 1;
		}

		// level 레벨에서 다음 레벨로 올리는 스킬 스크롤 수량 (설계 5.4).
		// 비용 구간은 **등급이 아니라 현재 레벨**이 정한다 — 등급 행을 누적 구간표로 읽는다.
		public static bool TryGetLevelUpCost(int level, out int amount)
		{
			ensureBuilt();

			amount = 0;
			if (level < 1)
			{
				return false;
			}

			int tierFloor = 0;	// 직전 구간의 MaxLevel
			for (int i = 0; i < _tiers.Count; i++)
			{
				Table_CommonSkillGrade.Row tier = _tiers[i];
				if (level > tier.MaxLevel)
				{
					tierFloor = tier.MaxLevel;
					continue;
				}

				int step = level - tierFloor - 1;
				amount = tier.LevelUpCost + tier.LevelUpCostStep * step;
				return amount > 0;
			}

			return false;
		}

		// 장착한 공용 스킬 1개의 전투력 점수 (전투력 설계 3.4).
		public static int GetBattlePower(ItemGradeType grade, int level)
		{
			Table_CommonSkillGrade.Row row = GetGrade(grade);
			if (row == null)
			{
				return 0;
			}

			int lv = level > 1 ? level : 1;
			return row.BattlePower + row.BattlePowerPerLevel * (lv - 1);
		}

		// ── 판정 ──────────────────────────────────────────────────────

		public static SkillLevelUpBlock GetLevelUpBlock(OwnedSkillDto owned, int scrollHave)
		{
			if (owned == null || Get(owned.skillId) == null)
			{
				return SkillLevelUpBlock.NotOwned;
			}

			int maxLevel = GetMaxLevel((ItemGradeType)owned.grade);
			if (maxLevel <= 0)
			{
				return SkillLevelUpBlock.NoTable;
			}

			if (owned.level >= maxLevel)
			{
				return SkillLevelUpBlock.MaxLevel;
			}

			int cost;
			if (TryGetLevelUpCost(owned.level, out cost) == false)
			{
				return SkillLevelUpBlock.NoTable;
			}

			if (scrollHave < cost)
			{
				return SkillLevelUpBlock.NotEnough;
			}

			return SkillLevelUpBlock.None;
		}

		public static SkillPromoteBlock GetPromoteBlock(OwnedSkillDto owned, int stoneHave)
		{
			if (owned == null)
			{
				return SkillPromoteBlock.NotOwned;
			}

			Table_CommonSkill.Row row = Get(owned.skillId);
			if (row == null)
			{
				return SkillPromoteBlock.NotOwned;
			}

			ItemGradeType grade = (ItemGradeType)owned.grade;
			if (grade >= row.MaxGrade || NextGrade(grade) == ItemGradeType.None)
			{
				return SkillPromoteBlock.MaxGrade;
			}

			Table_CommonSkillGrade.Row gradeRow = GetGrade(grade);
			if (gradeRow == null)
			{
				return SkillPromoteBlock.NoTable;
			}

			if (owned.level < gradeRow.MaxLevel)
			{
				return SkillPromoteBlock.NotMaxLevel;
			}

			if (stoneHave < gradeRow.PromoteStone)
			{
				return SkillPromoteBlock.NotEnoughStone;
			}

			if (owned.count < gradeRow.PromoteCount)
			{
				return SkillPromoteBlock.NotEnoughCount;
			}

			return SkillPromoteBlock.None;
		}

		// ── 상태 변경 (판정 통과 후 호출) ──────────────────────────────

		// 레벨 +1. 차감할 스크롤 수량을 돌려준다.
		public static int ApplyLevelUp(OwnedSkillDto owned)
		{
			int cost;
			TryGetLevelUpCost(owned.level, out cost);
			owned.level += 1;
			return cost;
		}

		// 등급 +1, 동일 스킬 수량 차감. 차감할 정령석 수량을 돌려준다.
		public static int ApplyPromote(OwnedSkillDto owned)
		{
			ItemGradeType grade = (ItemGradeType)owned.grade;
			Table_CommonSkillGrade.Row gradeRow = GetGrade(grade);
			owned.count -= gradeRow.PromoteCount;
			owned.grade = (int)NextGrade(grade);
			return gradeRow.PromoteStone;
		}

		// 지급 — 처음 얻으면 시작 등급·1레벨로 해금하고, 나머지는 수량에 더한다 (설계 4.3).
		// 새로 해금했으면 true.
		public static bool ApplyGrant(SkillDto dto, int skillId, int amount)
		{
			Table_CommonSkill.Row row = Get(skillId);
			if (dto == null || row == null || amount <= 0)
			{
				return false;
			}

			OwnedSkillDto owned = Find(dto, skillId);
			if (owned != null)
			{
				owned.count += amount;
				return false;
			}

			owned = new OwnedSkillDto();
			owned.skillId = skillId;
			owned.grade = (int)row.Grade;
			owned.level = 1;
			owned.count = amount - 1;
			dto.owned.Add(owned);
			return true;
		}

		public static OwnedSkillDto Find(SkillDto dto, int skillId)
		{
			if (dto == null || dto.owned == null)
			{
				return null;
			}

			for (int i = 0; i < dto.owned.Count; i++)
			{
				if (dto.owned[i] != null && dto.owned[i].skillId == skillId)
				{
					return dto.owned[i];
				}
			}

			return null;
		}

		// 계급이 연 칸 수 — MercenaryRank.SkillSlot (설계 7.4). 행이 없으면 기본 칸 수.
		public static int GetUnlockedSlotCount(int mercenaryRank)
		{
			Table_MercenaryRank.Row row = Table_MercenaryRank.Get(mercenaryRank);
			int count = (row != null) ? row.SkillSlot : BaseSlotCount;
			if (count < BaseSlotCount)
			{
				return BaseSlotCount;
			}

			return (count > SlotCount) ? SlotCount : count;
		}

		// 슬롯 최종 상태 검증 (설계 7.3). 유효하면 null, 아니면 사유. 빈 칸(0)은 허용한다.
		// unlockedCount 를 넘는 칸에는 스킬이 있으면 안 된다 (설계 7.4).
		public static string ValidateSlots(SkillDto dto, IReadOnlyList<int> slots, int unlockedCount)
		{
			if (slots == null)
			{
				return "slots missing";
			}

			if (slots.Count > SlotCount)
			{
				return "too many slots " + slots.Count;
			}

			for (int i = unlockedCount; i < slots.Count; i++)
			{
				if (slots[i] != 0)
				{
					return "slot " + i + " not unlocked";
				}
			}

			HashSet<int> seen = new HashSet<int>();
			for (int i = 0; i < slots.Count; i++)
			{
				int skillId = slots[i];
				if (skillId == 0)
				{
					continue;
				}

				if (Find(dto, skillId) == null)
				{
					return "skill " + skillId + " not owned";
				}

				if (seen.Add(skillId) == false)
				{
					return "duplicated skill " + skillId;
				}
			}

			return null;
		}

		// ── 내부 ──────────────────────────────────────────────────────

		private static void ensureBuilt()
		{
			if (_grades != null)
			{
				return;
			}

			Dictionary<ItemGradeType, Table_CommonSkillGrade.Row> grades = new Dictionary<ItemGradeType, Table_CommonSkillGrade.Row>();
			List<Table_CommonSkillGrade.Row> tiers = new List<Table_CommonSkillGrade.Row>();
			Dictionary<int, Table_CommonSkillGrade.Row>.Enumerator e = Table_CommonSkillGrade.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_CommonSkillGrade.Row row = e.Current.Value;
				if (row.Grade == ItemGradeType.None)
				{
					continue;
				}

				grades[row.Grade] = row;
				tiers.Add(row);
			}

			tiers.Sort(compareMaxLevel);
			_tiers = tiers;
			_grades = grades;
		}

		private static int compareMaxLevel(Table_CommonSkillGrade.Row a, Table_CommonSkillGrade.Row b)
		{
			return a.MaxLevel.CompareTo(b.MaxLevel);
		}
	}
}
