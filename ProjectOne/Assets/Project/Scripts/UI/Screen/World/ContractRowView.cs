using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Reward;
using ProjectOne.Shared;

namespace ProjectOne.UI
{
	// 의뢰 게시판 한 칸 — 3열 격자의 세로 카드. 위에서부터 등급 배지 · 목표 · 진행 막대 · 보상 · [보고]/[교체] (계급 설계 5장).
	// 바깥 칸(.merc-contract-cell)이 1/3 폭과 간격을 맡고, 안의 카드(.merc-contract)가 모양을 맡는다.
	// 스타일은 UIToolkit/Screens/World/WorldScreen.uss 의 .merc-contract*.
	public sealed class ContractRowView
	{
		private const int MaxRewards = 2;

		private readonly ToolkitIconLoader _icons;
		private readonly VisualElement _cell;
		private readonly VisualElement _root;
		private readonly Label _grade;
		private readonly Label _goal;
		private readonly VisualElement _fill;
		private readonly Label _progress;
		private readonly VisualElement[] _rewardChips = new VisualElement[MaxRewards];
		private readonly VisualElement[] _rewardIcons = new VisualElement[MaxRewards];
		private readonly Label[] _rewardCounts = new Label[MaxRewards];
		private readonly Button _button;
		private readonly Label _buttonText;
		private readonly Label _buttonSub;
		private readonly List<RewardPreviewItem> _preview = new List<RewardPreviewItem>(MaxRewards);

		private int _contractId = -1;
		private bool _isComplete;

		public int Slot { get; private set; }

		public VisualElement Button
		{
			get { return _button; }
		}

		// 완료면 보고, 아니면 교체.
		public event Action<ContractRowView, bool> OnButtonClicked;

		public ContractRowView(VisualElement parent, int slot, ToolkitIconLoader icons)
		{
			Slot = slot;
			_icons = icons;

			_cell = addElement(parent, "merc-contract-cell");
			_root = addElement(_cell, "merc-contract");

			VisualElement badge = addElement(_root, "merc-contract__badge");
			_grade = addLabel(badge, "merc-contract__grade");

			_goal = addLabel(_root, "merc-contract__goal");
			VisualElement bar = addElement(_root, "merc-contract__bar");
			_fill = addElement(bar, "merc-contract__fill");
			_progress = addLabel(_root, "merc-contract__progress");

			VisualElement rewards = addElement(_root, "merc-contract__rewards");
			for (int i = 0; i < MaxRewards; i++)
			{
				_rewardChips[i] = addElement(rewards, "merc-contract__reward");
				_rewardIcons[i] = addElement(_rewardChips[i], "merc-contract__reward-icon");
				_rewardCounts[i] = addLabel(_rewardChips[i], "merc-contract__reward-count");
			}

			_button = new Button();
			_button.AddToClassList("btn");
			_button.AddToClassList("merc-contract__button");
			_button.clicked += onClicked;
			_buttonText = addLabel(_button, "merc-contract__button-text");
			_buttonSub = addLabel(_button, "merc-contract__button-sub");
			_root.Add(_button);
		}

		// swapCost — 이번 교체 비용(다이아, 무료면 0). freeLeft — 남은 무료 교체 횟수.
		public void Bind(ContractSlotDto slot, int freeLeft, int swapCost, CancellationToken ct)
		{
			Table_Contract.Row row = (slot != null) ? Table_Contract.Get(slot.contractId) : null;
			if (row == null)
			{
				_cell.style.display = DisplayStyle.None;
				return;
			}

			_cell.style.display = DisplayStyle.Flex;

			if (row.ID != _contractId)
			{
				_contractId = row.ID;
				Table_MercenaryRank.Row grade = Table_MercenaryRank.Get(row.Grade);
				_grade.text = (grade != null) ? grade.Name : string.Empty;
				_goal.text = FormatGoal(row);
				bindRewards(row.RewardGroupID, ct);
			}

			int progress = Math.Min(slot.progress, row.TargetCount);
			float ratio = (row.TargetCount > 0) ? (float)progress / row.TargetCount : 0f;
			_fill.style.width = Length.Percent(ratio * 100f);
			_progress.text = progress + " / " + row.TargetCount;

			_isComplete = ContractRules.IsComplete(slot);
			_root.EnableInClassList("merc-contract--done", _isComplete);
			_button.EnableInClassList("merc-contract__button--report", _isComplete);
			if (_isComplete == true)
			{
				_buttonText.text = "보고";
				_buttonSub.text = string.Empty;
				_buttonSub.style.display = DisplayStyle.None;
				return;
			}

			_buttonText.text = "교체";
			_buttonSub.style.display = DisplayStyle.Flex;
			_buttonSub.text = (swapCost > 0) ? "다이아 " + swapCost : "무료 " + freeLeft;
		}

		public void SetInteractable(bool interactable)
		{
			_button.SetEnabled(interactable);
		}

		// 목표 문장 — 종류 + 목표량.
		public static string FormatGoal(Table_Contract.Row row)
		{
			switch (row.TargetType)
			{
				case ContractTargetType.MonsterKill:
					return $"몬스터 {row.TargetCount}마리 처치";

				case ContractTargetType.EliteKill:
					return $"정예 몬스터 {row.TargetCount}마리 처치";

				case ContractTargetType.AltarClear:
					return $"제단 {row.TargetCount}회 완료";

				default:
					return string.Empty;
			}
		}

		// 보상 그룹의 앞 2개를 아이콘 + 수량으로.
		private void bindRewards(int groupId, CancellationToken ct)
		{
			_preview.Clear();
			RewardPreview.Build(groupId, _preview);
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
				_icons.SetAsync(_rewardIcons[i], getIconAddress(item), ct).Forget();
			}
		}

		private static string getIconAddress(RewardPreviewItem item)
		{
			if (item.type == RewardType.Currency)
			{
				Table_Currency.Row currency = Table_Currency.Get(item.currency);
				return (currency != null) ? currency.Icon : string.Empty;
			}

			Table_Item.Row itemRow = Table_Item.Get(item.itemId);
			return (itemRow != null) ? itemRow.Icon : string.Empty;
		}

		private void onClicked()
		{
			if (OnButtonClicked != null)
			{
				OnButtonClicked.Invoke(this, _isComplete);
			}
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
