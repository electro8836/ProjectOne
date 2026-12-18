using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.Skill;

namespace ProjectOne.SkillBooks
{
	// 공용 스킬 정적 조회 캐시 + 데이터 검증 (스킬성장 설계 4·8·11장).
	//
	//   전체 목록            ID 오름차순 — 스킬 화면의 "테이블 순" 기준
	//   스킬 → 레벨 증가 행    CommonSkillLevel
	//   스킬 → 승급 능력 행    CommonSkillGradeBonus
	//   스킬 → 모듈 행         CommonSkillModule (설계 12.7)
	//
	// SkillModifierCatalog 이후에 Build() 되어야 한다 — 레벨·승급 모디파이어의 대상을 검증한다.
	public static class CommonSkillCatalog
	{
		private static readonly List<Table_CommonSkill.Row> _all = new List<Table_CommonSkill.Row>();
		private static readonly Dictionary<int, List<Table_CommonSkillLevel.Row>> _levelRows = new Dictionary<int, List<Table_CommonSkillLevel.Row>>();
		private static readonly Dictionary<int, List<Table_CommonSkillGradeBonus.Row>> _gradeRows = new Dictionary<int, List<Table_CommonSkillGradeBonus.Row>>();

		private static readonly List<Table_CommonSkillLevel.Row> _emptyLevel = new List<Table_CommonSkillLevel.Row>();
		private static readonly List<Table_CommonSkillGradeBonus.Row> _emptyGrade = new List<Table_CommonSkillGradeBonus.Row>();

		private static readonly Dictionary<int, List<Table_CommonSkillModule.Row>> _moduleRows = new Dictionary<int, List<Table_CommonSkillModule.Row>>();
		private static readonly List<Table_CommonSkillModule.Row> _emptyModule = new List<Table_CommonSkillModule.Row>();

		public static void Build()
		{
			_all.Clear();
			_levelRows.Clear();
			_gradeRows.Clear();
			_moduleRows.Clear();

			buildSkills();
			buildLevelRows();
			buildGradeRows();
			buildModuleRows();
			checkGrades();

			Debug.Log($"[CommonSkillCatalog] 구축 완료 — 공용 스킬:{_all.Count}");
		}

		// ── 조회 ──────────────────────────────────────────────────────

		public static IReadOnlyList<Table_CommonSkill.Row> All
		{
			get { return _all; }
		}

		public static Table_CommonSkill.Row Get(int id)
		{
			return Table_CommonSkill.Get(id);
		}

		// 공용 스킬의 실제 스킬 행. 없으면 null.
		public static Table_Skill.Row GetSkill(int id)
		{
			Table_CommonSkill.Row row = Get(id);
			return row != null ? Table_Skill.Get(row.SkillID) : null;
		}

		public static IReadOnlyList<Table_CommonSkillLevel.Row> GetLevelRows(int id)
		{
			List<Table_CommonSkillLevel.Row> list;
			return _levelRows.TryGetValue(id, out list) == true ? list : _emptyLevel;
		}

		// 등급 오름차순.
		public static IReadOnlyList<Table_CommonSkillGradeBonus.Row> GetGradeRows(int id)
		{
			List<Table_CommonSkillGradeBonus.Row> list;
			return _gradeRows.TryGetValue(id, out list) == true ? list : _emptyGrade;
		}

		// 모듈 행 — 등급 오름차순. 현재 등급 이하 행이 전부 붙는다 (설계 12.7).
		public static IReadOnlyList<Table_CommonSkillModule.Row> GetModuleRows(int id)
		{
			List<Table_CommonSkillModule.Row> list;
			return _moduleRows.TryGetValue(id, out list) == true ? list : _emptyModule;
		}

