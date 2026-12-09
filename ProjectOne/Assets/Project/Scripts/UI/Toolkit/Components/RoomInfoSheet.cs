using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Currency;
using ProjectOne.Field;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.UserData;

namespace ProjectOne.UI
{
	// 방 정보 시트 (월드진행 설계 8.4) — 모험 탭 격자 · 전체 지도에서 방 칸을 누르면 격자 아래에 붙어 뜬다.
	// 모양은 UIToolkit/Components/FieldMap.uss 의 .room-sheet*.
	//
	//   머리   : 방 이름 · 종류 · 정예 방 · Lv · 권장 전투력 · 클리어 여부와 게이지
	//   보상   : 바인딩 보상(제단 방이면 제단 이름 · 열린 단계 · 인장 보유)
	//   의뢰   : 이 방에 걸린 받은 의뢰의 등급 · 종류 · 목표 · 진행도 (없으면 숨긴다)
	//   [이동] : 오른쪽 아래 고정. 갈 수 없으면 꺼 두고 이유를 쓴다
	// 다른 칸을 누르면 내용만 바뀐다. 닫기 버튼이나 바깥(Close 호출)으로 닫는다.
	// 방 변이는 아직 없어 줄을 두지 않는다.
	public sealed class RoomInfoSheet
	{
		private const int MaxRewards = 3;

		private readonly ToolkitIconLoader _icons;
		private readonly ItemGradeColorTable _colors;
		private readonly CancellationToken _ct;
		private readonly VisualElement _root;
		private readonly Label _name;
		private readonly Label _type;
		private readonly Label _elite;
		private readonly Label _info;
		private readonly Label _rewardCaption;
		private readonly VisualElement[] _rewardChips = new VisualElement[MaxRewards];
		private readonly VisualElement[] _rewardIcons = new VisualElement[MaxRewards];
		private readonly Label[] _rewardCounts = new Label[MaxRewards];
		private readonly Label _altarText;
		private readonly VisualElement _contract;
		private readonly Label _contractGrade;
		private readonly Label _contractGoal;
		private readonly VisualElement _contractFill;
		private readonly Label _contractProgress;
		private readonly Label _reason;
		private readonly Button _move;
		private readonly List<RewardPreviewItem> _preview = new List<RewardPreviewItem>(4);

		private int _roomId;

		public bool IsOpen
		{
			get { return _roomId != 0; }
		}

		public int RoomId
		{
			get { return _roomId; }
		}

		public VisualElement Root
		{
			get { return _root; }
		}

		public event Action<int> OnMoveClicked;
		public event Action OnClosed;

		public RoomInfoSheet(VisualElement parent, ItemGradeColorTable colors, ToolkitIconLoader icons, CancellationToken ct)
		{
			_colors = colors;
			_icons = icons;
			_ct = ct;

			_root = new VisualElement();
			_root.AddToClassList("room-sheet");
			_root.AddToClassList("room-sheet--hidden");
			parent.Add(_root);

			VisualElement head = addElement(_root, "room-sheet__head");
			_name = addLabel(head, "room-sheet__name");
			_type = addLabel(head, "room-sheet__chip");
			_elite = addLabel(head, "room-sheet__chip");
			_elite.AddToClassList("room-sheet__chip--elite");
			_elite.text = "정예 방";
			addElement(head, "room-sheet__spacer");
			Button close = new Button();
			close.AddToClassList("btn");
			close.AddToClassList("btn--icon");
			close.AddToClassList("room-sheet__close");
			VisualElement closeIcon = addElement(close, "icon-close");
			closeIcon.pickingMode = PickingMode.Ignore;
			close.clicked += Close;
			head.Add(close);

			_info = addLabel(_root, "room-sheet__info");

			VisualElement rewardLine = addElement(_root, "room-sheet__line");
			_rewardCaption = addLabel(rewardLine, "room-sheet__caption");
			for (int i = 0; i < MaxRewards; i++)
			{
				_rewardChips[i] = addElement(rewardLine, "room-sheet__reward");
				_rewardIcons[i] = addElement(_rewardChips[i], "room-sheet__reward-icon");
				_rewardCounts[i] = addLabel(_rewardChips[i], "room-sheet__reward-count");
			}

			_altarText = addLabel(rewardLine, "room-sheet__altar");

			_contract = addElement(_root, "room-sheet__contract");
			_contractGrade = addLabel(_contract, "room-sheet__contract-grade");
			VisualElement contractBody = addElement(_contract, "room-sheet__contract-body");
			_contractGoal = addLabel(contractBody, "room-sheet__contract-goal");
			VisualElement bar = addElement(contractBody, "room-sheet__contract-bar");
			_contractFill = addElement(bar, "room-sheet__contract-fill");
			_contractProgress = addLabel(_contract, "room-sheet__contract-progress");

			VisualElement foot = addElement(_root, "room-sheet__foot");
			_reason = addLabel(foot, "room-sheet__reason");
			_move = new Button();
			_move.AddToClassList("btn");
			_move.AddToClassList("room-sheet__move");
			_move.text = "이동";
			_move.clicked += onMoveClicked;
			foot.Add(_move);
		}

