using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 룬 소환 추첨·확률 (스킬성장 설계 4.6). 클라·서버 공용.
	//
	// 1회 = 등급 추첨(RuneGrade.SummonWeight) → 그 태생 등급의 룬 중 균등.
	// 태생 등급이 그 등급인 룬이 없는 등급은 후보에서 뺀다. 서버는 추첨에, 클라는 확률 표시에 같은 후보를 쓴다.
	public static class RuneSummonRules
	{
		// 한 번에 소환하는 횟수 — 1회 · 10회 (소환권 1장 = 1회, 없으면 다이아)
		public const int SingleCount = 1;
		public const int MultiCount = 10;
		public const EDT.Currency TicketCurrency = EDT.Currency.RuneSummonTicket;
		public const EDT.Currency DiaCurrency = EDT.Currency.Dia;
		public const int DiaPriceSingle = 300;
		public const int DiaPriceMulti = 2700;

		// 후보 등급(등급 오름차순)과 그 가중치·룬 목록 — 같은 인덱스끼리 짝이다.
		private static List<ItemGradeType> _grades;
		private static List<int> _weights;
		private static List<List<int>> _runes;
		private static int _totalWeight;

		// 후보 등급 수
		public static int GradeCount
		{
			get
			{
				ensureBuilt();
				return _grades.Count;
			}
		}

		public static ItemGradeType GetGrade(int index)
		{
			ensureBuilt();
			return _grades[index];
		}

		// 등급 확률 (0 ~ 1)
		public static double GetGradeChance(int index)
		{
			ensureBuilt();
			return _totalWeight > 0 ? (double)_weights[index] / _totalWeight : 0d;
		}

		// 그 등급의 룬 ID 목록 (ID 오름차순)
		public static IReadOnlyList<int> GetRunes(int index)
		{
			ensureBuilt();
			return _runes[index];
		}

		// 룬 1개의 확률 = 등급 확률 / 그 등급의 룬 수
		public static double GetRuneChance(int index)
		{
			ensureBuilt();
			int count = _runes[index].Count;
			return count > 0 ? GetGradeChance(index) / count : 0d;
		}

		// count 회 소환의 다이아 가격 — 1회 · 10회만 있다. 그 밖이면 0.
		public static int GetDiaPrice(int count)
		{
			if (count == SingleCount)
			{
				return DiaPriceSingle;
			}

			return (count == MultiCount) ? DiaPriceMulti : 0;
		}

		// 1회 추첨 — 룬 ID. 후보가 없으면 0.
		public static int Roll(IRandomSource rng)
		{
			ensureBuilt();

			int gradeIndex = WeightedPick.PickIndex(_weights, rng);
			if (gradeIndex < 0)
			{
				return 0;
			}

			List<int> runes = _runes[gradeIndex];
			return runes[rng.Range(0, runes.Count)];
		}

		private static void ensureBuilt()
		{
			if (_grades != null)
			{
				return;
			}

			// 태생 등급별 룬
			Dictionary<ItemGradeType, List<int>> byGrade = new Dictionary<ItemGradeType, List<int>>();
			Dictionary<int, Table_Rune.Row>.Enumerator runeEnum = Table_Rune.All().GetEnumerator();
			while (runeEnum.MoveNext() == true)
			{
				Table_Rune.Row rune = runeEnum.Current.Value;
				List<int> list;
				if (byGrade.TryGetValue(rune.Grade, out list) == false)
				{
					list = new List<int>();
					byGrade[rune.Grade] = list;
				}

				list.Add(rune.ID);
			}

			// 가중치가 있고 룬도 있는 등급만 후보
			List<Table_RuneGrade.Row> rows = new List<Table_RuneGrade.Row>();
			Dictionary<int, Table_RuneGrade.Row>.Enumerator summonEnum = Table_RuneGrade.All().GetEnumerator();
			while (summonEnum.MoveNext() == true)
			{
				rows.Add(summonEnum.Current.Value);
			}

			rows.Sort(compareGrade);

			List<ItemGradeType> grades = new List<ItemGradeType>();
			List<int> weights = new List<int>();
			List<List<int>> runes = new List<List<int>>();
			int total = 0;
			for (int i = 0; i < rows.Count; i++)
			{
				List<int> list;
				if (rows[i].SummonWeight <= 0 || grades.Contains(rows[i].Grade) == true || byGrade.TryGetValue(rows[i].Grade, out list) == false)
				{
					continue;
				}

				list.Sort();
				grades.Add(rows[i].Grade);
				weights.Add(rows[i].SummonWeight);
				runes.Add(list);
				total += rows[i].SummonWeight;
			}

			_weights = weights;
			_runes = runes;
			_totalWeight = total;
			_grades = grades;
		}

		private static int compareGrade(Table_RuneGrade.Row a, Table_RuneGrade.Row b)
		{
			return a.Grade.CompareTo(b.Grade);
		}
	}
}