		// 공용 스킬이 이 경로(평타 / 무기스킬)의 이 형태 공격에 붙는가 — 해석 행이 하나라도 있으면 붙는다 (설계 12.3·12.4).
		public static bool AppliesTo(Table_CommonSkill.Row row, bool isWeaponSkill, AttackForm form)
		{
			if (row == null || form == AttackForm.None)
			{
				return false;
			}

			if (isWeaponSkill == true && row.Path == ModulePath.Normal)
			{
				return false;
			}

			if (isWeaponSkill == false && row.Path == ModulePath.Weapon)
			{
				return false;
			}

			// 연쇄 모듈은 형태와 무관하게 그 경로의 공격에서 발동한다 — 해석 행이 없다.
			if (row.Category == ModuleCategory.Chain)
			{
				return true;
			}

			List<Table_CommonSkillModule.Row> list;
			if (_moduleRows.TryGetValue(row.ID, out list) == false)
			{
				return false;
			}

			for (int i = 0; i < list.Count; i++)
			{
				if (list[i].Form == form)
				{
					return true;
				}
			}

			return false;
		}

		// ── 내부 ──────────────────────────────────────────────────────

		// 검증 3~6번 (설계 11장).
		private static void buildSkills()
		{
			HashSet<EDT.Skill> weaponSkills = new HashSet<EDT.Skill>();
			Dictionary<int, Table_Equipment.Row>.Enumerator w = Table_Equipment.All().GetEnumerator();
			while (w.MoveNext() == true)
			{
				weaponSkills.Add(w.Current.Value.SpecialSkill);
			}

			HashSet<EDT.Skill> seen = new HashSet<EDT.Skill>();
			Dictionary<int, Table_CommonSkill.Row>.Enumerator e = Table_CommonSkill.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_CommonSkill.Row row = e.Current.Value;

				Table_Item.Row item = Table_Item.Get(row.ID);
				if (item == null || item.MainCategory != ItemMainCategory.Collection || item.SubCategory != ItemSubCategory.Skill)
				{
					Debug.LogError($"[CommonSkillCatalog] 공용 스킬 {row.ID} 와 같은 ID 의 수집품(Collection/Skill) 아이템이 없습니다 — 지급할 수 없습니다.");
				}

				Table_Skill.Row skill = Table_Skill.Get(row.SkillID);
				if (skill == null)
				{
					Debug.LogError($"[CommonSkillCatalog] 공용 스킬 {row.ID} 의 스킬이 없습니다: {row.SkillID}");
					continue;
				}

				if (skill.SkillCategory == SkillCategoryTypes.Normal || skill.SkillCategory == SkillCategoryTypes.Ultimate
					|| weaponSkills.Contains(row.SkillID) == true)
				{
					Debug.LogError($"[CommonSkillCatalog] 평타·특수기은 공용 스킬이 될 수 없습니다: {row.ID} {row.SkillID} ({skill.SkillCategory})");
					continue;
				}

				if (row.Category == ModuleCategory.None || row.Path == ModulePath.None)
				{
					Debug.LogError($"[CommonSkillCatalog] 공용 스킬 {row.ID} 의 분류·대상 경로가 비어 있습니다: {row.Category} / {row.Path}");
					continue;
				}

				if (seen.Add(row.SkillID) == false)
				{
					Debug.LogError($"[CommonSkillCatalog] 같은 스킬을 가리키는 공용 스킬이 둘 이상입니다: {row.SkillID}");
					continue;
				}

				if (row.Grade == ItemGradeType.None || row.MaxGrade < row.Grade)
				{
					Debug.LogError($"[CommonSkillCatalog] 공용 스킬 {row.ID} 의 등급 범위가 잘못되었습니다: {row.Grade} ~ {row.MaxGrade}");
					continue;
				}

				_all.Add(row);
			}

			_all.Sort(compareId);
		}

