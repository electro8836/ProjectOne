using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.Skill;

namespace ProjectOne.RuneBooks
{
	// 룬 정적 조회 캐시 + 데이터 검증 (스킬성장 설계 4·8·11·12장).
	//
	//   전체 목록            ID 오름차순 — 룬 화면의 "테이블 순" 기준
	//   룬 → 강화도 증가 행   RuneLevel (모디파이어가 없는 행은 룬이 코드로 쓰는 값 — 흡혈 · 거울 · 성배)
	//   룬 → 모듈 행          RuneModule (무기 · 특수기 계열이 평타 · 특수기 리졸브 사본에 붙이는 값, 설계 12.7)
	//   각성 행(Awaken)       10성에서만 붙는 고정값 — 강화도 · 성급 · 계열 배율을 받지 않는다 (빌드 지침 7.2)
	//
	// SkillModifierCatalog 이후에 Build() 되어야 한다 — 강화도 모디파이어의 대상을 검증한다.
	public static class RuneCatalog
	{
		private static readonly List<Table_Rune.Row> _all = new List<Table_Rune.Row>();
		private static readonly Dictionary<int, List<Table_RuneLevel.Row>> _levelRows = new Dictionary<int, List<Table_RuneLevel.Row>>();
		private static readonly Dictionary<int, List<Table_RuneModule.Row>> _moduleRows = new Dictionary<int, List<Table_RuneModule.Row>>();
		private static readonly Dictionary<EDT.Skill, Table_Rune.Row> _bySkill = new Dictionary<EDT.Skill, Table_Rune.Row>();
		private static readonly HashSet<EDT.Skill> _runeAttackSkills = new HashSet<EDT.Skill>();

		private static readonly List<Table_RuneLevel.Row> _emptyLevel = new List<Table_RuneLevel.Row>();
		private static readonly List<Table_RuneModule.Row> _emptyModule = new List<Table_RuneModule.Row>();

		// 공명의 성배 — 같은 계열 룬이 이만큼 이상 장착되면 그 계열 효과가 오른다 (빌드 지침 7.2)
		private const string RuneSkillPrefix = "Skill_Rune_";	// 룬 공격 스킬 이름 접두어
		private const int ChaliceCount = 3;
		private const int ChaliceAwakenCount = 4;	// 성배 각성 — 이만큼 이상이면 각성 값이 더해진다
		private const EDT.Skill ChaliceSkill = EDT.Skill.Skill_Rune_Chalice;
		private const int CategoryCount = (int)RuneCategory.Link + 1;
		private static readonly int[] _categoryCounts = new int[CategoryCount];

		public static void Build()
		{
			_all.Clear();
			_levelRows.Clear();
			_moduleRows.Clear();
			_bySkill.Clear();
			_runeAttackSkills.Clear();

			buildRunes();
			buildRuneAttackSkills();
			buildLevelRows();
			buildModuleRows();
			checkStars();

			Debug.Log($"[RuneCatalog] 구축 완료 — 룬:{_all.Count}");
		}

		// ── 조회 ──────────────────────────────────────────────────────

		public static IReadOnlyList<Table_Rune.Row> All
		{
			get { return _all; }
		}

		public static Table_Rune.Row Get(int id)
		{
			return Table_Rune.Get(id);
		}

		// 이 스킬을 가진 룬. 룬 스킬이 아니면 null.
		public static Table_Rune.Row GetBySkill(EDT.Skill skill)
		{
			Table_Rune.Row row;
			return _bySkill.TryGetValue(skill, out row) == true ? row : null;
		}

		// 룬의 실제 스킬 행 — 이름 · 설명 · 아이콘. 없으면 null.
		public static Table_Skill.Row GetSkill(int id)
		{
			Table_Rune.Row row = Get(id);
			return row != null ? Table_Skill.Get(row.SkillID) : null;
		}

		public static IReadOnlyList<Table_RuneLevel.Row> GetLevelRows(int id)
		{
			List<Table_RuneLevel.Row> list;
			return _levelRows.TryGetValue(id, out list) == true ? list : _emptyLevel;
		}

		public static IReadOnlyList<Table_RuneModule.Row> GetModuleRows(int id)
		{
			List<Table_RuneModule.Row> list;
			return _moduleRows.TryGetValue(id, out list) == true ? list : _emptyModule;
		}

