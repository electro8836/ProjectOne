using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.Skill;

namespace ProjectOne.RuneBooks
{
	// 룬 정적 조회 캐시 + 데이터 검증 (스킬성장 설계 4·8·11·12장).
	//
	//   전체 목록      ID 오름차순 — 룬 화면의 "테이블 순" 기준
	//   룬 → 효과 행   RuneEffect — 이득(Scaled)은 강화도 · 성급 · 성배로 커지고, 손해는 고정값이다.
	//                  각성 행(Awaken)은 10성에서만 붙는 고정값이다 (빌드 지침 7.2)
	//
	// SkillModifierCatalog 이후에 Build() 되어야 한다 — 룬 스킬 수치 모디파이어의 대상을 검증한다.
	public static class RuneCatalog
	{
		private static readonly List<Table_Rune.Row> _all = new List<Table_Rune.Row>();
		private static readonly Dictionary<int, List<Table_RuneEffect.Row>> _effectRows = new Dictionary<int, List<Table_RuneEffect.Row>>();
		private static readonly List<Table_RuneEffect.Row> _emptyEffects = new List<Table_RuneEffect.Row>();

		// 공명의 성배 — 같은 묶음 룬이 이만큼 이상 장착되면 그 룬들의 이득이 오른다. 치명 묶음은 룬이 2종뿐이다 (빌드 지침 7.2)
		private const int ChaliceCount = 3;
		private const int ChaliceCritCount = 2;
		private const int CategoryCount = (int)RuneCategory.Rule + 1;
		private static readonly int[] _categoryCounts = new int[CategoryCount];

		public static void Build()
		{
			_all.Clear();
			_effectRows.Clear();

			buildRunes();
			buildEffectRows();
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

		// 룬의 실제 스킬 행 — 이름 · 설명 · 아이콘. 없으면 null.
		public static Table_Skill.Row GetSkill(int id)
		{
			Table_Rune.Row row = Get(id);
			return row != null ? Table_Skill.Get(row.SkillID) : null;
		}

		public static IReadOnlyList<Table_RuneEffect.Row> GetEffects(int id)
		{
			List<Table_RuneEffect.Row> list;
			return _effectRows.TryGetValue(id, out list) == true ? list : _emptyEffects;
		}

		// 10성 각성 여부
		public static bool IsAwakened(int star)
		{
			return star >= Shared.RuneRules.MaxStar;
		}

		// 효과 값 — 이득 = (Value + PerLevel × (강화도 - 1)) × 성급 배율 × 묶음 배율(공명의 성배), 손해 = Value.
		// 각성 행은 10성일 때 Value 그대로, 아니면 0.
		public static float GetValue(Table_RuneEffect.Row row, int level, int star, float categoryScale = 1f)
		{
			if (row.Awaken == true)
			{
				return (IsAwakened(star) == true) ? row.Value : 0f;
			}

			if (row.Scaled == false)
			{
				return row.Value;
			}

			return (row.Value + row.PerLevel * (level - 1)) * Shared.RuneRules.GetValueScale(star) * categoryScale;
		}

		// 묶음 배율 — 공명의 성배를 끼고 같은 묶음 룬을 정해진 수 이상 끼면 1 + 성배 값, 아니면 1.
		// 슬롯이 바뀔 때만 부르므로 매번 세어도 된다.
		public static float GetCategoryScale(RuneBook book, RuneCategory category)
		{
			if (category == RuneCategory.None || category == RuneCategory.Rule)
			{
				return 1f;
			}

			System.Array.Clear(_categoryCounts, 0, CategoryCount);
			float bonus = 0f;
			for (int slot = 0; slot < Shared.RuneRules.SlotCount; slot++)
			{
				Shared.OwnedRuneDto owned = book.Find(book.GetSlot(slot));
				Table_Rune.Row row = (owned != null) ? Get(owned.runeId) : null;
				if (row == null)
				{
					continue;
				}

				_categoryCounts[(int)row.Category]++;
				IReadOnlyList<Table_RuneEffect.Row> effects = GetEffects(owned.runeId);
				for (int i = 0; i < effects.Count; i++)
				{
					if (effects[i].EffectType == RuneEffectType.Chalice)
					{
						bonus += GetValue(effects[i], owned.level, owned.star);
					}
				}
			}

			int need = (category == RuneCategory.Crit) ? ChaliceCritCount : ChaliceCount;
			return (_categoryCounts[(int)category] >= need) ? 1f + bonus : 1f;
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

				if (row.Category == RuneCategory.None)
				{
					Debug.LogError($"[RuneCatalog] 룬 {row.ID} 의 묶음이 비어 있습니다");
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

				_all.Add(row);
			}

			_all.Sort(compareId);
		}

		// 효과 행 — 스탯 행은 StatID, 룬 스킬 수치 행은 그 룬의 스킬만 건드리는 Add 모디파이어가 있어야 한다.
		private static void buildEffectRows()
		{
			Dictionary<int, Table_RuneEffect.Row>.Enumerator e = Table_RuneEffect.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_RuneEffect.Row row = e.Current.Value;
				Table_Rune.Row owner = Get(row.RuneID);
				if (owner == null || row.EffectType == RuneEffectType.None)
				{
					Debug.LogError($"[RuneCatalog] RuneEffect {row.ID} 의 룬이나 효과 종류가 없습니다: {row.RuneID} / {row.EffectType}");
					continue;
				}

				if (row.EffectType == RuneEffectType.Stat && row.StatID == StatDetail.None)
				{
					Debug.LogError($"[RuneCatalog] RuneEffect {row.ID} 의 스탯이 비어 있습니다.");
					continue;
				}

				if (row.EffectType == RuneEffectType.Modifier)
				{
					BakedModifier mod = SkillModifierCatalog.Get(row.ModifierID);
					if (mod == null || mod.op != ModifierOperator.Add || targetsOwnSkill(owner.SkillID, mod) == false)
					{
						Debug.LogError($"[RuneCatalog] RuneEffect {row.ID} 의 모디파이어는 그 룬의 스킬을 건드리는 Add 여야 합니다: {row.ModifierID}");
						continue;
					}
				}

				List<Table_RuneEffect.Row> list;
				if (_effectRows.TryGetValue(row.RuneID, out list) == false)
				{
					list = new List<Table_RuneEffect.Row>();
					_effectRows.Add(row.RuneID, list);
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