		public void Show(int roomId)
		{
			_roomId = roomId;
			_root.RemoveFromClassList("room-sheet--hidden");
			Refresh();
		}

		public void Close()
		{
			if (_roomId == 0)
			{
				return;
			}

			_roomId = 0;
			_root.AddToClassList("room-sheet--hidden");
			if (OnClosed != null)
			{
				OnClosed.Invoke();
			}
		}

		// 이벤트가 오면 지금 보이는 방을 다시 그린다.
		public void Refresh()
		{
			Table_FieldRoom.Row room = Table_FieldRoom.Get(_roomId);
			if (room == null)
			{
				Close();
				return;
			}

			_name.text = room.Name;
			_type.text = formatRoomType(room.RoomType);
			setDisplay(_elite, ContractRules.IsEliteRoom(room));

			bool isAltar = room.RoomType == FieldRoomType.Altar;
			bindHead(room, isAltar);
			bindReward(room, isAltar);
			bindContract(room);
			bindMove(room);
		}

		// ── 내용 ──────────────────────────────────────────────────────

		private void bindHead(Table_FieldRoom.Row room, bool isAltar)
		{
			if (isAltar == true)
			{
				_info.text = string.Empty;
				setDisplay(_info, false);
				return;
			}

			setDisplay(_info, true);
			string state;
			if (FieldProgress.GetState(room.ID) == FieldRoomState.Cleared)
			{
				int gauge = (room.GaugeMax > 0) ? FieldProgress.GetGauge(room.ID) * 100 / room.GaugeMax : 0;
				state = "클리어 · 게이지 " + gauge + "%";
			}
			else
			{
				state = "미클리어";
			}

			_info.text = "Lv." + room.MonsterLevel + " · 권장 전투력 " + room.RecommendedPower.ToString("N0") + " · " + state;
		}

		private void bindReward(Table_FieldRoom.Row room, bool isAltar)
		{
			if (isAltar == true)
			{
				_rewardCaption.text = "제단";
				hideRewards(0);
				Table_FieldAltar.Row altar = FieldAltarRules.FindByRoom(room.ID);
				setDisplay(_altarText, altar != null);
				if (altar != null)
				{
					int seals = CurrencyManager.Instance.GetAmount(altar.ActivateCurrency);
					_altarText.text = altar.Name + " · " + FieldProgress.GetAltarOpenStage(altar.ID) + "단계 열림 · 인장 " + seals.ToString("N0");
				}

				return;
			}

			setDisplay(_altarText, false);
			_rewardCaption.text = "바인딩 보상";
			_preview.Clear();
			RewardPreview.Build(room.BoundRewardGroupID, _preview);

			// 아이템 풀만 있는 그룹은 미리보기가 비어 격자 칸과 같은 상자 아이콘 하나로 보인다.
			bool poolOnly = _preview.Count == 0 && room.BoundRewardGroupID > 0;
			_rewardIcons[0].EnableInClassList("room-sheet__reward-icon--chest", poolOnly);
			if (poolOnly == true)
			{
				_rewardChips[0].style.display = DisplayStyle.Flex;
				_rewardIcons[0].style.backgroundImage = StyleKeyword.Null;
				_rewardCounts[0].text = string.Empty;
				hideRewards(1);
				return;
			}

			for (int i = 0; i < MaxRewards && i < _preview.Count; i++)
			{
				_rewardChips[i].style.display = DisplayStyle.Flex;
				_rewardCounts[i].text = CurrencyFormat.Short(_preview[i].count);
				_icons.SetAsync(_rewardIcons[i], ContractRowView.GetIconAddress(_preview[i]), _ct).Forget();
			}

			hideRewards(_preview.Count);
		}