		// 무기 계열 룬이 이 형태의 평타에 붙는가 — 해석 행이 하나라도 있으면 붙는다 (설계 12.1).
		public static bool AppliesTo(Table_Rune.Row row, AttackForm form)
		{
			if (row == null || row.Category != RuneCategory.Weapon || form == AttackForm.None)
			{
				return false;
			}

			List<Table_RuneModule.Row> list;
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

		// 특수기 계열 룬이 이 무기의 특수공격에 붙는가 — 대상이 전부이거나 대상과 무기가 맞으면 붙는다.
		// 옛 대상 일격형 = 가득 차면 발동, 강화형 = 대체평타, 소모형 = 확률 발동으로 읽는다 (룬 재설계 전, 지침 10장).
		public static bool MatchesSpecial(Table_Rune.Row row, Table_Equipment.Row weapon)
		{
			if (row == null || row.Category != RuneCategory.Special || weapon == null || weapon.SpecialForm == SpecialForm.None)
			{
				return false;
			}

			switch (row.Target)
			{
				case RuneTarget.All:		return true;
				case RuneTarget.Strike:		return weapon.SpecialTrigger == SpecialTrigger.Full;
				case RuneTarget.Empower:	return weapon.SpecialForm == SpecialForm.Replace;
				case RuneTarget.Consume:	return weapon.SpecialTrigger == SpecialTrigger.Swing || weapon.SpecialTrigger == SpecialTrigger.Crit;
			}

			return false;
		}

		// 룬 공격인가 — 룬 스킬과 룬이 부르는 스킬(칼날 공격 · 각성 폭발 등, 이름이 Skill_Rune_ 로 시작)이 낸 피해.
		// 무기 · 특수기 계열 룬이 바꾼 평타 · 특수기는 평타 · 특수기 출처라 해당하지 않는다 (설계 12.2).
		public static bool IsRuneAttack(EDT.Skill skill)
		{
			return _runeAttackSkills.Contains(skill);
		}

		// 10성 각성 여부
		public static bool IsAwakened(int star)
		{
			return star >= Shared.RuneRules.MaxStar;
		}

		// 강화도 · 성급이 반영된 모듈 값 (설계 12.7) — 값 = (Value + PerLevel × (강화도 - 1)) × (성급 배율 × 계열 배율 | 1)
		// 각성 행은 10성일 때 Value 그대로, 아니면 0.
		public static float GetModuleValue(Table_RuneModule.Row row, int level, int star, float categoryScale = 1f)
		{
			if (row.Awaken == true)
			{
				return (IsAwakened(star) == true) ? row.Value : 0f;
			}

			float value = row.Value + row.PerLevel * (level - 1);
			return (row.Scaled == true) ? value * Shared.RuneRules.GetValueScale(star) * categoryScale : value;
		}

		// 강화도 · 성급이 기본값에 더하는 양 — 추가 = BaseValue × (배율 - 1) + PerLevel × (강화도 - 1) × 배율
		// 배율 = 성급 배율 × 계열 배율(공명의 성배)
		// 각성 행은 10성일 때 BaseValue 그대로(기본값에 더하는 고정량), 아니면 0.
		public static float GetLevelValue(Table_RuneLevel.Row row, int level, int star, float categoryScale = 1f)
		{
			if (row.Awaken == true)
			{
				return (IsAwakened(star) == true) ? row.BaseValue : 0f;
			}

			float scale = Shared.RuneRules.GetValueScale(star) * categoryScale;
			return row.BaseValue * (scale - 1f) + row.PerLevel * (level - 1) * scale;
		}

		// 룬이 코드로 쓰는 값 — 모디파이어가 없는 강화도 행의 합. 값 = BaseValue + 추가
		public static float GetHookValue(int id, int level, int star, float categoryScale = 1f)
		{
			float sum = 0f;
			IReadOnlyList<Table_RuneLevel.Row> rows = GetLevelRows(id);
			for (int i = 0; i < rows.Count; i++)
			{
				if (rows[i].ModifierID == SkillModifier.None && rows[i].Awaken == false)
				{
					sum += rows[i].BaseValue + GetLevelValue(rows[i], level, star, categoryScale);
				}
			}

			return sum;
		}

		// 룬이 코드로 쓰는 각성 값 — 모디파이어가 없는 각성 행의 합. 10성이 아니면 0.
		public static float GetAwakenValue(int id, int star)
		{
			if (IsAwakened(star) == false)
			{
				return 0f;
			}

			float sum = 0f;
			IReadOnlyList<Table_RuneLevel.Row> rows = GetLevelRows(id);
			for (int i = 0; i < rows.Count; i++)
			{
				if (rows[i].ModifierID == SkillModifier.None && rows[i].Awaken == true)
				{
					sum += rows[i].BaseValue;
				}
			}

			return sum;
		}

		// 계열 배율 — 공명의 성배를 끼고 같은 계열 룬을 ChaliceCount 개 이상 끼면 1 + 성배 값, 아니면 1.
		// 슬롯이 바뀔 때만 부르므로 매번 세어도 된다.
		public static float GetCategoryScale(RuneBook book, RuneCategory category)
		{
			if (category == RuneCategory.None || category == RuneCategory.Link)
			{
				return 1f;
			}

			System.Array.Clear(_categoryCounts, 0, CategoryCount);
			Shared.OwnedRuneDto chalice = null;
			for (int slot = 0; slot < Shared.RuneRules.SlotCount; slot++)
			{
				Shared.OwnedRuneDto owned = book.Find(book.GetSlot(slot));
				Table_Rune.Row row = (owned != null) ? Get(owned.runeId) : null;
				if (row == null)
				{
					continue;
				}

				_categoryCounts[(int)row.Category]++;
				if (row.SkillID == ChaliceSkill)
				{
					chalice = owned;
				}
			}

			int count = _categoryCounts[(int)category];
			if (chalice == null || count < ChaliceCount)
			{
				return 1f;
			}

			float value = GetHookValue(chalice.runeId, chalice.level, chalice.star);
			if (count >= ChaliceAwakenCount)
			{
				value += GetAwakenValue(chalice.runeId, chalice.star);
			}

			return 1f + value;
		}

		// ── 내부 ──────────────────────────────────────────────────────

		// 검증 3~6번 (설계 11장).
		private static void buildRunes()
		{
			HashSet<EDT.Skill> weaponSkills = new HashSet<EDT.Skill>();
			Dictionary<int, Table_Equipment.Row>.Enumerator w = Table_Equipment.All().GetEnumerator();
			while (w.MoveNext() == true)
			{
				weaponSkills.Add(w.Current.Value.SpecialSkill);
			}

			HashSet<EDT.Skill> seen = new HashSet<EDT.Skill>();
			Dictionary<int, Table_Rune.Row>.Enumerator e = Table_Rune.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_Rune.Row row = e.Current.Value;

				Table_Item.Row item = Table_Item.Get(row.ID);
				if (item == null || item.MainCategory != ItemMainCategory.Collection || item.SubCategory != ItemSubCategory.Rune)
				{
					Debug.LogError($"[RuneCatalog] 룬 {row.ID} 와 같은 ID 의 수집품(Collection/Rune) 아이템이 없습니다 — 지급할 수 없습니다.");
				}

				Table_Skill.Row skill = Table_Skill.Get(row.SkillID);
				if (skill == null)
				{
					Debug.LogError($"[RuneCatalog] 룬 {row.ID} 의 스킬이 없습니다: {row.SkillID}");
					continue;
				}

				if (skill.SkillCategory == SkillCategoryTypes.Normal || skill.SkillCategory == SkillCategoryTypes.Ultimate
					|| weaponSkills.Contains(row.SkillID) == true)
				{
					Debug.LogError($"[RuneCatalog] 평타·특수기는 룬이 될 수 없습니다: {row.ID} {row.SkillID} ({skill.SkillCategory})");
					continue;
				}

				if (row.Category == RuneCategory.None || row.Target == RuneTarget.None)
				{
					Debug.LogError($"[RuneCatalog] 룬 {row.ID} 의 계열·대상이 비어 있습니다: {row.Category} / {row.Target}");
					continue;
				}

				if (seen.Add(row.SkillID) == false)
				{
					Debug.LogError($"[RuneCatalog] 같은 스킬을 가리키는 룬이 둘 이상입니다: {row.SkillID}");
					continue;
				}

				if (Shared.RuneRules.GetGrade(row.Grade) == null)
				{
					Debug.LogError($"[RuneCatalog] 룬 {row.ID} 의 태생 등급 {row.Grade} 행이 RuneGrade 에 없습니다.");
					continue;
				}

				if (_bySkill.ContainsKey(row.SkillID) == true)
				{
					Debug.LogError($"[RuneCatalog] 룬 {row.ID} 의 스킬 {row.SkillID} 가 다른 룬과 겹칩니다.");
					continue;
				}

				_all.Add(row);
				_bySkill.Add(row.SkillID, row);
			}

			_all.Sort(compareId);
		}

