using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 의뢰 게시판 한 칸 — 3열 격자의 세로 카드 (계급 설계 5장).
	// 위에서부터 등급 배지 · 종류, 걸린 방, 목표(수배면 몬스터 이름 · 특성), 진행 막대 · 진행도, 보상 · 공적, 버튼.
	//   받지 않음 : 흐린 테두리, [수락] · [교체]
	//   받음      : 등급 색 테두리, [이동] · [포기]
	//   완료      : 금색 테두리, [보고]
	// 바깥 칸(.merc-contract-cell)이 1/3 폭과 간격을 맡고, 안의 카드(.merc-contract)가 모양을 맡는다.
	// 스타일은 UIToolkit/Screens/World/WorldScreen.uss 의 .merc-contract*.
	public sealed class ContractRowView
	{
		public enum ContractAction
		{
			Accept,
			Swap,
			Move,
			Abandon,
			Report,
		}

		private const int MaxRewards = 2;

		private readonly ToolkitIconLoader _icons;
		private readonly ItemGradeColorTable _colors;
		private readonly VisualElement _cell;
		private readonly VisualElement _root;
		private readonly VisualElement _badge;
		private readonly Label _grade;
		private readonly Label _kind;
		private readonly Label _room;
		private readonly Label _goal;
		private readonly VisualElement _bar;
		private readonly VisualElement _fill;
		private readonly Label _progress;
		private readonly VisualElement _rewards;
		private readonly VisualElement[] _rewardChips = new VisualElement[MaxRewards];
		private readonly VisualElement[] _rewardIcons = new VisualElement[MaxRewards];
		private readonly Label[] _rewardCounts = new Label[MaxRewards];
		private readonly Label _merit;
		private readonly VisualElement _buttons;
		private readonly Button _primary;
		private readonly Label _primaryText;
		private readonly Label _primarySub;
		private readonly Button _secondary;
		private readonly Label _secondaryText;
		private readonly Label _secondarySub;
		private readonly List<RewardPreviewItem> _preview = new List<RewardPreviewItem>(4);

		private int _contractId = -1;
		private int _roomId = -1;
		private ContractAction _primaryAction;
		private ContractAction _secondaryAction;
		private bool _canAccept;

		public int Slot { get; private set; }

		public VisualElement Button
		{
			get { return _primary; }
		}

		public event Action<ContractRowView, ContractAction> OnAction;

		public ContractRowView(VisualElement parent, int slot, ToolkitIconLoader icons, ItemGradeColorTable colors)
		{
			Slot = slot;
			_icons = icons;
			_colors = colors;

			_cell = addElement(parent, "merc-contract-cell");
			_root = addElement(_cell, "merc-contract");

			_badge = addElement(_root, "merc-contract__badge");
			_grade = addLabel(_badge, "merc-contract__grade");
			_kind = addLabel(_root, "merc-contract__kind");
			_room = addLabel(_root, "merc-contract__room");

			_goal = addLabel(_root, "merc-contract__goal");
			_bar = addElement(_root, "merc-contract__bar");
			_fill = addElement(_bar, "merc-contract__fill");
			_progress = addLabel(_root, "merc-contract__progress");

			_rewards = addElement(_root, "merc-contract__rewards");
			for (int i = 0; i < MaxRewards; i++)
			{
				_rewardChips[i] = addElement(_rewards, "merc-contract__reward");
				_rewardIcons[i] = addElement(_rewardChips[i], "merc-contract__reward-icon");
				_rewardCounts[i] = addLabel(_rewardChips[i], "merc-contract__reward-count");
			}

			VisualElement meritChip = addElement(_rewards, "merc-contract__reward");
			meritChip.AddToClassList("merc-contract__reward--merit");
			addLabel(meritChip, "merc-contract__merit-caption").text = Loc.Get(Localization.World_Merit);
			_merit = addLabel(meritChip, "merc-contract__merit");

			_buttons = addElement(_root, "merc-contract__buttons");
			_buttons.pickingMode = PickingMode.Position;
			_primary = addButton(_buttons, out _primaryText, out _primarySub);
			_primary.clicked += onPrimaryClicked;
			_secondary = addButton(_buttons, out _secondaryText, out _secondarySub);
			_secondary.AddToClassList("merc-contract__button--sub");
			_secondary.clicked += onSecondaryClicked;
		}

		// swapCost — 이번 교체 비용(다이아, 무료면 0). freeLeft — 남은 무료 교체 횟수. canAccept — 수락 수가 남았는가.
		public void Bind(ContractSlotDto slot, int freeLeft, int swapCost, bool canAccept, CancellationToken ct)
		{
			if (slot == null)
			{
				_cell.style.display = DisplayStyle.None;
				return;
			}

			_cell.style.display = DisplayStyle.Flex;
			Table_Contract.Row row = Table_Contract.Get(slot.contractId);
			bool filled = ContractRules.IsFilled(slot);
			_root.EnableInClassList("merc-contract--empty", filled == false);
			if (filled == false)
			{
				_contractId = -1;
				_grade.text = "?";
				_kind.text = string.Empty;
				_room.text = string.Empty;
				_goal.text = Loc.Get(Localization.Contract_Empty);
				SetBorderColor(_badge, StyleKeyword.Null);
				SetBorderColor(_root, StyleKeyword.Null);
				setDisplay(_bar, false);
				setDisplay(_progress, false);
				setDisplay(_rewards, false);
				setDisplay(_buttons, false);
				return;
			}

			setDisplay(_bar, true);
			setDisplay(_progress, true);
			setDisplay(_rewards, true);
			setDisplay(_buttons, true);

			if (row.ID != _contractId || slot.roomId != _roomId)
			{
				_contractId = row.ID;
				_roomId = slot.roomId;
				Color gradeColor = GetGradeColor(_colors, row.Grade);
				_grade.text = ItemGradeNames.Get(row.Grade);
				SetBorderColor(_badge, gradeColor);
				_grade.style.color = gradeColor;
				_kind.text = FormatKind(row.TargetType);
				_room.text = FormatRoom(slot.roomId);
				bindRewards(slot, ct);
				_merit.text = "+" + ContractRules.GetMerit(slot);
			}

			_goal.text = FormatGoal(slot);
			float ratio = GetProgressRatio(slot);
			_fill.style.width = Length.Percent(ratio * 100f);
			_progress.text = FormatProgress(slot);

			bool complete = ContractRules.IsComplete(slot);
			_root.EnableInClassList("merc-contract--done", complete);
			_root.EnableInClassList("merc-contract--idle", slot.accepted == false);
			SetBorderColor(_root, (slot.accepted == true && complete == false) ? (StyleColor)GetGradeColor(_colors, row.Grade) : (StyleColor)StyleKeyword.Null);
			_primary.EnableInClassList("merc-contract__button--report", complete);

			if (complete == true)
			{
				setButton(_primary, _primaryText, _primarySub, Loc.Get(Localization.Contract_Report), string.Empty);
				_primaryAction = ContractAction.Report;
				setDisplay(_secondary, false);
				_canAccept = true;
				return;
			}

			setDisplay(_secondary, true);
			if (slot.accepted == true)
			{
				setButton(_primary, _primaryText, _primarySub, Loc.Get(Localization.Common_Move), string.Empty);
				_primaryAction = ContractAction.Move;
				setButton(_secondary, _secondaryText, _secondarySub, Loc.Get(Localization.Contract_Abandon), string.Empty);
				_secondaryAction = ContractAction.Abandon;
				_canAccept = true;
				return;
			}

			setButton(_primary, _primaryText, _primarySub, Loc.Get(Localization.Contract_Accept), string.Empty);
			_primaryAction = ContractAction.Accept;
			setButton(_secondary, _secondaryText, _secondarySub, Loc.Get(Localization.Contract_Swap), (swapCost > 0) ? Loc.Format(Localization.Contract_SwapDia, swapCost) : Loc.Format(Localization.Contract_SwapFree, freeLeft));
			_secondaryAction = ContractAction.Swap;
			_canAccept = canAccept;
		}

		public void SetInteractable(bool interactable)
		{
			_primary.SetEnabled(interactable == true && (_primaryAction != ContractAction.Accept || _canAccept == true));
			_secondary.SetEnabled(interactable);
		}

		// ── 문장 (방 정보 팝업과 같이 쓴다) ─────────────────────────────

		public static string FormatKind(ContractTargetType type)
		{
			switch (type)
			{
				case ContractTargetType.MonsterKill:
					return Loc.Get(Localization.Common_Kill);
				case ContractTargetType.EliteKill:
					return Loc.Get(Localization.Contract_KindElite);
				case ContractTargetType.AltarClear:
					return Loc.Get(Localization.Common_Altar);
				case ContractTargetType.Bounty:
					return Loc.Get(Localization.Contract_KindBounty);
				default:
					return string.Empty;
			}
		}

		// 걸린 방 — "초원 1층 · 바위터"
		public static string FormatRoom(int roomId)
		{
			Table_FieldRoom.Row room = Table_FieldRoom.Get(roomId);
			Table_Field.Row field = (room != null) ? Table_Field.Get(room.FieldID) : null;
			if (field == null)
			{
				return string.Empty;
			}

			return Loc.Format(Localization.Common_FieldFloor, Loc.Get(field.Name), field.Order) + " · " + Loc.Get(room.Name);
		}

		// 목표 문장 — 수배면 수배 몬스터 이름과 특성.
		public static string FormatGoal(ContractSlotDto slot)
		{
			Table_Contract.Row row = Table_Contract.Get(slot.contractId);
			if (row == null)
			{
				return string.Empty;
			}

			switch (row.TargetType)
			{
				case ContractTargetType.MonsterKill:
					return Loc.Format(Localization.Contract_GoalKill, row.TargetCount);

				case ContractTargetType.EliteKill:
					return Loc.Format(Localization.Contract_GoalElite, row.TargetCount);

				case ContractTargetType.AltarClear:
					return Loc.Format(Localization.Contract_GoalAltar, row.TargetCount);

				case ContractTargetType.Bounty:
				{
					Table_Monster.Row monster = Table_Monster.Get(slot.bountyMonsterId);
					string name = (monster != null) ? Loc.Get(monster.Name) : Loc.Get(Localization.Contract_BountyTarget);
					string traits = FormatTraits(slot.bountyTraits);
					return (traits.Length > 0) ? Loc.Format(Localization.Contract_GoalBounty, name) + "\n" + traits : Loc.Format(Localization.Contract_GoalBounty, name);
				}

				default:
					return string.Empty;
			}
		}

		public static string FormatTraits(List<int> traits)
		{
			if (traits == null || traits.Count == 0)
			{
				return string.Empty;
			}

			string text = string.Empty;
			for (int i = 0; i < traits.Count; i++)
			{
				text += (i > 0 ? " · " : string.Empty) + getTraitName((MonsterTrait)traits[i]);
			}

			return text;
		}

		private static string getTraitName(MonsterTrait trait)
		{
			switch (trait)
			{
				case MonsterTrait.Frenzy:
					return Loc.Get(Localization.MonsterTrait_Frenzy);
				case MonsterTrait.IronSkin:
					return Loc.Get(Localization.MonsterTrait_IronSkin);
				case MonsterTrait.Fury:
					return Loc.Get(Localization.MonsterTrait_Fury);
				case MonsterTrait.Gale:
					return Loc.Get(Localization.MonsterTrait_Gale);
				default:
					return string.Empty;
			}
		}

		// 진행도 — 수배는 출현 전 처치 수 → 출현 → 처치 완료.
		public static string FormatProgress(ContractSlotDto slot)
		{
			Table_Contract.Row row = Table_Contract.Get(slot.contractId);
			if (row == null)
			{
				return string.Empty;
			}

			if (row.TargetType == ContractTargetType.Bounty)
			{
				if (slot.bountyKilled == true)
				{
					return Loc.Get(Localization.Contract_Killed);
				}

				if (ContractRules.IsBountyReady(slot) == true)
				{
					return Loc.Get(Localization.Contract_BountyAppeared);
				}
			}

			int progress = Math.Min(slot.progress, row.TargetCount);
			return progress + " / " + row.TargetCount;
		}

		public static float GetProgressRatio(ContractSlotDto slot)
		{
			Table_Contract.Row row = Table_Contract.Get(slot.contractId);
			if (row == null || row.TargetCount <= 0)
			{
				return 0f;
			}

			return Mathf.Clamp01((float)slot.progress / row.TargetCount);
		}

		public static Color GetGradeColor(ItemGradeColorTable colors, ItemGradeType grade)
		{
			if (colors == null)
			{
				return Color.white;
			}

			ItemGradeColorTable.GradeColor color = colors.Get(grade);
			return (color != null) ? color.border : Color.white;
		}

		// 네 변 테두리 색을 한 번에 건다. StyleKeyword.Null 이면 USS 값으로 돌아간다.
		public static void SetBorderColor(VisualElement element, StyleColor color)
		{
			element.style.borderTopColor = color;
			element.style.borderRightColor = color;
			element.style.borderBottomColor = color;
			element.style.borderLeftColor = color;
		}

		// 보상 미리보기 — 층 의뢰 보상 그룹의 앞 2개에 배율을 곱해 보인다.
		public static void BuildRewardPreview(ContractSlotDto slot, List<RewardPreviewItem> buffer)
		{
			buffer.Clear();
			RewardPreview.Build(ContractRules.GetRewardGroup(slot), buffer);
			int ratio = ContractRules.GetRewardRatio(slot);
			for (int i = 0; i < buffer.Count; i++)
			{
				if (buffer[i].equipment == null)
				{
					RewardPreviewItem item = buffer[i];
					item.count = ContractRules.ScaleCount(item.count, ratio);
					buffer[i] = item;
				}
			}
		}

		public static string GetIconAddress(RewardPreviewItem item)
		{
			if (item.type == RewardType.Currency)
			{
				Table_Currency.Row currency = Table_Currency.Get(item.currency);
				return (currency != null) ? currency.Icon : string.Empty;
			}

			Table_Item.Row itemRow = Table_Item.Get(item.itemId);
			return (itemRow != null) ? itemRow.Icon : string.Empty;
		}

		// ── 내부 ──────────────────────────────────────────────────────

		private void bindRewards(ContractSlotDto slot, CancellationToken ct)
		{
			BuildRewardPreview(slot, _preview);
			for (int i = 0; i < MaxRewards; i++)
			{
				if (i >= _preview.Count)
				{
					_rewardChips[i].style.display = DisplayStyle.None;
					continue;
				}

				_rewardChips[i].style.display = DisplayStyle.Flex;
				RewardPreviewItem item = _preview[i];
				_rewardCounts[i].text = CurrencyFormat.Short(item.count);
				_icons.SetAsync(_rewardIcons[i], GetIconAddress(item), ct).Forget();
			}
		}

		private static void setButton(Button button, Label text, Label sub, string title, string subText)
		{
			text.text = title;
			sub.text = subText;
			sub.style.display = (subText.Length > 0) ? DisplayStyle.Flex : DisplayStyle.None;
		}

		private void onPrimaryClicked()
		{
			if (OnAction != null)
			{
				OnAction.Invoke(this, _primaryAction);
			}
		}

		private void onSecondaryClicked()
		{
			if (OnAction != null)
			{
				OnAction.Invoke(this, _secondaryAction);
			}
		}

		private static void setDisplay(VisualElement element, bool visible)
		{
			element.style.display = (visible == true) ? DisplayStyle.Flex : DisplayStyle.None;
		}

		private static Button addButton(VisualElement parent, out Label text, out Label sub)
		{
			Button button = new Button();
			button.AddToClassList("btn");
			button.AddToClassList("merc-contract__button");
			text = addLabel(button, "merc-contract__button-text");
			sub = addLabel(button, "merc-contract__button-sub");
			parent.Add(button);
			return button;
		}

		private static VisualElement addElement(VisualElement parent, string className)
		{
			VisualElement element = new VisualElement();
			element.AddToClassList(className);
			element.pickingMode = PickingMode.Ignore;
			parent.Add(element);
			return element;
		}

		private static Label addLabel(VisualElement parent, string className)
		{
			Label label = new Label();
			label.AddToClassList(className);
			label.pickingMode = PickingMode.Ignore;
			parent.Add(label);
			return label;
		}
	}
}
