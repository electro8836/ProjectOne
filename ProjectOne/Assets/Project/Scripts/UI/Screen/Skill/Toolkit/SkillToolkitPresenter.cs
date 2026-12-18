using System.Collections.Generic;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using EDT;
using UnityEngine;
using ProjectOne.Event;
using ProjectOne.Network;
using ProjectOne.Shared;
using ProjectOne.SkillBooks;
using ProjectOne.UserData;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 스킬 화면(UI Toolkit) Presenter — 공용 스킬 슬롯 4칸 장착 + 목록 + 상세 팝업(레벨업·승급) (스킬성장 설계 10장).
	//
	// 장착 흐름:
	//   스킬 행(또는 스킬이 든 칸)을 누르면 상세 팝업이 뜬다.
	//   팝업의 [장착] 은 빈 칸을 찾아 넣고, 빈 칸이 없으면 팝업을 닫고 바꿀 칸을 고르게 한다
	//   (넣을 수 있는 칸이 금색으로 빛나고, 그 칸을 누르면 장착 — 다른 칸에 있던 스킬이면 맞바꿈).
	//   장착 중인 스킬이면 같은 버튼이 [해제] 다.
	// 막힘 판정은 SkillBook 의 Get*Block 만 본다. 슬롯 저장은 창을 닫을 때 FlushSkillSlotsIfDirty 가 묶어 보낸다.
	public sealed class SkillToolkitPresenter : Presenter<SkillToolkitUI>
	{
		// 기본은 등급순이다 — 정렬 버튼이 등급순 ↔ 레벨순을 오간다 (설계 10.3).
		private enum SortModes
		{
			Grade = 0,		// 보유 → 등급 → 레벨 → 테이블 순
			Level = 1		// 보유 → 레벨 → 등급 → 테이블 순
		}

		private const int SORT_MODE_COUNT = 2;
		private const string SORT_MODE_PREF_KEY = "SkillSortMode";

		private SortModes _sortMode = SortModes.Grade;

		private int _selectedId;
		private bool _isPopupOpen;
		private bool _awaitingSlot;		// [장착] 을 눌렀는데 빈 칸이 없다 — 바꿀 칸을 누르길 기다린다
		private bool _pendingPromote;

		private readonly List<Table_CommonSkill.Row> _rows = new List<Table_CommonSkill.Row>();
		private readonly List<SkillSlotViewData> _slotData = new List<SkillSlotViewData>();
		private readonly List<SkillRowViewData> _rowData = new List<SkillRowViewData>();
		private readonly StringBuilder _builder = new StringBuilder();

		// 비교자가 SkillBook 을 봐야 해서 필드에 걸어 둔다 (람다를 쓰지 않는 대신).
		private SkillBook _sortBook;

		protected override void OnInitialize()
		{
			view.OnSortClicked += onSortClicked;
			view.OnSkillClicked += onSkillClicked;
			view.OnSlotClicked += onSlotClicked;
			view.OnEquipClicked += onEquipClicked;
			view.OnLevelUpClicked += onLevelUpClicked;
			view.OnPromoteClicked += onPromoteClicked;
			view.OnPopupCloseClicked += onPopupCloseClicked;
			view.OnSlotHintCancelClicked += onSlotHintCancelClicked;

			EventManager.Instance.Subscribe<SkillBookChangeEvent>(onSkillBookChanged);
			EventManager.Instance.Subscribe<ResourceChangeEvent>(onCurrencyChanged);

			_sortMode = (SortModes)Mathf.Clamp(PlayerPrefs.GetInt(SORT_MODE_PREF_KEY, 0), 0, SORT_MODE_COUNT - 1);
		}

		protected override void OnDispose()
		{
			view.OnSortClicked -= onSortClicked;
			view.OnSkillClicked -= onSkillClicked;
			view.OnSlotClicked -= onSlotClicked;
			view.OnEquipClicked -= onEquipClicked;
			view.OnLevelUpClicked -= onLevelUpClicked;
			view.OnPromoteClicked -= onPromoteClicked;
			view.OnPopupCloseClicked -= onPopupCloseClicked;
			view.OnSlotHintCancelClicked -= onSlotHintCancelClicked;

			EventManager.Instance.Unsubscribe<SkillBookChangeEvent>(onSkillBookChanged);
			EventManager.Instance.Unsubscribe<ResourceChangeEvent>(onCurrencyChanged);
		}

		public override UniTask OnOpenAsync(CancellationToken ct)
		{
			clearSelection();
			view.SetSortLabel(getSortLabel(_sortMode));
			view.ScrollListToTop();
			render();
			return UniTask.CompletedTask;
		}

		// 창을 닫을 때 바뀐 슬롯과 모아 둔 레벨업을 서버에 보낸다 — 조작마다 보내지 않고 여기서 한 번에 묶는다.
		public override UniTask OnCloseAsync()
		{
			SkillLevelUpBatcher.Instance.Flush();
			NetworkManager.Instance.FlushSkillSlotsIfDirty();
			return UniTask.CompletedTask;
		}

		// ── View 입력 핸들러 ──────────────────────────────────────────────

		private void onSortClicked()
		{
			_sortMode = (SortModes)(((int)_sortMode + 1) % SORT_MODE_COUNT);
			PlayerPrefs.SetInt(SORT_MODE_PREF_KEY, (int)_sortMode);
			PlayerPrefs.Save();

			view.SetSortLabel(getSortLabel(_sortMode));
			view.ScrollListToTop();
			render();
		}

		// 스킬 행 → 상세 팝업 (행 순서는 정렬한 _rows 순서)
		private void onSkillClicked(int index)
		{
			if (index < 0 || index >= _rows.Count)
			{
				return;
			}

			openPopup(_rows[index].ID);
		}

		private void onSlotClicked(int index)
		{
			// 칸 고르는 중이면 빛나는 칸에 장착
			if (isTargetSlot(index) == true)
			{
				equip(index);
				return;
			}

			// 아니면 그 칸의 스킬 상세를 연다(빈 칸은 무시).
			int id = Account.Instance.Skills.GetSlot(index);
			if (id != 0)
			{
				openPopup(id);
			}
		}

		private void openPopup(int id)
		{
			_selectedId = id;
			_isPopupOpen = true;
			_awaitingSlot = false;
			render();
		}

		private void onPopupCloseClicked()
		{
			clearSelection();
			render();
		}

		private void onSlotHintCancelClicked()
		{
			clearSelection();
			render();
		}

		private void clearSelection()
		{
			_selectedId = 0;
			_isPopupOpen = false;
			_awaitingSlot = false;
		}

		// 장착 중이면 해제, 아니면 앞쪽 빈 칸에 장착 — 빈 칸이 없으면 바꿀 칸을 고르게 한다.
		private void onEquipClicked()
		{
			SkillBook book = Account.Instance.Skills;
			if (_selectedId == 0 || book.IsOwned(_selectedId) == false)
			{
				return;
			}

			int index = book.IndexOfSlot(_selectedId);
			if (index >= 0)
			{
				// 상태를 먼저 비운다 — 성공하면 SkillBookChangeEvent 가 그 상태로 다시 그린다.
				clearSelection();
				if (book.TrySetSlot(index, 0) == false)
				{
					render();
				}

				return;
			}

			for (int i = 0; i < SkillRules.SlotCount; i++)
			{
				if (book.GetSlot(i) == 0 && book.GetSlotBlock(i, _selectedId) == SkillSlotBlock.None)
				{
					equip(i);
					return;
				}
			}

			// 빈 칸이 없다 — 팝업을 닫고 바꿀 칸을 고르게 한다
			_isPopupOpen = false;
			_awaitingSlot = true;
			render();
		}

		private void equip(int index)
		{
			int id = _selectedId;

			// 상태를 먼저 비운다 — 성공하면 SkillBookChangeEvent 가 그 상태로 다시 그린다.
			clearSelection();
			if (Account.Instance.Skills.TrySetSlot(index, id) == false)
			{
				render();
			}
		}

		// 레벨업은 즉시 적용하고 묶어 보낸다(SkillLevelUpBatcher).
		private void onLevelUpClicked()
		{
			SkillLevelUpBatcher.Instance.TryLevelUp(_selectedId);
		}

		// 승급은 서버에 요청하고, 차감·변경은 응답에서 반영한다 — 수량을 소모하는 되돌리기 어려운 조작이다.
		private void onPromoteClicked()
		{
			if (_pendingPromote == true || Account.Instance.Skills.GetPromoteBlock(_selectedId) != SkillPromoteBlock.None)
			{
				return;
			}

			// 모아 둔 레벨업이 서버에 먼저 들어가야 최대 레벨 판정이 맞는다.
			SkillLevelUpBatcher.Instance.Flush();

			SkillPromoteRequest request = new SkillPromoteRequest();
			request.skillId = _selectedId;
			_pendingPromote = true;
			NetworkManager.Instance.RequestSkillPromote(request, onPromoteResponse);
		}

		// 계정 반영은 창이 닫혔어도 한다 — 서버에는 이미 저장됐다. 화면 갱신은 SkillBookChangeEvent 가 한다.
		private void onPromoteResponse(bool success, SkillGrowthResponse data, string error)
		{
			_pendingPromote = false;

			if (success == false || data == null)
			{
				Debug.LogWarning($"[SkillToolkitPresenter] 스킬 승급 실패: {error}");
				return;
			}

			Account.Instance.Skills.ApplyGrowthResponse(data, true);
		}

		private void onSkillBookChanged(SkillBookChangeEvent e)
		{
			render();
		}

		// 스크롤·정령석이 바뀌면 버튼 잠금·비용 색이 달라진다.
		private void onCurrencyChanged(ResourceChangeEvent e)
		{
			if (_isPopupOpen == true)
			{
				render();
			}
		}

		// ── 렌더 ──────────────────────────────────────────────────────────

		private void render()
		{
			SkillBook book = Account.Instance.Skills;
			int unlocked = SkillBook.UnlockedSlotCount;

			_slotData.Clear();
			for (int i = 0; i < SkillRules.SlotCount; i++)
			{
				int id = book.GetSlot(i);
				Table_Skill.Row skillRow = CommonSkillCatalog.GetSkill(id);

				SkillSlotViewData data;
				data.iconAddress = skillRow != null ? skillRow.Icon : string.Empty;
				data.grade = book.GetGrade(id);
				data.label = id != 0 ? "Lv." + book.GetLevel(id).ToString() : string.Empty;
				data.isEmpty = id == 0;
				data.isSelected = id != 0 && id == _selectedId;
				data.isTarget = isTargetSlot(i);
				data.isSealed = i >= unlocked;
				if (data.isSealed == true)
				{
					data.label = Loc.Format(Localization.Common_RankName, getUnlockRankName(i));
				}

				_slotData.Add(data);
			}

			_rows.Clear();
			for (int i = 0; i < CommonSkillCatalog.All.Count; i++)
			{
				_rows.Add(CommonSkillCatalog.All[i]);
			}

			sortRows(book);

			_rowData.Clear();
			for (int i = 0; i < _rows.Count; i++)
			{
				_rowData.Add(buildRow(book, _rows[i]));
			}

			view.SetSlotHintVisible(_awaitingSlot);
			view.RenderPopup(buildPopup(book));
			view.RenderAsync(_slotData, _rowData, view.GetDestroyToken()).Forget();
		}

		private SkillRowViewData buildRow(SkillBook book, Table_CommonSkill.Row row)
		{
			Table_Skill.Row skillRow = Table_Skill.Get(row.SkillID);
			OwnedSkillDto owned = book.Find(row.ID);
			ItemGradeType grade = book.GetGrade(row.ID);

			SkillRowViewData data;
			data.iconAddress = skillRow != null ? skillRow.Icon : string.Empty;
			data.grade = grade;
			data.name = skillRow != null ? Loc.Get(skillRow.Name) : row.SkillID.ToString();
			data.categoryLabel = getCategoryLabel(row.Category);
			data.isOwned = owned != null;
			data.isEquipped = owned != null && book.IndexOfSlot(row.ID) >= 0;
			data.isSelected = row.ID == _selectedId;
			data.isInapplicable = data.isEquipped == true && appliesToWeapon(row) == false;

			if (owned == null)
			{
				data.infoText = gradeText(grade);
				data.stateText = Loc.Get(Localization.Common_Unowned);
			}
			else
			{
				data.infoText = gradeText(grade) + " · Lv." + owned.level.ToString() + " · " + Loc.Format(Localization.Common_OwnedCount, owned.count);
				data.stateText = data.isInapplicable ? Loc.Get(Localization.Skill_NoTarget) : (data.isEquipped ? Loc.Get(Localization.Common_Equipped) : string.Empty);
			}

			return data;
		}

		// 이 칸을 여는 가장 낮은 용병 계급 이름 (설계 7.4).
		private static string getUnlockRankName(int slotIndex)
		{
			for (int rank = MercenaryRules.FirstRank; Table_MercenaryRank.Get(rank) != null; rank++)
			{
				if (SkillRules.GetUnlockedSlotCount(rank) > slotIndex)
				{
					return Table_MercenaryRank.Get(rank).Name;
				}
			}

			return string.Empty;
		}

		// 칸 고르는 중이고, 고른 스킬을 그 칸에 넣을 수 있고, 이미 그 칸에 있지 않다.
		private bool isTargetSlot(int index)
		{
			SkillBook book = Account.Instance.Skills;
			if (_awaitingSlot == false || _selectedId == 0 || book.GetSlot(index) == _selectedId)
			{
				return false;
			}

			return book.GetSlotBlock(index, _selectedId) == SkillSlotBlock.None;
		}

		private SkillDetailViewData buildPopup(SkillBook book)
		{
			SkillDetailViewData data = default(SkillDetailViewData);
			Table_CommonSkill.Row row = CommonSkillCatalog.Get(_selectedId);
			if (_isPopupOpen == false || row == null)
			{
				return data;
			}

			Table_Skill.Row skillRow = Table_Skill.Get(row.SkillID);
			OwnedSkillDto owned = book.Find(_selectedId);
			ItemGradeType grade = book.GetGrade(_selectedId);
			int slotIndex = book.IndexOfSlot(_selectedId);
			bool locked = SkillBook.IsSlotLocked;

			data.isOpen = true;
			data.iconAddress = skillRow != null ? skillRow.Icon : string.Empty;
			data.grade = grade;
			data.name = skillRow != null ? Loc.Get(skillRow.Name) : row.SkillID.ToString();
			data.categoryLabel = getCategoryLabel(row.Category) + " · " + getPathLabel(row.Path);
			data.gradeText = gradeText(grade);
			data.description = (skillRow != null) ? Loc.Get(skillRow.Desc) : string.Empty;		// 모듈은 효과 행이 없다 — 설명문 + 아래 모듈 수치 줄
			data.isOwned = owned != null;
			data.isEquipped = slotIndex >= 0;
			data.canEquip = locked == false;

			if (owned == null)
			{
				data.levelText = string.Empty;
				data.stateText = Loc.Format(Localization.Skill_UnownedMax, ItemGradeNames.Get(row.MaxGrade));
				data.growthText = string.Empty;
				data.hint = Loc.Get(Localization.Skill_UnownedHint);
				return data;
			}

			int maxLevel = SkillRules.GetMaxLevel(grade);
			data.levelText = "Lv." + owned.level.ToString() + " / " + maxLevel.ToString();
			data.stateText = (slotIndex >= 0 ? Loc.Format(Localization.Skill_EquippedSlot, slotIndex + 1) + " · " : string.Empty) + Loc.Format(Localization.Common_OwnedCount, owned.count);
			data.growthText = buildGrowthText(row, owned, maxLevel);
			data.hint = locked == true ? Loc.Get(Localization.Skill_LockedHint) : string.Empty;
			if (locked == false && appliesToWeapon(row) == false)
			{
				data.hint = Loc.Get(Localization.Skill_NoTargetHint);
			}

			data.levelUp = buildLevelUpCost(book, owned);
			data.promote = buildPromoteCost(book, row, owned);
			return data;
		}

		// 형태별 모듈 값 — 현재 등급까지 붙은 행의 합(현재 레벨 → 다음 레벨) + 다음 등급에서 붙는 행 (설계 10.4·12.7).
		private string buildGrowthText(Table_CommonSkill.Row row, OwnedSkillDto owned, int maxLevel)
		{
			_builder.Length = 0;
			if (row.Category == ModuleCategory.Chain)
			{
				buildChainGrowth(row, owned, maxLevel);
				return _builder.ToString();
			}

			IReadOnlyList<Table_CommonSkillModule.Row> modules = CommonSkillCatalog.GetModuleRows(row.ID);
			for (int i = 0; i < modules.Count; i++)
			{
				Table_CommonSkillModule.Row module = modules[i];
				if ((int)module.Grade > owned.grade || isFirstOfKind(modules, i, owned.grade) == false)
				{
					continue;
				}

				float value = 0f;
				float perLevel = 0f;
				for (int j = i; j < modules.Count; j++)
				{
					if ((int)modules[j].Grade <= owned.grade && modules[j].Form == module.Form && modules[j].EffectType == module.EffectType)
					{
						value += modules[j].Value + modules[j].PerLevel * (owned.level - 1);
						perLevel += modules[j].PerLevel;
					}
				}

				appendLine(getModuleLabel(module.Form, module.EffectType) + " " + formatModule(module.EffectType, value));
				if (perLevel > 0f && owned.level < maxLevel)
				{
					_builder.Append("  →  ").Append(formatModule(module.EffectType, value + perLevel));
				}
			}

			ItemGradeType next = SkillRules.NextGrade((ItemGradeType)owned.grade);
			if (next != ItemGradeType.None && next <= row.MaxGrade)
			{
				for (int i = 0; i < modules.Count; i++)
				{
					if (modules[i].Grade == next)
					{
						appendLine(Loc.Format(Localization.Skill_OnPromote, ItemGradeNames.Get(next), getModuleLabel(modules[i].Form, modules[i].EffectType) + " "
							+ formatModule(modules[i].EffectType, modules[i].Value)));
					}
				}
			}

			return _builder.ToString();
		}

		// 연쇄 모듈 — 스스로 만드는 공격의 성장. 레벨 행(CommonSkillLevel)과 다음 등급 승급 행(CommonSkillGradeBonus) (설계 12.7).
		private void buildChainGrowth(Table_CommonSkill.Row row, OwnedSkillDto owned, int maxLevel)
		{
			IReadOnlyList<Table_CommonSkillLevel.Row> levels = CommonSkillCatalog.GetLevelRows(row.ID);
			for (int i = 0; i < levels.Count; i++)
			{
				float value = levels[i].PerLevel * (owned.level - 1);
				string label = getModifierLabel(levels[i].ModifierID);
				appendLine(label + " " + formatPoint(value));
				if (owned.level < maxLevel)
				{
					_builder.Append("  →  ").Append(formatPoint(value + levels[i].PerLevel));
				}
			}

			ItemGradeType next = SkillRules.NextGrade((ItemGradeType)owned.grade);
			if (next == ItemGradeType.None || next > row.MaxGrade)
			{
				return;
			}

			IReadOnlyList<Table_CommonSkillGradeBonus.Row> grades = CommonSkillCatalog.GetGradeRows(row.ID);
			for (int i = 0; i < grades.Count; i++)
			{
				if (grades[i].Grade == next)
				{
					appendLine(Loc.Format(Localization.Skill_OnPromote, ItemGradeNames.Get(next), Loc.Get(grades[i].Desc)));
				}
			}
		}

		private static string getModifierLabel(SkillModifier id)
		{
			Table_SkillModifier.Row modifier = Table_SkillModifier.Get(id);
			if (modifier == null)
			{
				return string.Empty;
			}

			switch (modifier.ParamKey)
			{
				case "Ratio":			return Loc.Get(Localization.Skill_ParamRatio);
				case "TriggerChance":	return Loc.Get(Localization.Skill_ParamChance);
			}

			return modifier.ParamKey;
		}

		// 계수·확률 증가분 — %p
		private static string formatPoint(float value)
		{
			return "+" + (value * 100f).ToString("0.#") + "%p";
		}

		// 같은 형태·효과의 행 중 지금 등급에서 붙는 첫 행인가 — 여러 등급 행을 한 줄로 합쳐 보이기 위해.
		private static bool isFirstOfKind(IReadOnlyList<Table_CommonSkillModule.Row> modules, int index, int ownedGrade)
		{
			Table_CommonSkillModule.Row module = modules[index];
			for (int i = 0; i < index; i++)
			{
				if ((int)modules[i].Grade <= ownedGrade && modules[i].Form == module.Form && modules[i].EffectType == module.EffectType)
				{
					return false;
				}
			}

			return true;
		}

		// 장착 무기의 평타·특수기 중 하나라도 이 모듈이 붙는가 (설계 12.4).
		private static bool appliesToWeapon(Table_CommonSkill.Row row)
		{
			ProjectOne.Items.EquipmentInstance weapon = Account.Instance.Loadout.GetEquipped(EquipSlotTypes.Weapon);
			if (weapon == null || weapon.Equipment == null)
			{
				return false;
			}

			Table_Skill.Row normal = Table_Skill.Get(weapon.Equipment.NormalAttackSkill);
			Table_Skill.Row equip = Table_Skill.Get(weapon.Equipment.SpecialSkill);
			if (normal != null && appliesToAttack(row, false, normal.Form) == true)
			{
				return true;
			}

			return equip != null && appliesToAttack(row, true, equip.Form) == true;
		}

		// 검기를 낀 타격은 투사체로도 나간다 — 그 경로에서는 투사체 해석 행도 붙는다 (설계 12.3 태그 변경).
		private static bool appliesToAttack(Table_CommonSkill.Row row, bool isWeaponSkill, AttackForm form)
		{
			if (CommonSkillCatalog.AppliesTo(row, isWeaponSkill, form) == true)
			{
				return true;
			}

			return form == AttackForm.Strike && hasEquippedWave(isWeaponSkill) == true
				&& CommonSkillCatalog.AppliesTo(row, isWeaponSkill, AttackForm.Projectile) == true;
		}

		private static bool hasEquippedWave(bool isWeaponSkill)
		{
			SkillBook book = Account.Instance.Skills;
			for (int slot = 0; slot < SkillRules.SlotCount; slot++)
			{
				Table_CommonSkill.Row equipped = CommonSkillCatalog.Get(book.GetSlot(slot));
				if (equipped == null)
				{
					continue;
				}

				if ((isWeaponSkill == true && equipped.Path == ModulePath.Normal) || (isWeaponSkill == false && equipped.Path == ModulePath.Weapon))
				{
					continue;
				}

				IReadOnlyList<Table_CommonSkillModule.Row> modules = CommonSkillCatalog.GetModuleRows(equipped.ID);
				for (int i = 0; i < modules.Count; i++)
				{
					if (modules[i].Form == AttackForm.Strike && modules[i].EffectType == ModuleEffectType.Wave)
					{
						return true;
					}
				}
			}

			return false;
		}

		private void appendLine(string text)
		{
			if (_builder.Length > 0)
			{
				_builder.Append('\n');
			}

			_builder.Append(text);
		}

		// 비용 표시는 Block 하나로 갈린다 — 버튼을 잠그는 조건이 곧 실행을 막는 조건이다.
		private SkillCostViewData buildLevelUpCost(SkillBook book, OwnedSkillDto owned)
		{
			SkillLevelUpBlock block = book.GetLevelUpBlock(owned.skillId);

			SkillCostViewData cost;
			cost.available = block == SkillLevelUpBlock.None;
			cost.notEnough = block == SkillLevelUpBlock.NotEnough;
			cost.limitText = Loc.Get(Localization.Common_MaxLevel);
			cost.iconAddress = getCurrencyIcon(SkillRules.LevelUpCurrency);
			cost.amountText = string.Empty;

			int amount;
			cost.hasCost = block != SkillLevelUpBlock.MaxLevel && SkillRules.TryGetLevelUpCost(owned.level, out amount);
			if (cost.hasCost == true)
			{
				SkillRules.TryGetLevelUpCost(owned.level, out amount);
				cost.amountText = amount.ToString("N0");
			}

			return cost;
		}

		// 승급 비용 — 정령석 · 동일 스킬 보유/필요 수량.
		private SkillCostViewData buildPromoteCost(SkillBook book, Table_CommonSkill.Row row, OwnedSkillDto owned)
		{
			SkillPromoteBlock block = book.GetPromoteBlock(owned.skillId);
			Table_CommonSkillGrade.Row gradeRow = SkillRules.GetGrade((ItemGradeType)owned.grade);

			SkillCostViewData cost;
			cost.available = block == SkillPromoteBlock.None;
			cost.notEnough = block == SkillPromoteBlock.NotEnoughStone || block == SkillPromoteBlock.NotEnoughCount;
			cost.limitText = Loc.Get(Localization.Common_MaxGrade);
			cost.iconAddress = getCurrencyIcon(SkillRules.PromoteCurrency);
			cost.amountText = string.Empty;
			cost.hasCost = block != SkillPromoteBlock.MaxGrade && gradeRow != null;

			if (cost.hasCost == true)
			{
				cost.amountText = gradeRow.PromoteStone.ToString("N0") + " · " + owned.count.ToString() + "/" + gradeRow.PromoteCount.ToString();
			}

			return cost;
		}

		// ── 정렬 ──────────────────────────────────────────────────────────

		private void sortRows(SkillBook book)
		{
			_sortBook = book;

			if (_sortMode == SortModes.Level)
			{
				_rows.Sort(compareByLevel);
			}
			else
			{
				_rows.Sort(compareByGrade);
			}

			_sortBook = null;
		}

		// 등급순: 보유 → 등급 높은 순 → 레벨 높은 순 → 테이블 순
		private int compareByGrade(Table_CommonSkill.Row a, Table_CommonSkill.Row b)
		{
			int c = compareOwned(a, b);
			if (c != 0)
			{
				return c;
			}

			c = compareGradeDesc(a, b);
			if (c != 0)
			{
				return c;
			}

			c = compareLevelDesc(a, b);
			return c != 0 ? c : a.ID.CompareTo(b.ID);
		}

		// 레벨순: 보유 먼저 → 레벨 → 등급 → 테이블 순
		private int compareByLevel(Table_CommonSkill.Row a, Table_CommonSkill.Row b)
		{
			int c = compareOwned(a, b);
			if (c != 0)
			{
				return c;
			}

			c = compareLevelDesc(a, b);
			if (c != 0)
			{
				return c;
			}

			c = compareGradeDesc(a, b);
			return c != 0 ? c : a.ID.CompareTo(b.ID);
		}

		private int compareOwned(Table_CommonSkill.Row a, Table_CommonSkill.Row b)
		{
			bool ownedA = _sortBook.IsOwned(a.ID);
			bool ownedB = _sortBook.IsOwned(b.ID);
			if (ownedA == ownedB)
			{
				return 0;
			}

			return ownedA ? -1 : 1;
		}

		private int compareGradeDesc(Table_CommonSkill.Row a, Table_CommonSkill.Row b)
		{
			return _sortBook.GetGrade(b.ID).CompareTo(_sortBook.GetGrade(a.ID));
		}

		private int compareLevelDesc(Table_CommonSkill.Row a, Table_CommonSkill.Row b)
		{
			return _sortBook.GetLevel(b.ID).CompareTo(_sortBook.GetLevel(a.ID));
		}

		private static string getSortLabel(SortModes mode)
		{
			return mode == SortModes.Level ? Loc.Get(Localization.Common_SortLevel) : Loc.Get(Localization.Common_SortGrade);
		}

		// ── 표기 ──────────────────────────────────────────────────────────

		private static string getCategoryLabel(ModuleCategory category)
		{
			switch (category)
			{
				case ModuleCategory.Size:		return Loc.Get(Localization.Skill_CategorySize);
				case ModuleCategory.Count:		return Loc.Get(Localization.Skill_CategoryCount);
				case ModuleCategory.Chain:		return Loc.Get(Localization.Skill_CategoryChain);
				case ModuleCategory.Transform:	return Loc.Get(Localization.Skill_CategoryTransform);
			}

			return string.Empty;
		}

		private static string getPathLabel(ModulePath path)
		{
			switch (path)
			{
				case ModulePath.Normal:	return Loc.Get(Localization.ItemInfo_NormalAttack);
				case ModulePath.Weapon:	return Loc.Get(Localization.Skill_PathWeapon);
				case ModulePath.Both:	return Loc.Get(Localization.Skill_PathBoth);
			}

			return string.Empty;
		}

		// 등급색이 입혀진 등급명.
		private string gradeText(ItemGradeType grade)
		{
			if (grade == ItemGradeType.None || view.GradeColors == null)
			{
				return ItemGradeNames.Get(grade);
			}

			Color color = view.GradeColors.Get(grade).text;
			return $"<color=#{ColorUtility.ToHtmlStringRGB(color)}>{ItemGradeNames.Get(grade)}</color>";
		}

		// 모듈 효과의 표시명 — 같은 효과라도 형태마다 해석이 다르다 (설계 12.4).
		private static string getModuleLabel(AttackForm form, ModuleEffectType type)
		{
			switch (type)
			{
				case ModuleEffectType.SizeRate:
					return form == AttackForm.Beam ? Loc.Get(Localization.Module_BeamSize) : (form == AttackForm.Strike ? Loc.Get(Localization.Module_StrikeSize) : Loc.Get(Localization.Module_ShotSize));
				case ModuleEffectType.Count:
					return form == AttackForm.Beam ? Loc.Get(Localization.Module_BeamCount) : (form == AttackForm.Strike ? Loc.Get(Localization.Module_StrikeCount) : Loc.Get(Localization.Module_ShotCount));
				case ModuleEffectType.Pierce:
					return Loc.Get(Localization.Module_Pierce);
				case ModuleEffectType.Bounce:
					return form == AttackForm.Beam ? Loc.Get(Localization.Module_BeamBounce) : Loc.Get(Localization.Module_Bounce);
				case ModuleEffectType.RangeRate:
					return form == AttackForm.Beam ? Loc.Get(Localization.Module_BeamRange) : Loc.Get(Localization.Module_Range);
				case ModuleEffectType.DamageRate:
					return form == AttackForm.Beam ? Loc.Get(Localization.Module_BeamDamage) : (form == AttackForm.Strike ? Loc.Get(Localization.Module_StrikeDamage) : Loc.Get(Localization.Module_ShotDamage));
				case ModuleEffectType.SpeedRate:
					return Loc.Get(Localization.Module_Speed);
				case ModuleEffectType.SplashRadius:
					return Loc.Get(Localization.Module_Splash);
				case ModuleEffectType.Repeat:
					return form == AttackForm.Beam ? Loc.Get(Localization.Module_BeamRepeat) : Loc.Get(Localization.Module_Repeat);
				case ModuleEffectType.Echo:
					return Loc.Get(Localization.Module_Echo);
				case ModuleEffectType.ExtraHit:
					return Loc.Get(Localization.Module_ExtraHit);
				case ModuleEffectType.BackShot:
					return Loc.Get(Localization.Module_BackShot);
				case ModuleEffectType.Split:
					return form == AttackForm.Beam ? Loc.Get(Localization.Module_BeamSplit) : Loc.Get(Localization.Module_Split);
				case ModuleEffectType.Homing:
					return Loc.Get(Localization.Module_Homing);
				case ModuleEffectType.Return:
					return Loc.Get(Localization.Module_Return);
				case ModuleEffectType.Pull:
					return Loc.Get(Localization.Module_Pull);
				case ModuleEffectType.Chill:
					return Loc.Get(Localization.Module_Chill);
				case ModuleEffectType.Wave:
					return Loc.Get(Localization.Module_Wave);
			}

			return type.ToString();
		}

		// 배율 효과는 %, 개수 효과는 정수.
		private static string formatModule(ModuleEffectType type, float value)
		{
			string sign = (value < 0f) ? "-" : "+";
			float abs = Mathf.Abs(value);
			if (type == ModuleEffectType.SizeRate || type == ModuleEffectType.RangeRate || type == ModuleEffectType.DamageRate || type == ModuleEffectType.SpeedRate
				|| type == ModuleEffectType.Chill || type == ModuleEffectType.Wave)
			{
				return sign + (abs * 100f).ToString("0.#") + "%";
			}

			if (type == ModuleEffectType.SplashRadius || type == ModuleEffectType.Pull)
			{
				return sign + abs.ToString("0.0#");
			}

			return sign + Mathf.RoundToInt(abs).ToString();
		}

		private static string getCurrencyIcon(EDT.Currency currency)
		{
			Table_Currency.Row row = Table_Currency.Get(currency);
			return (row != null) ? row.Icon : string.Empty;
		}
	}
}