		// 룬 공격 스킬 — 시작할 때 한 번 이름으로 모은다.
		private static void buildRuneAttackSkills()
		{
			System.Array values = System.Enum.GetValues(typeof(EDT.Skill));
			for (int i = 0; i < values.Length; i++)
			{
				EDT.Skill skill = (EDT.Skill)values.GetValue(i);
				if (skill.ToString().StartsWith(RuneSkillPrefix, System.StringComparison.Ordinal) == true)
				{
					_runeAttackSkills.Add(skill);
				}
			}
		}

		// 검증 8·9번 — 강화도 모디파이어는 Add/Ratio 만(각성 행은 Append 도), 대상은 그 룬의 스킬과 그 스킬의 효과만.
		private static void buildLevelRows()
		{
			Dictionary<int, Table_RuneLevel.Row>.Enumerator e = Table_RuneLevel.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_RuneLevel.Row row = e.Current.Value;
				Table_Rune.Row owner = Get(row.RuneID);
				if (owner == null)
				{
					Debug.LogError($"[RuneCatalog] RuneLevel {row.ID} 의 룬이 없습니다: {row.RuneID}");
					continue;
				}

				// 모디파이어가 비어 있으면 룬이 코드로 쓰는 값이다 — 검증할 대상이 없다.
				if (row.ModifierID != SkillModifier.None)
				{
					BakedModifier mod = SkillModifierCatalog.Get(row.ModifierID);
					if (mod == null)
					{
						Debug.LogError($"[RuneCatalog] RuneLevel {row.ID} 의 모디파이어가 없습니다: {row.ModifierID}");
						continue;
					}

					// 각성 행은 효과를 덧붙이는 Append 도 쓴다 (불 장판 · 표식).
					bool appendOk = row.Awaken == true && mod.op == ModifierOperator.Append;
					if (mod.op != ModifierOperator.Add && mod.op != ModifierOperator.Ratio && appendOk == false)
					{
						Debug.LogError($"[RuneCatalog] 강화도 모디파이어는 Add·Ratio(각성 행은 Append 도) 만 가능합니다: {row.ID} {row.ModifierID} ({mod.op})");
						continue;
					}

					if (targetsOwnSkill(owner.SkillID, mod) == false)
					{
						Debug.LogError($"[RuneCatalog] RuneLevel {row.ID} 의 모디파이어가 다른 스킬을 건드립니다: {row.ModifierID}");
						continue;
					}
				}

				List<Table_RuneLevel.Row> list;
				if (_levelRows.TryGetValue(row.RuneID, out list) == false)
				{
					list = new List<Table_RuneLevel.Row>();
					_levelRows.Add(row.RuneID, list);
				}

				list.Add(row);
			}
		}

