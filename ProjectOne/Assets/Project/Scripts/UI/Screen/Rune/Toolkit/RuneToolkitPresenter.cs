using System.Collections.Generic;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using EDT;
using UnityEngine;
using ProjectOne.Event;
using ProjectOne.Network;
using ProjectOne.Shared;
using ProjectOne.RuneBooks;
using ProjectOne.UserData;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 룬 화면(UI Toolkit) Presenter — 룬 슬롯 장착 + 목록 + 상세 팝업(강화·성급 승급) (스킬성장 설계 10장).
	//
	// 장착 흐름:
	//   룬 행(또는 룬이 든 칸)을 누르면 상세 팝업이 뜬다.
	//   팝업의 [장착] 은 빈 칸을 찾아 넣고, 빈 칸이 없으면 팝업을 닫고 바꿀 칸을 고르게 한다
	//   (넣을 수 있는 칸이 금색으로 빛나고, 그 칸을 누르면 장착 — 다른 칸에 있던 룬이면 맞바꿈).
	//   장착 중인 룬이면 같은 버튼이 [해제] 다.
	// 막힘 판정은 RuneBook 의 Get*Block 만 본다. 슬롯 저장은 창을 닫을 때 FlushRuneSlotsIfDirty 가 묶어 보낸다.
	public sealed class RuneToolkitPresenter : Presenter<RuneToolkitUI>
	{
		// 기본은 등급순이다 — 정렬 버튼이 등급순 ↔ 레벨순을 오간다 (설계 10.3).
		private enum SortModes
		{
			Grade = 0,		// 보유 → 등급 → 레벨 → 테이블 순
			Level = 1		// 보유 → 레벨 → 등급 → 테이블 순
		}

		private const int SORT_MODE_COUNT = 2;
		private const string SORT_MODE_PREF_KEY = "SkillSortMode";
		private const string AWAKEN_ON_COLOR = "#FFD54A";		// 각성한 룬의 각성 줄
		private const string AWAKEN_OFF_COLOR = "#8A8A8A";	// 아직 각성 전

		private SortModes _sortMode = SortModes.Grade;

		private int _selectedId;
		private bool _isPopupOpen;
		private bool _awaitingSlot;		// [장착] 을 눌렀는데 빈 칸이 없다 — 바꿀 칸을 누르길 기다린다
		private bool _pendingPromote;

		private readonly List<Table_Rune.Row> _rows = new List<Table_Rune.Row>();
		private readonly List<RuneSlotViewData> _slotData = new List<RuneSlotViewData>();
		private readonly List<RuneRowViewData> _rowData = new List<RuneRowViewData>();
		private readonly StringBuilder _builder = new StringBuilder();

		// 비교자가 RuneBook 을 봐야 해서 필드에 걸어 둔다 (람다를 쓰지 않는 대신).
		private RuneBook _sortBook;

		protected override void OnInitialize()
		{
			view.OnSortClicked += onSortClicked;
			view.OnSummonClicked += onSummonClicked;
			view.OnRuneClicked += onRuneClicked;
			view.OnSlotClicked += onSlotClicked;
			view.OnEquipClicked += onEquipClicked;
			view.OnLevelUpClicked += onLevelUpClicked;
			view.OnPromoteClicked += onPromoteClicked;
			view.OnPopupCloseClicked += onPopupCloseClicked;
			view.OnSlotHintCancelClicked += onSlotHintCancelClicked;

			EventManager.Instance.Subscribe<RuneBookChangeEvent>(onRuneBookChanged);
			EventManager.Instance.Subscribe<ResourceChangeEvent>(onCurrencyChanged);

			_sortMode = (SortModes)Mathf.Clamp(PlayerPrefs.GetInt(SORT_MODE_PREF_KEY, 0), 0, SORT_MODE_COUNT - 1);
		}

		protected override void OnDispose()
		{
			view.OnSortClicked -= onSortClicked;
			view.OnSummonClicked -= onSummonClicked;
			view.OnRuneClicked -= onRuneClicked;
			view.OnSlotClicked -= onSlotClicked;
			view.OnEquipClicked -= onEquipClicked;
			view.OnLevelUpClicked -= onLevelUpClicked;
			view.OnPromoteClicked -= onPromoteClicked;
			view.OnPopupCloseClicked -= onPopupCloseClicked;
			view.OnSlotHintCancelClicked -= onSlotHintCancelClicked;

			EventManager.Instance.Unsubscribe<RuneBookChangeEvent>(onRuneBookChanged);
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

		// 창을 닫을 때 바뀐 슬롯과 모아 둔 강화를 서버에 보낸다 — 조작마다 보내지 않고 여기서 한 번에 묶는다.
		public override UniTask OnCloseAsync()
		{
			RuneLevelUpBatcher.Instance.Flush();
			NetworkManager.Instance.FlushRuneSlotsIfDirty();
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

		private void onSummonClicked()
		{
			UIManager.Instance.ShowRuneSummonPopupAsync(view.GetDestroyToken()).Forget();
		}

		// 룬 행 → 상세 팝업 (행 순서는 정렬한 _rows 순서)
		private void onRuneClicked(int index)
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

			// 아니면 그 칸의 룬 상세를 연다(빈 칸은 무시).
			int id = Account.Instance.Runes.GetSlot(index);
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
			RuneBook book = Account.Instance.Runes;
			if (_selectedId == 0 || book.IsOwned(_selectedId) == false)
			{
				return;
			}

			int index = book.IndexOfSlot(_selectedId);
			if (index >= 0)
			{
				// 상태를 먼저 비운다 — 성공하면 RuneBookChangeEvent 가 그 상태로 다시 그린다.
				clearSelection();
				if (book.TrySetSlot(index, 0) == false)
				{
					render();
				}

				return;
			}

			for (int i = 0; i < RuneRules.SlotCount; i++)
			{
				if (book.GetSlot(i) == 0 && book.GetSlotBlock(i, _selectedId) == RuneSlotBlock.None)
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

			// 상태를 먼저 비운다 — 성공하면 RuneBookChangeEvent 가 그 상태로 다시 그린다.
			clearSelection();
			if (Account.Instance.Runes.TrySetSlot(index, id) == false)
			{
				render();
			}
		}

		// 강화는 즉시 적용하고 묶어 보낸다(RuneLevelUpBatcher).
		private void onLevelUpClicked()
		{
			RuneLevelUpBatcher.Instance.TryLevelUp(_selectedId);
		}

		// 승급은 서버에 요청하고, 차감·변경은 응답에서 반영한다 — 수량을 소모하는 되돌리기 어려운 조작이다.
		private void onPromoteClicked()
		{
			if (_pendingPromote == true || Account.Instance.Runes.GetPromoteBlock(_selectedId) != RunePromoteBlock.None)
			{
				return;
			}

			// 모아 둔 강화가 서버에 먼저 들어가야 서버 상태가 맞는다.
			RuneLevelUpBatcher.Instance.Flush();

			RunePromoteRequest request = new RunePromoteRequest();
			request.runeId = _selectedId;
			_pendingPromote = true;
			NetworkManager.Instance.RequestRunePromote(request, onPromoteResponse);
		}

		// 계정 반영은 창이 닫혔어도 한다 — 서버에는 이미 저장됐다. 화면 갱신은 RuneBookChangeEvent 가 한다.
		private void onPromoteResponse(bool success, RuneGrowthResponse data, string error)
		{
			_pendingPromote = false;

			if (success == false || data == null)
			{
				Debug.LogWarning($"[RuneToolkitPresenter] 룬 승급 실패: {error}");
				return;
			}

			Account.Instance.Runes.ApplyGrowthResponse(data, true);
		}

		private void onRuneBookChanged(RuneBookChangeEvent e)
		{
			render();
		}

		// 룬 강화석·승급석이 바뀌면 버튼 잠금·비용 색이 달라진다.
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
			RuneBook book = Account.Instance.Runes;
			int unlocked = RuneBook.UnlockedSlotCount;

			_slotData.Clear();
			for (int i = 0; i < RuneRules.SlotCount; i++)
			{
				int id = book.GetSlot(i);
				Table_Skill.Row skillRow = RuneCatalog.GetSkill(id);

				RuneSlotViewData data;
				data.iconAddress = skillRow != null ? skillRow.Icon : string.Empty;
				data.grade = book.GetGrade(id);
				data.label = id != 0 ? starLevelText(book.GetStar(id), book.GetLevel(id)) : string.Empty;
				data.isEmpty = id == 0;
				data.isSelected = id != 0 && id == _selectedId;
				data.isTarget = isTargetSlot(i);
				data.isSealed = i >= unlocked;
				if (data.isSealed == true)
				{
					data.label = getUnlockRankName(i);
				}

				_slotData.Add(data);
			}

			_rows.Clear();
			for (int i = 0; i < RuneCatalog.All.Count; i++)
			{
				_rows.Add(RuneCatalog.All[i]);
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

		private RuneRowViewData buildRow(RuneBook book, Table_Rune.Row row)
		{
			Table_Skill.Row skillRow = Table_Skill.Get(row.SkillID);
			OwnedRuneDto owned = book.Find(row.ID);
			ItemGradeType grade = book.GetGrade(row.ID);

			RuneRowViewData data;
			data.iconAddress = skillRow != null ? skillRow.Icon : string.Empty;
			data.grade = grade;
			data.name = skillRow != null ? Loc.Get(skillRow.Name) : row.SkillID.ToString();
			data.categoryLabel = getCategoryLabel(row.Category);
			data.isOwned = owned != null;
			data.isEquipped = owned != null && book.IndexOfSlot(row.ID) >= 0;
			data.isSelected = row.ID == _selectedId;

			if (owned == null)
			{
				data.infoText = gradeText(grade);
				data.stateText = Loc.Get(Localization.Common_Unowned);
			}
			else
			{
				data.infoText = gradeText(grade) + " · " + starLevelText(owned.star, owned.level) + " · " + Loc.Format(Localization.Common_OwnedCount, owned.count);
				data.stateText = data.isEquipped ? Loc.Get(Localization.Common_Equipped) : string.Empty;
			}

			return data;
		}

		// 이 칸을 여는 가장 낮은 작위 이름 (설계 7.4).
		private static string getUnlockRankName(int slotIndex)
		{
			for (int rank = MercenaryRules.FirstRank; Table_MercenaryRank.Get(rank) != null; rank++)
			{
				if (RuneRules.GetUnlockedSlotCount(rank) > slotIndex)
				{
					return Loc.Get(Table_MercenaryRank.Get(rank).Name);
				}
			}

			return string.Empty;
		}

		// 칸 고르는 중이고, 고른 룬을 그 칸에 넣을 수 있고, 이미 그 칸에 있지 않다.
		private bool isTargetSlot(int index)
		{
			RuneBook book = Account.Instance.Runes;
			if (_awaitingSlot == false || _selectedId == 0 || book.GetSlot(index) == _selectedId)
			{
				return false;
			}

			return book.GetSlotBlock(index, _selectedId) == RuneSlotBlock.None;
		}

		private RuneDetailViewData buildPopup(RuneBook book)
		{
			RuneDetailViewData data = default(RuneDetailViewData);
			Table_Rune.Row row = RuneCatalog.Get(_selectedId);
			if (_isPopupOpen == false || row == null)
			{
				return data;
			}

			Table_Skill.Row skillRow = Table_Skill.Get(row.SkillID);
			OwnedRuneDto owned = book.Find(_selectedId);
			ItemGradeType grade = book.GetGrade(_selectedId);
			int slotIndex = book.IndexOfSlot(_selectedId);
			bool locked = RuneBook.IsSlotLocked;

			data.isOpen = true;
			data.iconAddress = skillRow != null ? skillRow.Icon : string.Empty;
			data.grade = grade;
			data.name = skillRow != null ? Loc.Get(skillRow.Name) : row.SkillID.ToString();
			data.categoryLabel = getCategoryLabel(row.Category);
			data.gradeText = gradeText(grade);
			data.description = (skillRow != null) ? Loc.Get(skillRow.Desc) : string.Empty;
			data.description += buildAwakenText(row, owned);
			data.isOwned = owned != null;
			data.isEquipped = slotIndex >= 0;
			data.canEquip = locked == false;

			if (owned == null)
			{
				data.levelText = string.Empty;
				data.stateText = Loc.Get(Localization.Common_Unowned);
				data.growthText = string.Empty;
				data.hint = Loc.Get(Localization.Rune_UnownedHint);
				return data;
			}

			int maxLevel = RuneRules.GetMaxLevel(owned.star);
			data.levelText = owned.star.ToString() + "★ · Lv." + owned.level.ToString() + " / " + maxLevel.ToString();
			data.stateText = (slotIndex >= 0 ? Loc.Format(Localization.Rune_EquippedSlot, slotIndex + 1) + " · " : string.Empty) + Loc.Format(Localization.Common_OwnedCount, owned.count);
			data.growthText = buildGrowthText(row, owned, maxLevel);
			data.hint = locked == true ? Loc.Get(Localization.Rune_LockedHint) : string.Empty;

			data.levelUp = buildLevelUpCost(book, owned);
			data.promote = buildPromoteCost(book, owned);
			return data;
		}

		// 성장 줄 — 효과 행마다 이름과 값. 손해는 자라지 않으므로 다음 값이 없다 (설계 10.4).
		// 지금 값 → 다음 강화도 값, 마지막 줄은 성급 배율(지금 → 다음 성급).
		private string buildGrowthText(Table_Rune.Row row, OwnedRuneDto owned, int maxLevel)
		{
			_builder.Length = 0;
			bool canLevel = owned.level < maxLevel;

			// 공명의 성배 — 장착 중인 룬만 실제 전투와 같은 묶음 배율을 곱해 보인다
			RuneBook book = Account.Instance.Runes;
			float categoryScale = (book.IndexOfSlot(row.ID) >= 0) ? RuneCatalog.GetCategoryScale(book, row.Category) : 1f;

			IReadOnlyList<Table_RuneEffect.Row> effects = RuneCatalog.GetEffects(row.ID);
			for (int i = 0; i < effects.Count; i++)
			{
				Table_RuneEffect.Row effect = effects[i];
				if (effect.Awaken == true)
				{
					continue;		// 각성 값은 설명의 각성 줄이 보인다
				}

				appendLine(getEffectLabel(effect) + " " + formatEffect(effect.EffectType, RuneCatalog.GetValue(effect, owned.level, owned.star, categoryScale)));
				if (effect.Scaled == true && canLevel == true)
				{
					_builder.Append("  →  ").Append(formatEffect(effect.EffectType, RuneCatalog.GetValue(effect, owned.level + 1, owned.star, categoryScale)));
				}
			}

			appendLine(Loc.Format(Localization.Rune_StarScale, RuneRules.GetValueScale(owned.star).ToString("0.0#")));
			if (owned.star < RuneRules.MaxStar)
			{
				_builder.Append("  →  ×").Append(RuneRules.GetValueScale(owned.star + 1).ToString("0.0#"));
			}

			return _builder.ToString();
		}

		private static string getEffectLabel(Table_RuneEffect.Row effect)
		{
			switch (effect.EffectType)
			{
				case RuneEffectType.Stat:	return Loc.Get(Table_Stat.Get(Table_StatDetail.Get(effect.StatID).StatID).Name);
				case RuneEffectType.Modifier:
					bool isChance = Table_SkillModifier.Get(effect.ModifierID).ParamKey == "TriggerChance";
					return Loc.Get(isChance ? Localization.Rune_ParamChance : Localization.Rune_ParamShield);
				case RuneEffectType.SwingSize:	return Loc.Get(Localization.Rune_FxSwingSize);
				case RuneEffectType.SwingAngle:	return Loc.Get(Localization.Rune_FxSwingAngle);
				case RuneEffectType.SwingRange:	return Loc.Get(Localization.Rune_FxSwingRange);
				case RuneEffectType.CritRateScale:	return Loc.Get(Localization.Rune_FxCritRate);
				case RuneEffectType.CritDamageScale:	return Loc.Get(Localization.Rune_FxCritDamage);
				case RuneEffectType.CritStack:	return Loc.Get(Localization.Rune_FxCritStack);
				case RuneEffectType.SpecialArea:	return Loc.Get(Localization.Rune_FxSpecialArea);
				case RuneEffectType.ChainDamage:	return Loc.Get(Localization.Rune_FxChainDamage);
				case RuneEffectType.ChainPenalty:	return Loc.Get(Localization.Rune_FxChainPenalty);
				case RuneEffectType.ChainWindow:	return Loc.Get(Localization.Rune_FxChainWindow);
				case RuneEffectType.HeavyDamage:	return Loc.Get(Localization.Rune_FxHeavyDamage);
				case RuneEffectType.HeavyPenalty:	return Loc.Get(Localization.Rune_FxHeavyPenalty);
				case RuneEffectType.Rush:	return Loc.Get(Localization.Rune_FxRush);
				case RuneEffectType.Blink:	return Loc.Get(Localization.Rune_FxBlink);
				case RuneEffectType.SwingMana:	return Loc.Get(Localization.Rune_FxSwingMana);
				case RuneEffectType.NaturalMana:	return Loc.Get(Localization.Rune_FxNaturalMana);
				case RuneEffectType.MaxMana:	return Loc.Get(Localization.Rune_FxMaxMana);
				case RuneEffectType.LifeSteal:	return Loc.Get(Localization.Rune_FxLifeSteal);
				case RuneEffectType.Overflow:	return Loc.Get(Localization.Rune_FxOverflow);
				case RuneEffectType.Chalice:	return Loc.Get(Localization.Rune_FxChalice);
			}

			return string.Empty;
		}

		// 스탯 증감은 부호 붙은 %, 배율은 ×, 거리 · 시간 · 각도는 그대로, 비율(확률 · 상한)은 %
		private static string formatEffect(RuneEffectType type, float value)
		{
			switch (type)
			{
				case RuneEffectType.CritRateScale:
				case RuneEffectType.CritDamageScale:	return "×" + (1f + value).ToString("0.0##");
				case RuneEffectType.SwingAngle:			return "+" + value.ToString("0.#") + "°";
				case RuneEffectType.ChainWindow:		return value.ToString("0.#") + "s";
				case RuneEffectType.Rush:
				case RuneEffectType.Blink:				return value.ToString("0.0#");
				case RuneEffectType.Modifier:
				case RuneEffectType.LifeSteal:
				case RuneEffectType.Overflow:			return (value * 100f).ToString("0.##") + "%";
			}

			return (value * 100f).ToString("+0.##;-0.##;0") + "%";
		}

		// 10성 각성 줄 — 각성 전에는 흐리게, 각성하면 강조색으로 (빌드 지침 7.2).
		private static string buildAwakenText(Table_Rune.Row row, OwnedRuneDto owned)
		{
			Localization key;
			if (System.Enum.TryParse(row.SkillID + "_Awaken", false, out key) == false)
			{
				return string.Empty;
			}

			bool awakened = owned != null && RuneCatalog.IsAwakened(owned.star) == true;
			string color = (awakened == true) ? AWAKEN_ON_COLOR : AWAKEN_OFF_COLOR;
			return "\n\n<color=" + color + ">" + Loc.Get(Localization.Rune_Awaken) + " · " + Loc.Get(key) + "</color>";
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
		private RuneCostViewData buildLevelUpCost(RuneBook book, OwnedRuneDto owned)
		{
			RuneLevelUpBlock block = book.GetLevelUpBlock(owned.runeId);

			RuneCostViewData cost;
			cost.available = block == RuneLevelUpBlock.None;
			cost.notEnough = block == RuneLevelUpBlock.NotEnough;
			cost.limitText = Loc.Get(Localization.Common_MaxLevel);
			cost.iconAddress = getCurrencyIcon(RuneRules.LevelUpCurrency);
			cost.amountText = string.Empty;

			int amount;
			cost.hasCost = block != RuneLevelUpBlock.MaxLevel && RuneRules.TryGetLevelUpCost(owned.level, out amount);
			if (cost.hasCost == true)
			{
				RuneRules.TryGetLevelUpCost(owned.level, out amount);
				cost.amountText = amount.ToString("N0");
			}

			return cost;
		}

		// 성급 승급 비용 — 룬 승급석 · 같은 룬 보유/필요 수량.
		private RuneCostViewData buildPromoteCost(RuneBook book, OwnedRuneDto owned)
		{
			RunePromoteBlock block = book.GetPromoteBlock(owned.runeId);
			Table_RuneStar.Row starRow = Table_RuneStar.Get(owned.star);

			RuneCostViewData cost;
			cost.available = block == RunePromoteBlock.None;
			cost.notEnough = block == RunePromoteBlock.NotEnoughStone || block == RunePromoteBlock.NotEnoughCount;
			cost.limitText = Loc.Get(Localization.Rune_MaxStar);
			cost.iconAddress = getCurrencyIcon(RuneRules.PromoteCurrency);
			cost.amountText = string.Empty;
			cost.hasCost = block != RunePromoteBlock.MaxStar && starRow != null;

			if (cost.hasCost == true)
			{
				cost.amountText = starRow.PromoteStone.ToString("N0") + " · " + owned.count.ToString() + "/" + starRow.PromoteCount.ToString();
			}

			return cost;
		}

		// ── 정렬 ──────────────────────────────────────────────────────────

		private void sortRows(RuneBook book)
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
		private int compareByGrade(Table_Rune.Row a, Table_Rune.Row b)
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
		private int compareByLevel(Table_Rune.Row a, Table_Rune.Row b)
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

		private int compareOwned(Table_Rune.Row a, Table_Rune.Row b)
		{
			bool ownedA = _sortBook.IsOwned(a.ID);
			bool ownedB = _sortBook.IsOwned(b.ID);
			if (ownedA == ownedB)
			{
				return 0;
			}

			return ownedA ? -1 : 1;
		}

		private int compareGradeDesc(Table_Rune.Row a, Table_Rune.Row b)
		{
			return _sortBook.GetGrade(b.ID).CompareTo(_sortBook.GetGrade(a.ID));
		}

		private int compareLevelDesc(Table_Rune.Row a, Table_Rune.Row b)
		{
			return _sortBook.GetLevel(b.ID).CompareTo(_sortBook.GetLevel(a.ID));
		}

		private static string getSortLabel(SortModes mode)
		{
			return mode == SortModes.Level ? Loc.Get(Localization.Common_SortLevel) : Loc.Get(Localization.Common_SortGrade);
		}

		// ── 표기 ──────────────────────────────────────────────────────────

		private static string getCategoryLabel(RuneCategory category)
		{
			switch (category)
			{
				case RuneCategory.Swing:	return Loc.Get(Localization.Rune_CategorySwing);
				case RuneCategory.Crit:	return Loc.Get(Localization.Rune_CategoryCrit);
				case RuneCategory.Special:	return Loc.Get(Localization.Rune_CategorySpecial);
				case RuneCategory.Mana:	return Loc.Get(Localization.Rune_CategoryMana);
				case RuneCategory.Survival:	return Loc.Get(Localization.Rune_CategorySurvival);
				case RuneCategory.Rule:	return Loc.Get(Localization.Rune_CategoryRule);
			}

			return string.Empty;
		}

		// "3★ Lv.12" — 성급과 강화도.
		private static string starLevelText(int star, int level)
		{
			return star.ToString() + "★ Lv." + level.ToString();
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

		private static string getCurrencyIcon(EDT.Currency currency)
		{
			Table_Currency.Row row = Table_Currency.Get(currency);
			return (row != null) ? row.Icon : string.Empty;
		}
	}
}
