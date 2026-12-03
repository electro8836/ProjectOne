using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 스킬 소환 추첨·확률 (스킬성장 설계 4.6). 클라·서버 공용.
	//
	// 1회 = 등급 추첨(CommonSkillSummon.Weight) → 그 시작 등급의 공용 스킬 중 균등.
	// 시작 등급이 그 등급인 스킬이 없는 등급은 후보에서 뺀다. 서버는 추첨에, 클라는 확률 표시에 같은 후보를 쓴다.
	public static class SkillSummonRules
	{
		// 후보 등급(등급 오름차순)과 그 가중치·스킬 목록 — 같은 인덱스끼리 짝이다.
		private static List<ItemGradeType> _grades;
		private static List<int> _weights;
		private static List<List<int>> _skills;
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

		// 그 등급의 스킬 ID 목록 (ID 오름차순)
		public static IReadOnlyList<int> GetSkills(int index)
		{
			ensureBuilt();
			return _skills[index];
		}

		// 스킬 1개의 확률 = 등급 확률 / 그 등급의 스킬 수
		public static double GetSkillChance(int index)
		{
			ensureBuilt();
			int count = _skills[index].Count;
			return count > 0 ? GetGradeChance(index) / count : 0d;
		}

		// 1회 추첨 — 공용 스킬 ID. 후보가 없으면 0.
		public static int Roll(IRandomSource rng)
		{
			ensureBuilt();

			int gradeIndex = WeightedPick.PickIndex(_weights, rng);
			if (gradeIndex < 0)
			{
				return 0;
			}

			List<int> skills = _skills[gradeIndex];
			return skills[rng.Range(0, skills.Count)];
		}

		private static void ensureBuilt()
		{
			if (_grades != null)
			{
				return;
			}

			// 시작 등급별 스킬
			Dictionary<ItemGradeType, List<int>> byGrade = new Dictionary<ItemGradeType, List<int>>();
			Dictionary<int, Table_CommonSkill.Row>.Enumerator skillEnum = Table_CommonSkill.All().GetEnumerator();
			while (skillEnum.MoveNext() == true)
			{
				Table_CommonSkill.Row skill = skillEnum.Current.Value;
				List<int> list;
				if (byGrade.TryGetValue(skill.Grade, out list) == false)
				{
					list = new List<int>();
					byGrade[skill.Grade] = list;
				}

				list.Add(skill.ID);
			}

			// 가중치가 있고 스킬도 있는 등급만 후보
			List<Table_CommonSkillSummon.Row> rows = new List<Table_CommonSkillSummon.Row>();
			Dictionary<int, Table_CommonSkillSummon.Row>.Enumerator summonEnum = Table_CommonSkillSummon.All().GetEnumerator();
			while (summonEnum.MoveNext() == true)
			{
				rows.Add(summonEnum.Current.Value);
			}

			rows.Sort(compareGrade);

			List<ItemGradeType> grades = new List<ItemGradeType>();
			List<int> weights = new List<int>();
			List<List<int>> skills = new List<List<int>>();
			int total = 0;
			for (int i = 0; i < rows.Count; i++)
			{
				List<int> list;
				if (rows[i].Weight <= 0 || grades.Contains(rows[i].Grade) == true || byGrade.TryGetValue(rows[i].Grade, out list) == false)
				{
					continue;
				}

				list.Sort();
				grades.Add(rows[i].Grade);
				weights.Add(rows[i].Weight);
				skills.Add(list);
				total += rows[i].Weight;
			}

			_weights = weights;
			_skills = skills;
			_totalWeight = total;
			_grades = grades;
		}

		private static int compareGrade(Table_CommonSkillSummon.Row a, Table_CommonSkillSummon.Row b)
		{
			return a.Grade.CompareTo(b.Grade);
		}
	}
}