		// 모듈 행 — 무기 · 특수기 계열 룬만, 형태 · 효과 종류가 채워져 있어야 한다.
		private static void buildModuleRows()
		{
			Dictionary<int, Table_RuneModule.Row>.Enumerator e = Table_RuneModule.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_RuneModule.Row row = e.Current.Value;
				Table_Rune.Row owner = Get(row.RuneID);
				if (owner == null)
				{
					Debug.LogError($"[RuneCatalog] RuneModule {row.ID} 의 룬이 없습니다: {row.RuneID}");
					continue;
				}

				if (owner.Category != RuneCategory.Weapon && owner.Category != RuneCategory.Special)
				{
					Debug.LogError($"[RuneCatalog] RuneModule {row.ID} 은 무기 · 특수기 계열 룬에만 붙습니다: {row.RuneID} ({owner.Category})");
					continue;
				}

				if (row.Form == AttackForm.None || row.EffectType == ModuleEffectType.None)
				{
					Debug.LogError($"[RuneCatalog] RuneModule {row.ID} 의 형태·효과가 비어 있습니다.");
					continue;
				}

				List<Table_RuneModule.Row> list;
				if (_moduleRows.TryGetValue(row.RuneID, out list) == false)
				{
					list = new List<Table_RuneModule.Row>();
					_moduleRows.Add(row.RuneID, list);
				}

				list.Add(row);
			}
		}

		// 검증 7번 — 1 ~ 10성 행이 모두 있어야 한다.
		private static void checkStars()
		{
			for (int star = 1; star <= Shared.RuneRules.MaxStar; star++)
			{
				if (Table_RuneStar.Get(star) == null)
				{
					Debug.LogError($"[RuneCatalog] RuneStar 에 {star}성 행이 없습니다.");
				}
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

		private static int compareId(Table_Rune.Row a, Table_Rune.Row b)
		{
			return a.ID.CompareTo(b.ID);
		}
	}
}
