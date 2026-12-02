using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 캐릭터 레벨 규칙 (스킬성장 설계 2장). 클라·서버 공용.
	//
	// 레벨은 저장하지 않고 누적 경험치에서 파생한다. CharacterLevelExp 는 누적값이라 이분 탐색 1회면 된다.
	public static class CharacterRules
	{
		// 레벨 곡선 — ID(레벨) 오름차순. 테이블 로드 후 처음 쓸 때 만든다.
		private static List<Table_CharacterLevelExp.Row> _curve;

		// 만렙 — 테이블의 마지막 레벨.
		public static int MaxLevel
		{
			get
			{
				List<Table_CharacterLevelExp.Row> curve = getCurve();
				return curve.Count > 0 ? curve[curve.Count - 1].ID : 1;
			}
		}

		// 누적 경험치로 도달 레벨을 구한다. 만렙 초과분은 버린다.
		public static int LevelFromExp(int totalExp)
		{
			List<Table_CharacterLevelExp.Row> curve = getCurve();
			if (curve.Count == 0)
			{
				return 1;
			}

			int lo = 0;
			int hi = curve.Count - 1;
			int result = curve[0].ID;
			while (lo <= hi)
			{
				int mid = (lo + hi) / 2;
				if (curve[mid].TotalExperience <= totalExp)
				{
					result = curve[mid].ID;
					lo = mid + 1;
				}
				else
				{
					hi = mid - 1;
				}
			}

			return result;
		}

		// 그 레벨에 도달하는 누적 경험치. 테이블에 없으면 0.
		public static int GetTotalExp(int level)
		{
			Table_CharacterLevelExp.Row row = Table_CharacterLevelExp.Get(level);
			return row != null ? row.TotalExperience : 0;
		}

		// 서버 적립 — 경험치를 더하고 콘솔 표시용 레벨을 맞춘다.
		public static void AddExp(CharacterDto dto, int amount)
		{
			if (dto == null || amount <= 0)
			{
				return;
			}

			dto.totalExp += amount;
			dto.level = LevelFromExp(dto.totalExp);
		}

		// 캐릭터 기본 스탯 = BaseValue + PerLevel × (Level - 1) (설계 2.3).
		public static float GetBaseValue(Table_CharacterStat.Row row, int level)
		{
			int lv = level > 1 ? level : 1;
			return row.BaseValue + row.PerLevel * (lv - 1);
		}

		// ── 내부 ──────────────────────────────────────────────────────

		private static List<Table_CharacterLevelExp.Row> getCurve()
		{
			if (_curve != null && _curve.Count > 0)
			{
				return _curve;
			}

			List<Table_CharacterLevelExp.Row> curve = new List<Table_CharacterLevelExp.Row>(Table_CharacterLevelExp.All().Values);
			curve.Sort(compareLevel);
			_curve = curve;
			return _curve;
		}

		private static int compareLevel(Table_CharacterLevelExp.Row a, Table_CharacterLevelExp.Row b)
		{
			return a.ID.CompareTo(b.ID);
		}
	}
}
