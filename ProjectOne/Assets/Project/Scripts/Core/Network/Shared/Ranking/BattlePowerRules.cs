using System;
using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 전투력 계산 — 저장 데이터(DTO)와 테이블만으로 계산한다. 서버가 랭킹 점수를 매기는 데 쓴다.
	//
	// 전투력 = Σ(영구 출처 스탯 × Weight) + Σ(보유 스킬 옵션 Point) + 특수기 점수 + Σ(장착 룬 점수) + Σ(특성 단계 · 각인 노드 점수)
	// 스탯 합성: (Base + ΣAdd) × (1 + ΣRatio) × (1 + ΣAmp) → Table_Stat Min/Max 클램프 1회.
	// Percent 스탯은 기본값 초과분만 점수화한다.
	//
	// 화면에 보이는 전투력(BattlePowerCalculator — 살아 있는 히어로의 StatContainer)과 **같은 값이 나와야 한다.**
	// 영구 출처는 여섯 갈래다. 새 출처(IHeroAspect)를 추가하면 여기에도 넣는다.
	//   1. 기본 스탯   CharacterStat — 캐릭터 레벨 반영          (StatContainerFactory.ForCharacter)
	//   2. 장비        장착 장비의 기본·해금 옵션                 (EquipmentAspect / EquipmentOptionCalculator)
	//   3. 펫          보유 펫의 옵션                             (PetAspect)
	//   4. 작위        현재 작위의 옵션                           (MercenaryAspect)
	//   5. 도감        받은 완성 보너스의 옵션                    (CodexAspect)
	//   6. 특성        특성마다 넣은 점수의 옵션 · 각인 시작 노드의 옵션
	// 버프·패시브가 붙이는 임시 스탯은 들어가지 않는다. 룬은 장착한 칸만 태생 등급·강화도·성급 점수로 센다(RuneRules.GetBattlePower).
	public static class BattlePowerRules
	{
		// 스탯 하나의 레이어 누적.
		private sealed class Bucket
		{
			public float baseValue;
			public float add;
			public float ratio;
			public float amp;
		}

		private struct Part
		{
			public Stat stat;
			public StatDetailTypes kind;
		}

		private struct OptionEntry
		{
			public OptionTypes type;
			public StatDetail statDetail;
			public EDT.Skill skill;
		}

		// ── 테이블 인덱스(처음 쓸 때 1회 구축) ─────────────────────────

		private static readonly Dictionary<StatDetail, Part> _parts = new Dictionary<StatDetail, Part>();
		private static readonly Dictionary<Stat, float> _baselines = new Dictionary<Stat, float>();
		private static readonly Dictionary<Option, OptionEntry> _options = new Dictionary<Option, OptionEntry>();
		private static readonly Dictionary<long, Table_EquipOption.Row> _equipOptions = new Dictionary<long, Table_EquipOption.Row>();

		private static bool _built;

		public static int Calculate(LoadoutDto loadout, InventoryDto inventory, CharacterDto character, RuneDto rune, PetDto pet, MercenaryDto mercenary, CodexDto codex, TalentDto talent)
		{
			ensureBuilt();

			Dictionary<Stat, Bucket> buckets = new Dictionary<Stat, Bucket>();
			HashSet<EDT.Skill> skills = new HashSet<EDT.Skill>();

			applyCharacterBase(buckets, Level(character));

			EquipmentInstanceDto weapon = applyEquipment(buckets, skills, loadout, inventory);
			applyWeapon(skills, weapon);
			applyPets(buckets, pet);
			applyMercenaryRank(buckets, mercenary);
			applyCodex(buckets, codex);
			applyTalent(buckets, talent);

			float total = sumStats(buckets) + sumOptions(skills) + GetWeaponSkillPower(weapon != null ? weapon.itemId : 0)
				+ SumEquippedRunes(rune) + TalentRules.SumBattlePower(talent);
			if (total < 0f)
			{
				total = 0f;
			}

			// Mathf.RoundToInt 와 같은 규칙(짝수 반올림).
			return (int)Math.Round(total);
		}

		// 캐릭터 레벨 — 저장값이 없으면 1레벨.
		public static int Level(CharacterDto character)
		{
			return character != null ? CharacterRules.LevelFromExp(character.totalExp) : 1;
		}

		// 장착 무기의 특수기 점수 — 등급·강화와 무관한 정액이다 (전투력 설계 3.1). 화면 전투력도 같은 함수를 쓴다.
		public static int GetWeaponSkillPower(int weaponItemId)
		{
			Table_Equipment.Row weapon = Table_Equipment.Get(weaponItemId);
			return (weapon != null) ? weapon.SpecialBattlePower : 0;
		}

		// 슬롯에 장착한 룬의 점수 합 (전투력 설계 3.4). 화면 전투력도 같은 함수를 쓴다.
		public static int SumEquippedRunes(RuneDto rune)
		{
			if (rune == null || rune.slots == null)
			{
				return 0;
			}

			int sum = 0;
			for (int i = 0; i < rune.slots.Count; i++)
			{
				OwnedRuneDto owned = RuneRules.Find(rune, rune.slots[i]);
				if (owned == null)
				{
					continue;
				}

				sum += RuneRules.GetBattlePower(owned.runeId, owned.level, owned.star);
			}

			return sum;
		}

		// ── 출처별 적용 ───────────────────────────────────────────────

		// 캐릭터 기본값 = BaseValue + PerLevel × (Level - 1) (스킬성장 설계 2.3).
		private static void applyCharacterBase(Dictionary<Stat, Bucket> buckets, int level)
		{
			Dictionary<int, Table_CharacterStat.Row>.Enumerator e = Table_CharacterStat.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_CharacterStat.Row row = e.Current.Value;

				Part part;
				if (_parts.TryGetValue(row.StatDetailID, out part) == false || part.kind != StatDetailTypes.Base)
				{
					continue;
				}

				// SetBase 는 절대 대입이다 — 같은 StatDetail 행이 둘이면 마지막 값이 남는다.
				getBucket(buckets, part.stat).baseValue = CharacterRules.GetBaseValue(row, level);
			}
		}

		// 장착 장비의 옵션. 손에 든 무기(없으면 null)를 돌려준다 — 평타를 정한다.
		private static EquipmentInstanceDto applyEquipment(Dictionary<Stat, Bucket> buckets, HashSet<EDT.Skill> skills, LoadoutDto loadout, InventoryDto inventory)
		{
			EquipmentInstanceDto weapon = null;
			if (loadout == null || loadout.slots == null || inventory == null)
			{
				return null;
			}

			for (int slot = 1; slot < loadout.slots.Length; slot++)
			{
				EquipmentInstanceDto instance = findEquipment(inventory, loadout.slots[slot]);
				if (instance == null)
				{
					continue;
				}

				if (slot == (int)EquipSlotTypes.Weapon)
				{
					weapon = instance;
				}

				Table_Equipment.Row equipment = Table_Equipment.Get(instance.itemId);
				if (equipment == null)
				{
					continue;
				}

				int level = instance.level > 0 ? instance.level : 1;

				// 기본 옵션 — 현재 등급 행 하나. Val 은 0레벨 기준값이다.
				Table_EquipOption.Row current = getEquipOption(equipment.EquipOptionGroupID, instance.grade);
				if (current != null)
				{
					applyOption(buckets, skills, current.Opt1_ID, current.Opt1_Val + current.Opt1_Step * level);
					applyOption(buckets, skills, current.Opt2_ID, current.Opt2_Val + current.Opt2_Step * level);
					applyOption(buckets, skills, current.Opt3_ID, current.Opt3_Val + current.Opt3_Step * level);
					applyOption(buckets, skills, current.Opt4_ID, current.Opt4_Val + current.Opt4_Step * level);
				}

				// 해금 옵션 — 현재 등급 이하 전부 누적.
				float t = EquipmentQuality.ToRate(instance.quality);
				for (int g = (int)ItemGradeType.Normal; g <= instance.grade; g++)
				{
					Table_EquipOption.Row row = getEquipOption(equipment.EquipOptionGroupID, g);
					if (row == null || row.UnlockOpt_ID == Option.None)
					{
						continue;
					}

					applyOption(buckets, skills, row.UnlockOpt_ID, row.UnlockOpt_MinVal + (row.UnlockOpt_MaxVal - row.UnlockOpt_MinVal) * t);
				}
			}

			return weapon;
		}

		// 현재 무기의 평타 — 무기가 없으면 기본공격이 없다. 특수기는 정액 점수(GetWeaponSkillPower)로 따로 센다.
		private static void applyWeapon(HashSet<EDT.Skill> skills, EquipmentInstanceDto weapon)
		{
			if (weapon == null)
			{
				return;
			}

			Table_Equipment.Row weaponRow = Table_Equipment.Get(weapon.itemId);
			if (weaponRow != null && weaponRow.WeaponType != WeaponType.None)
			{
				addSkill(skills, weaponRow.NormalAttackSkill);
			}
		}

		// 보유한 펫 전부의 옵션 — 장착 여부와 무관하다.
		private static void applyPets(Dictionary<Stat, Bucket> buckets, PetDto pet)
		{
			if (pet == null || pet.pets == null)
			{
				return;
			}

			for (int i = 0; i < pet.pets.Count; i++)
			{
				PetEntryDto entry = pet.pets[i];
				if (entry == null || entry.level <= 0)
				{
					continue;
				}

				Table_Pet.Row row = Table_Pet.Get(entry.petId);
				if (row == null || row.ID == 0 || row.Opt_ID == Option.None)
				{
					continue;
				}

				applyStatOnly(buckets, row.Opt_ID, row.Opt_Val + row.Opt_Step * (entry.level - 1));
			}
		}

		// 현재 작위 행의 옵션 2개 — 행이 그 작위까지의 누적 값을 가진다.
		private static void applyMercenaryRank(Dictionary<Stat, Bucket> buckets, MercenaryDto mercenary)
		{
			Table_MercenaryRank.Row row = MercenaryRules.GetRow(mercenary);
			if (row == null)
			{
				return;
			}

			applyStatOnly(buckets, row.Opt1_ID, row.Opt1_Val);
			applyStatOnly(buckets, row.Opt2_ID, row.Opt2_Val);
		}

		// 받은 도감 완성 보너스의 옵션 — 받지 않은 완성은 들어가지 않는다(도감 설계 5.3).
		private static void applyCodex(Dictionary<Stat, Bucket> buckets, CodexDto codex)
		{
			List<Table_CodexCompletion.Row> rows = new List<Table_CodexCompletion.Row>();
			CodexRules.CollectClaimedBonuses(codex, rows);
			for (int i = 0; i < rows.Count; i++)
			{
				applyStatOnly(buckets, rows[i].Opt1_ID, rows[i].Opt1_Val);
				applyStatOnly(buckets, rows[i].Opt2_ID, rows[i].Opt2_Val);
			}
		}

		// 특성 점수 · 각인 시작 노드 — 특성 단계 · 각인 노드는 스탯을 올려도 정액 점수로만 센다(특성 설계 7.4).
		private static void applyTalent(Dictionary<Stat, Bucket> buckets, TalentDto talent)
		{
			if (talent == null)
			{
				return;
			}

			int traitCount = (talent.traits != null) ? talent.traits.Count : 0;
			for (int i = 0; i < traitCount; i++)
			{
				Table_TalentTrait.Row trait = Table_TalentTrait.Get(talent.traits[i].id);
				if (trait != null)
				{
					applyStatOnly(buckets, trait.Opt_ID, TalentRules.GetTraitValue(trait, talent.traits[i].point));
				}
			}

			int nodeCount = (talent.engraveNodes != null) ? talent.engraveNodes.Count : 0;
			for (int i = 0; i < nodeCount; i++)
			{
				Table_TalentNode.Row row = Table_TalentNode.Get(talent.engraveNodes[i]);
				if (row != null && row.NodeType == TalentNodeType.EngraveStart)
				{
					applyStatOnly(buckets, row.Opt_ID, row.Opt_Val);
				}
			}
		}

		// ── 합산 ──────────────────────────────────────────────────────

		private static float sumStats(Dictionary<Stat, Bucket> buckets)
		{
			float total = 0f;

			Dictionary<int, Table_BattlePower_Stat.Row>.Enumerator e = Table_BattlePower_Stat.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_BattlePower_Stat.Row row = e.Current.Value;
				if (row.SourceStat == Stat.None || row.Weight == 0f)
				{
					continue;
				}

				float value = 0f;
				Bucket b;
				if (buckets.TryGetValue(row.SourceStat, out b) == true)
				{
					value = (b.baseValue + b.add) * (1f + b.ratio) * (1f + b.amp);
				}

				value = applyClamp(row.SourceStat, value);

				float baseline;
				if (_baselines.TryGetValue(row.SourceStat, out baseline) == true)
				{
					value -= baseline;
					if (value < 0f)
					{
						value = 0f;
					}
				}

				total += value * row.Weight;
			}

			return total;
		}

		// SkillGrant 옵션만 점수가 된다 — Stat 옵션은 이미 스탯에 녹아 있다.
		private static float sumOptions(HashSet<EDT.Skill> skills)
		{
			float total = 0f;

			Dictionary<int, Table_BattlePower_Option.Row>.Enumerator e = Table_BattlePower_Option.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_BattlePower_Option.Row row = e.Current.Value;
				if (row.SourceOption == Option.None || row.Point == 0f)
				{
					continue;
				}

				OptionEntry entry;
				if (_options.TryGetValue(row.SourceOption, out entry) == false || entry.type != OptionTypes.SkillGrant)
				{
					continue;
				}

				if (entry.skill != EDT.Skill.None && skills.Contains(entry.skill) == true)
				{
					total += row.Point;
				}
			}

			return total;
		}

		// ── 옵션 적용 ─────────────────────────────────────────────────

		// 장비 — Stat 은 스탯에, SkillGrant 는 보유 스킬에. SkillLevel·Modifier 는 스탯 식에 들어가지 않는다.
		private static void applyOption(Dictionary<Stat, Bucket> buckets, HashSet<EDT.Skill> skills, Option option, float value)
		{
			OptionEntry entry;
			if (option == Option.None || _options.TryGetValue(option, out entry) == false)
			{
				return;
			}

			if (entry.type == OptionTypes.Stat)
			{
				addModifier(buckets, entry.statDetail, value);
			}
			else if (entry.type == OptionTypes.SkillGrant)
			{
				addSkill(skills, entry.skill);
			}
		}

		// 레벨 보너스·펫 — Stat 옵션만 허용하고 0 은 붙이지 않는다.
		private static void applyStatOnly(Dictionary<Stat, Bucket> buckets, Option option, float value)
		{
			OptionEntry entry;
			if (value == 0f || _options.TryGetValue(option, out entry) == false || entry.type != OptionTypes.Stat)
			{
				return;
			}

			addModifier(buckets, entry.statDetail, value);
		}

		// Add / Ratio / Amp 레이어만 받는다(Base 는 캐릭터 기본값 전용).
		private static void addModifier(Dictionary<Stat, Bucket> buckets, StatDetail detail, float value)
		{
			Part part;
			if (_parts.TryGetValue(detail, out part) == false)
			{
				return;
			}

			Bucket b = getBucket(buckets, part.stat);
			switch (part.kind)
			{
				case StatDetailTypes.Add:
					b.add += value;
					break;

				case StatDetailTypes.Ratio:
					b.ratio += value;
					break;

				case StatDetailTypes.Amp:
					b.amp += value;
					break;
			}
		}

		private static void addSkill(HashSet<EDT.Skill> skills, EDT.Skill skill)
		{
			if (skill != EDT.Skill.None)
			{
				skills.Add(skill);
			}
		}

		// ── 조회 ──────────────────────────────────────────────────────

		private static Bucket getBucket(Dictionary<Stat, Bucket> buckets, Stat stat)
		{
			Bucket b;
			if (buckets.TryGetValue(stat, out b) == false)
			{
				b = new Bucket();
				buckets[stat] = b;
			}

			return b;
		}

		// Min/Max 가 0 이면 그 방향의 제한이 없다.
		private static float applyClamp(Stat stat, float value)
		{
			Table_Stat.Row row = Table_Stat.Get(stat);
			if (row == null)
			{
				return value;
			}

			if (row.MinValue != 0f && value < row.MinValue)
			{
				value = row.MinValue;
			}

			if (row.MaxValue != 0f && value > row.MaxValue)
			{
				value = row.MaxValue;
			}

			return value;
		}

		private static EquipmentInstanceDto findEquipment(InventoryDto inventory, long uid)
		{
			if (uid <= 0 || inventory.equipments == null)
			{
				return null;
			}

			for (int i = 0; i < inventory.equipments.Count; i++)
			{
				EquipmentInstanceDto equipment = inventory.equipments[i];
				if (equipment != null && equipment.uid == uid)
				{
					return equipment;
				}
			}

			return null;
		}

		private static Table_EquipOption.Row getEquipOption(int groupId, int grade)
		{
			Table_EquipOption.Row row;
			_equipOptions.TryGetValue(equipOptionKey(groupId, grade), out row);
			return row;
		}

		private static long equipOptionKey(int groupId, int grade)
		{
			return ((long)groupId << 32) | (uint)grade;
		}

		// ── 인덱스 구축 ───────────────────────────────────────────────

		private static void ensureBuilt()
		{
			if (_built == true)
			{
				return;
			}

			buildParts();
			buildBaselines();
			buildOptions();
			buildEquipOptions();

			_built = true;
		}

		private static void buildParts()
		{
			Dictionary<StatDetail, Table_StatDetail.Row>.Enumerator e = Table_StatDetail.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_StatDetail.Row row = e.Current.Value;
				if (row.ID == StatDetail.None || row.StatID == Stat.None || row.StatDetailType == StatDetailTypes.None)
				{
					continue;
				}

				Part part;
				part.stat = row.StatID;
				part.kind = row.StatDetailType;
				_parts[row.ID] = part;
			}
		}

		// Percent 스탯의 기본값 — 아무것도 안 한 상태가 점수를 차지하지 않게 뺀다.
		private static void buildBaselines()
		{
			Dictionary<int, Table_CharacterStat.Row>.Enumerator e = Table_CharacterStat.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_CharacterStat.Row row = e.Current.Value;

				Part part;
				if (_parts.TryGetValue(row.StatDetailID, out part) == false || part.kind != StatDetailTypes.Base)
				{
					continue;
				}

				Table_Stat.Row stat = Table_Stat.Get(part.stat);
				if (stat == null || stat.ValueType != StatValueTypes.Percent)
				{
					continue;
				}

				_baselines[part.stat] = row.BaseValue;
			}
		}

		// OptionTarget 문자열을 OptionType 에 맞는 enum 으로 해석한다(클라 OptionCatalog 와 같은 규칙).
		private static void buildOptions()
		{
			Dictionary<Option, Table_Option.Row>.Enumerator e = Table_Option.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_Option.Row row = e.Current.Value;
				if (row.ID == Option.None || string.IsNullOrEmpty(row.OptionTarget) == true)
				{
					continue;
				}

				OptionEntry entry = default(OptionEntry);
				entry.type = row.OptionType;

				if (row.OptionType == OptionTypes.Stat)
				{
					if (Enum.TryParse<StatDetail>(row.OptionTarget, false, out entry.statDetail) == false)
					{
						continue;
					}
				}
				else if (row.OptionType == OptionTypes.SkillGrant)
				{
					if (Enum.TryParse<EDT.Skill>(row.OptionTarget, false, out entry.skill) == false)
					{
						continue;
					}
				}
				else
				{
					// SkillLevel·Modifier 는 전투력에 쓰이지 않는다.
					continue;
				}

				_options[row.ID] = entry;
			}
		}

		private static void buildEquipOptions()
		{
			Dictionary<int, Table_EquipOption.Row>.Enumerator e = Table_EquipOption.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_EquipOption.Row row = e.Current.Value;
				if (row.GroupID <= 0 || row.ItemGrade == ItemGradeType.None)
				{
					continue;
				}

				_equipOptions[equipOptionKey(row.GroupID, (int)row.ItemGrade)] = row;
			}
		}
	}
}
