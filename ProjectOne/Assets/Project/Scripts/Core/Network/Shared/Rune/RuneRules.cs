using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 룬 규칙 중 테이블만 보고 판단하는 부분 (스킬성장 설계 4~7장). 클라·서버 공용.
	//
	// 클라는 버튼 상태·비용 표시와 로컬 선반영에, 서버는 같은 규칙으로 요청을 검증한 뒤 차감·변경하는 데 쓴다.
	// 재화 보유량은 호출자가 넘긴다 — 클라는 로컬 지갑, 서버는 저장값.
	public static class RuneRules
	{
		// 룬 슬롯 — 최대 6칸, 처음엔 4칸. 5·6번째 칸은 용병 계급이 연다 (설계 7.1·7.4)
		public const int SlotCount = 6;
		public const int BaseSlotCount = 4;

		// 성급 범위와 성급당 강화도 상한 (설계 5.3)
		public const int MaxStar = 10;
		public const int LevelPerStar = 10;

		public const EDT.Currency LevelUpCurrency = EDT.Currency.RuneScroll;
		public const EDT.Currency PromoteCurrency = EDT.Currency.RuneStone;

		// 강화 비용 구간 — MaxLevel 오름차순. 태생 등급 행 — 등급별.
		private static List<Table_RuneLevelCost.Row> _tiers;
		private static Dictionary<ItemGradeType, Table_RuneGrade.Row> _grades;

		// ── 테이블 조회 ───────────────────────────────────────────────

		public static Table_Rune.Row Get(int runeId)
		{
			return Table_Rune.Get(runeId);
		}

		public static Table_RuneGrade.Row GetGrade(ItemGradeType grade)
		{
			ensureBuilt();

			Table_RuneGrade.Row row;
			_grades.TryGetValue(grade, out row);
			return row;
		}

		// 성급이 허용하는 강화도 상한 = 성급 × 10
		public static int GetMaxLevel(int star)
		{
			return star * LevelPerStar;
		}

		// 성급의 효과 배율 — 행이 없으면 1
		public static float GetValueScale(int star)
		{
			Table_RuneStar.Row row = Table_RuneStar.Get(star);
			return (row != null) ? row.ValueScale : 1f;
		}

		// level 강화도에서 다음 강화도로 올리는 룬 강화석 수량 (설계 5.4).
		// 비용 구간은 현재 강화도가 정한다 — 구간 행을 누적 구간표로 읽는다.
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
				Table_RuneLevelCost.Row tier = _tiers[i];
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

		// 장착한 룬 1개의 전투력 점수 (전투력 설계 3.4) — 태생 등급 기본 + 강화도 · 성급 가산
		public static int GetBattlePower(int runeId, int level, int star)
		{
			Table_Rune.Row rune = Get(runeId);
			Table_RuneGrade.Row row = (rune != null) ? GetGrade(rune.Grade) : null;
			if (row == null)
			{
				return 0;
			}

			int lv = level > 1 ? level : 1;
			int st = star > 1 ? star : 1;
			return row.BattlePower + row.BattlePowerPerLevel * (lv - 1) + row.BattlePowerPerStar * (st - 1);
		}

		// ── 판정 ──────────────────────────────────────────────────────

		public static RuneLevelUpBlock GetLevelUpBlock(OwnedRuneDto owned, int scrollHave)
		{
			if (owned == null || Get(owned.runeId) == null)
			{
				return RuneLevelUpBlock.NotOwned;
			}

			if (owned.level >= GetMaxLevel(owned.star))
			{
				return RuneLevelUpBlock.MaxLevel;
			}

			int cost;
			if (TryGetLevelUpCost(owned.level, out cost) == false)
			{
				return RuneLevelUpBlock.NoTable;
			}

			if (scrollHave < cost)
			{
				return RuneLevelUpBlock.NotEnough;
			}

			return RuneLevelUpBlock.None;
		}

		public static RunePromoteBlock GetPromoteBlock(OwnedRuneDto owned, int stoneHave)
		{
			if (owned == null || Get(owned.runeId) == null)
			{
				return RunePromoteBlock.NotOwned;
			}

			if (owned.star >= MaxStar)
			{
				return RunePromoteBlock.MaxStar;
			}

			Table_RuneStar.Row row = Table_RuneStar.Get(owned.star);
			if (row == null)
			{
				return RunePromoteBlock.NoTable;
			}

			if (stoneHave < row.PromoteStone)
			{
				return RunePromoteBlock.NotEnoughStone;
			}

			if (owned.count < row.PromoteCount)
			{
				return RunePromoteBlock.NotEnoughCount;
			}

			return RunePromoteBlock.None;
		}

		// ── 상태 변경 (판정 통과 후 호출) ──────────────────────────────

		// 강화도 +1. 차감할 룬 강화석 수량을 돌려준다.
		public static int ApplyLevelUp(OwnedRuneDto owned)
		{
			int cost;
			TryGetLevelUpCost(owned.level, out cost);
			owned.level += 1;
			return cost;
		}

		// 성급 +1, 중복 수량 차감. 차감할 룬 승급석 수량을 돌려준다.
		public static int ApplyPromote(OwnedRuneDto owned)
		{
			Table_RuneStar.Row row = Table_RuneStar.Get(owned.star);
			owned.count -= row.PromoteCount;
			owned.star += 1;
			return row.PromoteStone;
		}

		// 지급 — 처음 얻으면 1성 · 강화도 1로 해금하고, 나머지는 수량에 더한다 (설계 4.3).
		// 새로 해금했으면 true.
		public static bool ApplyGrant(RuneDto dto, int runeId, int amount)
		{
			Table_Rune.Row row = Get(runeId);
			if (dto == null || row == null || amount <= 0)
			{
				return false;
			}

			OwnedRuneDto owned = Find(dto, runeId);
			if (owned != null)
			{
				owned.count += amount;
				return false;
			}

			owned = new OwnedRuneDto();
			owned.runeId = runeId;
			owned.star = 1;
			owned.level = 1;
			owned.count = amount - 1;
			dto.owned.Add(owned);
			return true;
		}

		public static OwnedRuneDto Find(RuneDto dto, int runeId)
		{
			if (dto == null || dto.owned == null)
			{
				return null;
			}

			for (int i = 0; i < dto.owned.Count; i++)
			{
				if (dto.owned[i] != null && dto.owned[i].runeId == runeId)
				{
					return dto.owned[i];
				}
			}

			return null;
		}

		// 계급이 연 칸 수 — MercenaryRank.RuneSlot (설계 7.4). 행이 없으면 기본 칸 수.
		public static int GetUnlockedSlotCount(int mercenaryRank)
		{
			Table_MercenaryRank.Row row = Table_MercenaryRank.Get(mercenaryRank);
			int count = (row != null) ? row.RuneSlot : BaseSlotCount;
			if (count < BaseSlotCount)
			{
				return BaseSlotCount;
			}

			return (count > SlotCount) ? SlotCount : count;
		}

		// 슬롯 최종 상태 검증 (설계 7.3). 유효하면 null, 아니면 사유. 빈 칸(0)은 허용한다.
		// unlockedCount 를 넘는 칸에는 룬이 있으면 안 된다 (설계 7.4).
		public static string ValidateSlots(RuneDto dto, IReadOnlyList<int> slots, int unlockedCount)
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
				int runeId = slots[i];
				if (runeId == 0)
				{
					continue;
				}

				if (Find(dto, runeId) == null)
				{
					return "rune " + runeId + " not owned";
				}

				if (seen.Add(runeId) == false)
				{
					return "duplicated rune " + runeId;
				}
			}

			return null;
		}

		// ── 내부 ──────────────────────────────────────────────────────

		private static void ensureBuilt()
		{
			if (_tiers != null)
			{
				return;
			}

			List<Table_RuneLevelCost.Row> tiers = new List<Table_RuneLevelCost.Row>();
			Dictionary<int, Table_RuneLevelCost.Row>.Enumerator e = Table_RuneLevelCost.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				tiers.Add(e.Current.Value);
			}

			tiers.Sort(compareMaxLevel);

			Dictionary<ItemGradeType, Table_RuneGrade.Row> grades = new Dictionary<ItemGradeType, Table_RuneGrade.Row>();
			Dictionary<int, Table_RuneGrade.Row>.Enumerator g = Table_RuneGrade.All().GetEnumerator();
			while (g.MoveNext() == true)
			{
				grades[g.Current.Value.Grade] = g.Current.Value;
			}

			_grades = grades;
			_tiers = tiers;
		}

		private static int compareMaxLevel(Table_RuneLevelCost.Row a, Table_RuneLevelCost.Row b)
		{
			return a.MaxLevel.CompareTo(b.MaxLevel);
		}
	}
}