		private void hideRewards(int from)
		{
			for (int i = from; i < MaxRewards; i++)
			{
				_rewardChips[i].style.display = DisplayStyle.None;
			}
		}

		private void bindContract(Table_FieldRoom.Row room)
		{
			int slotIndex = Account.Instance.Mercenary.FindAcceptedSlot(room.ID);
			ContractSlotDto slot = Account.Instance.Mercenary.GetSlot(slotIndex);
			Table_Contract.Row row = (slot != null) ? Table_Contract.Get(slot.contractId) : null;
			setDisplay(_contract, row != null);
			if (row == null)
			{
				return;
			}

			_contractGrade.text = ItemGradeNames.Get(row.Grade) + "\n" + ContractRowView.FormatKind(row.TargetType);
			_contractGrade.style.color = ContractRowView.GetGradeColor(_colors, row.Grade);
			ContractRowView.SetBorderColor(_contract, ContractRowView.GetGradeColor(_colors, row.Grade));
			_contractGoal.text = ContractRowView.FormatGoal(slot).Replace("\n", " · ");
			_contractFill.style.width = Length.Percent(ContractRowView.GetProgressRatio(slot) * 100f);
			_contractProgress.text = ContractRowView.FormatProgress(slot);
		}

		private void bindMove(Table_FieldRoom.Row room)
		{
			string reason = GetMoveBlockReason(room);
			_move.SetEnabled(reason == null);
			_reason.text = (reason != null) ? reason : string.Empty;
		}

		// 이동할 수 없으면 이유, 갈 수 있으면 null (설계 7.2 · 7.4).
		public static string GetMoveBlockReason(Table_FieldRoom.Row room)
		{
			if (FieldMapPanel.IsEnterable(room) == false)
			{
				return "아직 갈 수 없는 방입니다";
			}

			if (FieldDirector.HasInstance == false)
			{
				return null;
			}

			FieldDirector director = FieldDirector.Instance;
			if (director.CurrentRoomId == room.ID)
			{
				return "지금 있는 방입니다";
			}

			if (director.CanLeave == false)
			{
				return (director.InEncounter == true) ? "수호자 조우 중입니다" : "제단 진행 중입니다";
			}

			if (director.CurrentFieldId == room.FieldID && director.CanTeleport(room.ID) == false)
			{
				return "지금은 이동할 수 없습니다";
			}

			return null;
		}

		private static string formatRoomType(FieldRoomType type)
		{
			switch (type)
			{
				case FieldRoomType.Start:
					return "입구";
				case FieldRoomType.Side:
					return "곁가지";
				case FieldRoomType.Final:
					return "층 보스";
				case FieldRoomType.Altar:
					return "제단";
				default:
					return "일반";
			}
		}

		private void onMoveClicked()
		{
			if (_roomId != 0 && OnMoveClicked != null)
			{
				OnMoveClicked.Invoke(_roomId);
			}
		}

		private static void setDisplay(VisualElement element, bool visible)
		{
			element.style.display = (visible == true) ? DisplayStyle.Flex : DisplayStyle.None;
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