		// 검증 8·9번 — 레벨 모디파이어는 Add/Ratio 만, 대상은 그 스킬과 그 스킬의 효과만.
		private static void buildLevelRows()
		{
			Dictionary<int, Table_CommonSkillLevel.Row>.Enumerator e = Table_CommonSkillLevel.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_CommonSkillLevel.Row row = e.Current.Value;
				Table_CommonSkill.Row owner = Get(row.CommonSkillID);
				if (owner == null)
				{
					Debug.LogError($"[CommonSkillCatalog] CommonSkillLevel {row.ID} 의 공용 스킬이 없습니다: {row.CommonSkillID}");
					continue;
				}

				BakedModifier mod = SkillModifierCatalog.Get(row.ModifierID);
				if (mod == null)
				{
					Debug.LogError($"[CommonSkillCatalog] CommonSkillLevel {row.ID} 의 모디파이어가 없습니다: {row.ModifierID}");
					continue;
				}

				if (mod.op != ModifierOperator.Add && mod.op != ModifierOperator.Ratio)
				{
					Debug.LogError($"[CommonSkillCatalog] 레벨 모디파이어는 Add·Ratio 만 가능합니다: {row.ID} {row.ModifierID} ({mod.op})");
					continue;
				}

				if (targetsOwnSkill(owner.SkillID, mod) == false)
				{
					Debug.LogError($"[CommonSkillCatalog] CommonSkillLevel {row.ID} 의 모디파이어가 다른 스킬을 건드립니다: {row.ModifierID}");
					continue;
				}

				add(_levelRows, row.CommonSkillID, row);
			}
		}

		// 검증 9·10번.
		private static void buildGradeRows()
		{
			Dictionary<int, Table_CommonSkillGradeBonus.Row>.Enumerator e = Table_CommonSkillGradeBonus.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_CommonSkillGradeBonus.Row row = e.Current.Value;
				Table_CommonSkill.Row owner = Get(row.CommonSkillID);
				if (owner == null)
				{
					Debug.LogError($"[CommonSkillCatalog] CommonSkillGradeBonus {row.ID} 의 공용 스킬이 없습니다: {row.CommonSkillID}");
					continue;
				}

				BakedModifier mod = SkillModifierCatalog.Get(row.ModifierID);
				if (mod == null)
				{
					Debug.LogError($"[CommonSkillCatalog] CommonSkillGradeBonus {row.ID} 의 모디파이어가 없습니다: {row.ModifierID}");
					continue;
				}

				if (targetsOwnSkill(owner.SkillID, mod) == false)
				{
					Debug.LogError($"[CommonSkillCatalog] CommonSkillGradeBonus {row.ID} 의 모디파이어가 다른 스킬을 건드립니다: {row.ModifierID}");
					continue;
				}

				if (row.Grade > owner.MaxGrade)
				{
					Debug.LogWarning($"[CommonSkillCatalog] CommonSkillGradeBonus {row.ID} 의 등급 {row.Grade} 이 최대 등급 {owner.MaxGrade} 보다 높습니다 — 영영 붙지 않습니다.");
				}

				addGrade(row);
			}
		}

		// 모듈 행 — 공용 스킬·형태·효과 종류가 채워져 있어야 한다.
		private static void buildModuleRows()
		{
			Dictionary<int, Table_CommonSkillModule.Row>.Enumerator e = Table_CommonSkillModule.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_CommonSkillModule.Row row = e.Current.Value;
				Table_CommonSkill.Row owner = Get(row.CommonSkillID);
				if (owner == null)
				{
					Debug.LogError($"[CommonSkillCatalog] CommonSkillModule {row.ID} 의 공용 스킬이 없습니다: {row.CommonSkillID}");
					continue;
				}

				if (row.Form == AttackForm.None || row.EffectType == ModuleEffectType.None || row.Grade == ItemGradeType.None)
				{
					Debug.LogError($"[CommonSkillCatalog] CommonSkillModule {row.ID} 의 형태·효과·등급이 비어 있습니다.");
					continue;
				}

				if (row.Grade > owner.MaxGrade)
				{
					Debug.LogWarning($"[CommonSkillCatalog] CommonSkillModule {row.ID} 의 등급 {row.Grade} 이 최대 등급 {owner.MaxGrade} 보다 높습니다 — 영영 붙지 않습니다.");
				}

				List<Table_CommonSkillModule.Row> list;
				if (_moduleRows.TryGetValue(row.CommonSkillID, out list) == false)
				{
					list = new List<Table_CommonSkillModule.Row>();
					_moduleRows.Add(row.CommonSkillID, list);
				}

				list.Add(row);
				list.Sort(compareModuleGrade);
			}
		}

		// 검증 7번 — 6등급이 모두 있고 MaxLevel 이 등급 순으로 늘어나야 한다.
		private static void checkGrades()
		{
			int prevMax = 0;
			for (ItemGradeType g = ItemGradeType.Normal; g <= ItemGradeType.Mythic; g++)
			{
				Table_CommonSkillGrade.Row row = Shared.SkillRules.GetGrade(g);
				if (row == null)
				{
					Debug.LogError($"[CommonSkillCatalog] CommonSkillGrade 에 {g} 행이 없습니다.");
					continue;
				}

				if (row.MaxLevel <= prevMax)
				{
					Debug.LogError($"[CommonSkillCatalog] CommonSkillGrade {g} 의 MaxLevel {row.MaxLevel} 이 이전 등급({prevMax})보다 크지 않습니다.");
				}

				prevMax = row.MaxLevel;
			}
		}

		// 모디파이어가 그 스킬 자신이나 그 스킬의 효과(EffectID_01/_02 와 연쇄)만 건드리는가.
		private static bool targetsOwnSkill(EDT.Skill skill, BakedModifier mod)
		{
			if (mod.scope == SkillModifierScope.Skill)
			{
				return mod.scopeSkill == skill;
			}

			if (mod.scope != SkillModifierScope.Effect)
			{
				return false;
			}

			Table_Skill.Row row = Table_Skill.Get(skill);
			if (row == null)
			{
				return false;
			}

			return reachesEffect(row.EffectID_01, mod.scopeEffect, 0) == true || reachesEffect(row.EffectID_02, mod.scopeEffect, 0) == true;
		}

		private static bool reachesEffect(EDT.SkillEffect from, EDT.SkillEffect target, int depth)
		{
			if (from == EDT.SkillEffect.None || depth > SkillConstants.CHAIN_DEPTH_LIMIT)
			{
				return false;
			}

			if (from == target)
			{
				return true;
			}

			Table_SkillEffect.Row effect = Table_SkillEffect.Get(from);
			if (effect == null || effect.ChainEffectIDs == null)
			{
				return false;
			}

			for (int i = 0; i < effect.ChainEffectIDs.Length; i++)
			{
				if (reachesEffect(effect.ChainEffectIDs[i], target, depth + 1) == true)
				{
					return true;
				}
			}

			return false;
		}

		private static void add(Dictionary<int, List<Table_CommonSkillLevel.Row>> map, int id, Table_CommonSkillLevel.Row row)
		{
			List<Table_CommonSkillLevel.Row> list;
			if (map.TryGetValue(id, out list) == false)
			{
				list = new List<Table_CommonSkillLevel.Row>();
				map.Add(id, list);
			}

			list.Add(row);
		}

		private static void addGrade(Table_CommonSkillGradeBonus.Row row)
		{
			List<Table_CommonSkillGradeBonus.Row> list;
			if (_gradeRows.TryGetValue(row.CommonSkillID, out list) == false)
			{
				list = new List<Table_CommonSkillGradeBonus.Row>();
				_gradeRows.Add(row.CommonSkillID, list);
			}

			list.Add(row);
			list.Sort(compareGrade);
		}

		private static int compareId(Table_CommonSkill.Row a, Table_CommonSkill.Row b)
		{
			return a.ID.CompareTo(b.ID);
		}

		private static int compareModuleGrade(Table_CommonSkillModule.Row a, Table_CommonSkillModule.Row b)
		{
			if (a.Grade != b.Grade)
			{
				return a.Grade.CompareTo(b.Grade);
			}

			return a.ID.CompareTo(b.ID);
		}

		private static int compareGrade(Table_CommonSkillGradeBonus.Row a, Table_CommonSkillGradeBonus.Row b)
		{
			if (a.Grade != b.Grade)
			{
				return a.Grade.CompareTo(b.Grade);
			}

			return a.ID.CompareTo(b.ID);
		}
	}
}
