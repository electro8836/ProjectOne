using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using EDT;
using ProjectOne.Field;
using ProjectOne.Items;
using ProjectOne.Shared;
using ProjectOne.UserData;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 제작 모드의 방어구 · 장신구 목록 — 파츠 · 성향 필터 · 티어 묶음 · 펼친 제작 칸 (빌드 지침 8.8, 제작시스템 설계 2.3).
	public sealed partial class CraftPresenter
	{
		private async UniTask renderGearAsync(CancellationToken ct)
		{
			buildGearEntries();

			Table_ForgeRecipe.Row selected = Table_ForgeRecipe.Get(_selectedRecipeId);
			GearDetailData detail = null;
			if (selected != null && isSelectedShown() == true)
			{
				buildStage(selected);
				buildGearDetail(selected);
				detail = _gearDetail;
			}

			await view.RenderGearListAsync(_gearEntries, _selectedRecipeId, detail, _stage, ct);
		}

		// 지금 파츠 · 성향의 제작법을 티어 묶음(높은 티어가 위)으로 나열한다. 접힌 묶음은 머리줄만 넣는다.
		private void buildGearEntries()
		{
			_recipes.Clear();
			Dictionary<int, Table_ForgeRecipe.Row>.Enumerator e = Table_ForgeRecipe.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				if (matchesRecipeTab(e.Current.Value) == true)
				{
					_recipes.Add(e.Current.Value);
				}
			}

			_recipes.Sort(compareGearRecipe);

			// 잠김은 티어마다 한 번만 구한다 — 월드 열림 판정이 지역 테이블을 훑는다.
			for (int tier = 0; tier <= MAX_TIER; tier++)
			{
				_tierLocked[tier] = FieldProgress.IsWorldOpen(tier) == false;
			}

			if (_tierOpenDirty == true)
			{
				openDefaultTier();
			}

			_gearEntries.Clear();
			int currentTier = -1;
			for (int i = 0; i < _recipes.Count; i++)
			{
				Table_ForgeRecipe.Row recipe = _recipes[i];
				int tier = ForgeRules.GetTier(recipe.ResultItemID);
				bool locked = isTierLocked(tier);
				if (tier != currentTier)
				{
					currentTier = tier;
					GearEntryData header = default(GearEntryData);
					header.isHeader = true;
					header.tier = tier;
					header.open = isTierOpen(tier);
					header.locked = locked;
					_gearEntries.Add(header);
				}

				if (isTierOpen(tier) == false)
				{
					continue;
				}

				_gearEntries.Add(buildGearRow(recipe, tier, locked));
			}
		}

		private GearEntryData buildGearRow(Table_ForgeRecipe.Row recipe, int tier, bool locked)
		{
			Table_Item.Row item = Table_Item.Get(recipe.ResultItemID);
			Table_Equipment.Row equipment = Table_Equipment.Get(recipe.ResultItemID);

			GearEntryData row = default(GearEntryData);
			row.tier = tier;
			row.locked = locked;
			row.recipeId = recipe.ID;
			row.resultItemId = recipe.ResultItemID;
			row.grade = getResultGrade(recipe, null, item);
			row.name = (item != null) ? Loc.Get(item.Name) : recipe.ResultItemID.ToString();
			row.tag = (equipment != null) ? getTendencyLabel(equipment.Tendency) : string.Empty;
			row.effect = buildEffectLine(equipment);
			row.state = (locked == true) ? RecipeState.Locked : getState(recipe, null);
			row.owned = countOwned(recipe.ResultItemID);
			return row;
		}

		// 펼친 제작 칸의 글 — 기본 스탯(제작 등급 · 강화 0) 줄과 효과 전문.
		private void buildGearDetail(Table_ForgeRecipe.Row recipe)
		{
			Table_Equipment.Row equipment = Table_Equipment.Get(recipe.ResultItemID);
			_gearDetail.effect = (equipment != null && equipment.EffectDesc != Localization.None) ? Loc.Get(equipment.EffectDesc) : string.Empty;

			_textBuilder.Clear();
			Table_EquipOption.Row option = (equipment != null) ? EquipmentCatalog.GetOption(equipment.EquipOptionGroupID, getResultGrade(recipe, null, null)) : null;
			if (option != null)
			{
				appendStat(option.Opt1_ID, option.Opt1_Val);
				appendStat(option.Opt2_ID, option.Opt2_Val);
				appendStat(option.Opt3_ID, option.Opt3_Val);
				appendStat(option.Opt4_ID, option.Opt4_Val);
			}

			_gearDetail.stats = _textBuilder.ToString();
		}

		private void appendStat(Option option, float value)
		{
			StatDetail detail;
			if (option == Option.None || StatOptionText.TryGetStatDetail(option, out detail) == false)
			{
				return;
			}

			if (_textBuilder.Length > 0)
			{
				_textBuilder.Append('\n');
			}

			_textBuilder.Append(StatOptionText.FormatStat(detail, value, false));
		}

		// 효과 한 줄 — 효과 장비는 효과 문장, 깡스탯 장비는 형별 스탯 2칸의 이름.
		// 형별 스탯은 파츠 기본(1번 칸) 뒤에 온다. 형 스탯이 파츠 기본과 같으면(투구 강골형의 체력) 1번 칸에 합쳐져 있으므로 1번 칸도 적는다.
		private string buildEffectLine(Table_Equipment.Row equipment)
		{
			if (equipment == null)
			{
				return string.Empty;
			}

			if (equipment.EffectDesc != Localization.None)
			{
				return Loc.Get(equipment.EffectDesc);
			}

			Table_EquipOption.Row option = EquipmentCatalog.GetOption(equipment.EquipOptionGroupID, ItemGradeType.Normal);
			if (option == null)
			{
				return string.Empty;
			}

			_textBuilder.Clear();
			if (countOptions(option) <= 2)
			{
				appendStatName(option.Opt1_ID);
			}

			appendStatName(option.Opt2_ID);
			appendStatName(option.Opt3_ID);
			appendStatName(option.Opt4_ID);
			return _textBuilder.ToString();
		}

		private static int countOptions(Table_EquipOption.Row option)
		{
			int count = 0;
			count += (option.Opt1_ID != Option.None) ? 1 : 0;
			count += (option.Opt2_ID != Option.None) ? 1 : 0;
			count += (option.Opt3_ID != Option.None) ? 1 : 0;
			count += (option.Opt4_ID != Option.None) ? 1 : 0;
			return count;
		}

		private void appendStatName(Option option)
		{
			StatDetail detail;
			if (option == Option.None || StatOptionText.TryGetStatDetail(option, out detail) == false)
			{
				return;
			}

			if (_textBuilder.Length > 0)
			{
				_textBuilder.Append(" · ");
			}

			_textBuilder.Append(StatOptionText.GetStatName(detail));
		}

		// 처음에 펼칠 묶음 — 열린 가장 높은 티어. 열린 티어가 없으면 가장 낮은 티어.
		private void openDefaultTier()
		{
			resetTierOpen();
			int lowest = -1;
			int highestOpen = -1;
			for (int i = 0; i < _recipes.Count; i++)
			{
				int tier = ForgeRules.GetTier(_recipes[i].ResultItemID);
				if (lowest < 0 || tier < lowest)
				{
					lowest = tier;
				}

				if (isTierLocked(tier) == false && tier > highestOpen)
				{
					highestOpen = tier;
				}
			}

			int open = (highestOpen >= 0) ? highestOpen : lowest;
			if (open >= 0 && open <= MAX_TIER)
			{
				_tierOpen[open] = true;
			}
		}

		private void resetTierOpen()
		{
			System.Array.Clear(_tierOpen, 0, _tierOpen.Length);
			_tierOpenDirty = false;
		}

		private bool isTierOpen(int tier)
		{
			return tier >= 0 && tier <= MAX_TIER && _tierOpen[tier] == true;
		}

		// 고른 제작법이 지금 목록에 펼쳐져 있는가 — 아니면 제작 칸을 열지 않는다.
		private bool isSelectedShown()
		{
			for (int i = 0; i < _gearEntries.Count; i++)
			{
				if (_gearEntries[i].isHeader == false && _gearEntries[i].recipeId == _selectedRecipeId)
				{
					return true;
				}
			}

			return false;
		}

		// 잠김 — 그 티어 재료를 주는 월드(월드 번호 = 티어)에 아직 가지 못했다. buildGearEntries 가 미리 구해 둔 값이다.
		private bool isTierLocked(int tier)
		{
			return tier < 0 || tier > MAX_TIER || _tierLocked[tier] == true;
		}

		private bool matchesTendency(Table_Equipment.Row equipment)
		{
			return _tendency <= 0 || _tendency >= TENDENCY_VALUES.Length || equipment.Tendency == TENDENCY_VALUES[_tendency];
		}

		private static string getTendencyLabel(EquipTendency tendency)
		{
			int index = System.Array.IndexOf(TENDENCY_VALUES, tendency);
			return (index > 0) ? Loc.Get(TENDENCY_LABELS[index]) : string.Empty;
		}

		private static int countOwned(int itemId)
		{
			IReadOnlyList<EquipmentInstance> all = Account.Instance.Inventory.GetAllEquipments();
			int count = 0;
			for (int i = 0; i < all.Count; i++)
			{
				if (all[i].itemId == itemId)
				{
					count++;
				}
			}

			return count;
		}

		// 티어 내림차순 → ID 오름차순.
		private static int compareGearRecipe(Table_ForgeRecipe.Row a, Table_ForgeRecipe.Row b)
		{
			int sa = ForgeRules.GetTier(a.ResultItemID);
			int sb = ForgeRules.GetTier(b.ResultItemID);
			if (sa != sb)
			{
				return sb.CompareTo(sa);
			}

			return a.ID.CompareTo(b.ID);
		}
	}
}
