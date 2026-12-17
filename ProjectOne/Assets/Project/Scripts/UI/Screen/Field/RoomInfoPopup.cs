using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Currency;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Quests;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.UserData;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 방 정보 팝업 (UIPrefab_RoomInfoPopup, 월드진행 설계 8.4). 레이아웃은 UIToolkit/Popups/Field/RoomInfoPopup.uxml.
	// 모험 탭 격자 · 전체 지도가 방 칸을 누르면 ShowPopupAsync 로 열고, [이동]을 누르면 그 방 ID 를, 닫으면 0 을 돌려받는다.
	//
	//   제목   : 방 이름
	//   머리   : 종류 · 정예 방 칩 + Lv · 권장 전투력 · 클리어 여부와 게이지
	//   보상   : 바인딩 보상(제단 방이면 제단 이름 · 열린 단계 · 인장 보유). 변이 방이면 배율을 붙인다
	//   변이   : 오늘의 위험도 · 효과 목록(설계 4.7). 클리어 전 방이면 "클리어 후 적용". 변이 방이 아니면 숨긴다
	//   의뢰   : 이 방에 걸린 받은 의뢰의 등급 · 종류 · 목표 · 진행도 · 보상 (없으면 숨긴다)
	//   [이동] : 오른쪽 아래 고정. 갈 수 없으면 꺼 두고 이유를 쓴다
	// 떠 있는 동안 진행 · 의뢰가 바뀌면 다시 그린다.
	public class RoomInfoPopup : UIPopup<int, int>
	{
		private const int MaxRewards = 3;
		private const int MaxContractRewards = 2;
		private const int MaxMutationEffects = 3;

		[SerializeField] private ItemGradeColorTable _gradeColors;	// 등급 색상 SO — 의뢰 등급 색

		private readonly ToolkitIconLoader _icons = new ToolkitIconLoader();
		private readonly List<RewardPreviewItem> _preview = new List<RewardPreviewItem>(4);
		private readonly VisualElement[] _rewardChips = new VisualElement[MaxRewards];
		private readonly VisualElement[] _rewardIcons = new VisualElement[MaxRewards];
		private readonly Label[] _rewardCounts = new Label[MaxRewards];
		private readonly VisualElement[] _contractChips = new VisualElement[MaxContractRewards];
		private readonly VisualElement[] _contractIcons = new VisualElement[MaxContractRewards];
		private readonly Label[] _contractCounts = new Label[MaxContractRewards];
		private readonly VisualElement[] _effectRows = new VisualElement[MaxMutationEffects];
		private readonly VisualElement[] _effectIcons = new VisualElement[MaxMutationEffects];
		private readonly Label[] _effectNames = new Label[MaxMutationEffects];
		private readonly Label[] _effectDescs = new Label[MaxMutationEffects];

		private CancellationToken _ct;
		private Label _name;
		private Label _type;
		private Label _elite;
		private Label _info;
		private Label _rewardCaption;
		private Label _altarText;
		private Label _rewardMult;
		private VisualElement _mutation;
		private VisualElement _mutationPips;
		private Label _mutationNote;
		private VisualElement _contract;
		private Label _contractGrade;
		private Label _contractGoal;
		private VisualElement _contractFill;
		private Label _contractProgress;
		private Label _reason;
		private Button _move;

		private int _roomId;

		protected override void OnBind(VisualElement root)
		{
			_ct = this.GetCancellationTokenOnDestroy();
			_name = root.Q<Label>("name");
			_type = root.Q<Label>("type");
			_elite = root.Q<Label>("elite");
			_info = root.Q<Label>("info");
			_rewardCaption = root.Q<Label>("reward-caption");
			_altarText = root.Q<Label>("altar");
			_rewardMult = root.Q<Label>("reward-mult");
			_mutation = root.Q("mutation");
			_mutationPips = root.Q("mutation-pips");
			_mutationNote = root.Q<Label>("mutation-note");
			_contract = root.Q("contract");
			_contractGrade = root.Q<Label>("contract-grade");
			_contractGoal = root.Q<Label>("contract-goal");
			_contractFill = root.Q("contract-fill");
			_contractProgress = root.Q<Label>("contract-progress");
			_reason = root.Q<Label>("reason");
			_move = root.Q<Button>("move");

			for (int i = 0; i < MaxRewards; i++)
			{
				_rewardChips[i] = root.Q("reward-" + i);
				_rewardIcons[i] = _rewardChips[i].Q(className: "room-info__reward-icon");
				_rewardCounts[i] = _rewardChips[i].Q<Label>(className: "room-info__reward-count");
			}

			for (int i = 0; i < MaxMutationEffects; i++)
			{
				_effectRows[i] = root.Q("mutation-effect-" + i);
				_effectIcons[i] = _effectRows[i].Q(className: "room-info__effect-icon");
				_effectNames[i] = _effectRows[i].Q<Label>(className: "room-info__effect-name");
				_effectDescs[i] = _effectRows[i].Q<Label>(className: "room-info__effect-desc");
			}

			for (int i = 0; i < MaxContractRewards; i++)
			{
				_contractChips[i] = root.Q("contract-reward-" + i);
				_contractIcons[i] = _contractChips[i].Q(className: "room-info__reward-icon");
				_contractCounts[i] = _contractChips[i].Q<Label>(className: "room-info__reward-count");
			}

			_move.clicked += onMoveClicked;
			root.Q<Button>("close").clicked += onCloseClicked;
			root.Q("dim").RegisterCallback<ClickEvent>(onDimClicked);

			EventManager.Instance.Subscribe<FieldProgressChangedEvent>(onProgressChanged);
			EventManager.Instance.Subscribe<MercenaryChangedEvent>(onMercenaryChanged);
		}

		protected override void OnDestroy()
		{
			if (IsBound == true)
			{
				EventManager.Instance.Unsubscribe<FieldProgressChangedEvent>(onProgressChanged);
				EventManager.Instance.Unsubscribe<MercenaryChangedEvent>(onMercenaryChanged);
				_icons.ReleaseAll();
			}

			base.OnDestroy();
		}

		protected override void OnShow(int roomId)
		{
			_roomId = roomId;
			refresh();
		}

		// 바깥 취소(씬 전환 등)로 닫히면 이동하지 않는다.
		protected override int CancelledResult
		{
			get { return 0; }
		}

		// ── 입력 · 이벤트 ─────────────────────────────────────────────

		private void onMoveClicked()
		{
			Close(_roomId);
		}

		private void onCloseClicked()
		{
			Close(0);
		}

		private void onDimClicked(ClickEvent e)
		{
			Close(0);
		}

		private void onProgressChanged(FieldProgressChangedEvent e)
		{
			refresh();
		}

		private void onMercenaryChanged(MercenaryChangedEvent e)
		{
			refresh();
		}

		// ── 내용 ──────────────────────────────────────────────────────

		private void refresh()
		{
			Table_FieldRoom.Row room = Table_FieldRoom.Get(_roomId);
			if (room == null)
			{
				return;
			}

			_name.text = Loc.Get(room.Name);
			_type.text = formatRoomType(room.RoomType);
			setDisplay(_elite, ContractRules.IsEliteRoom(room));

			bool isAltar = room.RoomType == FieldRoomType.Altar;
			bindHead(room, FieldRoomRules.HasClear(room) == false);
			if (room.RoomType == FieldRoomType.Npc)
			{
				bindNpc(room);
			}
			else
			{
				bindReward(room, isAltar);
			}

			bindMutation(room);
			bindContract(room);
			bindMove(room);
		}

		// 제단 · NPC 방은 Lv · 권장 전투력 · 클리어 줄이 없다.
		private void bindHead(Table_FieldRoom.Row room, bool noClear)
		{
			if (noClear == true)
			{
				setDisplay(_info, false);
				return;
			}

			setDisplay(_info, true);
			string state;
			if (FieldProgress.GetState(room.ID) == FieldRoomState.Cleared)
			{
				int gauge = (room.GaugeMax > 0) ? FieldProgress.GetGauge(room.ID) * 100 / room.GaugeMax : 0;
				state = Loc.Format(Localization.Room_Cleared, gauge);
			}
			else
			{
				state = Loc.Get(Localization.Room_NotCleared);
			}

			_info.text = Loc.Format(Localization.Room_Info, room.MonsterLevel, room.RecommendedPower.ToString("N0"), state);
		}

		private void bindReward(Table_FieldRoom.Row room, bool isAltar)
		{
			if (isAltar == true)
			{
				_rewardCaption.text = Loc.Get(Localization.Common_Altar);
				hideRewards(0);
				setDisplay(_rewardMult, false);
				Table_FieldAltar.Row altar = FieldAltarRules.FindByRoom(room.ID);
				setDisplay(_altarText, altar != null);
				if (altar != null)
				{
					int seals = CurrencyManager.Instance.GetAmount(altar.ActivateCurrency);
					_altarText.text = Loc.Format(Localization.Room_AltarInfo, Loc.Get(altar.Name), FieldProgress.GetAltarOpenStage(altar.ID), seals.ToString("N0"));
				}

				return;
			}

			setDisplay(_altarText, false);
			_rewardCaption.text = Loc.Get(Localization.Room_BindingReward);

			// 변이 방이면 배율 — 클리어 전이면 흐리게(클리어 후 적용)
			RoomMutation mutation = FieldProgress.GetMutation(room);
			setDisplay(_rewardMult, mutation != null);
			if (mutation != null)
			{
				_rewardMult.text = RoomMutationView.FormatMultiplier(RoomMutationRules.GetRewardPermille(mutation));
				_rewardMult.EnableInClassList("room-info__pending", FieldProgress.GetState(room.ID) != FieldRoomState.Cleared);
			}

			_preview.Clear();
			RewardPreview.Build(room.BoundRewardGroupID, _preview);

			// 아이템 풀만 있는 그룹은 미리보기가 비어 격자 칸과 같은 상자 아이콘 하나로 보인다.
			bool poolOnly = _preview.Count == 0 && room.BoundRewardGroupID > 0;
			_rewardIcons[0].EnableInClassList("room-info__reward-icon--chest", poolOnly);
			if (poolOnly == true)
			{
				setDisplay(_rewardChips[0], true);
				_rewardIcons[0].style.backgroundImage = StyleKeyword.Null;
				_rewardCounts[0].text = string.Empty;
				hideRewards(1);
				return;
			}

			for (int i = 0; i < MaxRewards && i < _preview.Count; i++)
			{
				setDisplay(_rewardChips[i], true);
				_rewardCounts[i].text = CurrencyFormat.Short(_preview[i].count);
				_icons.SetAsync(_rewardIcons[i], ContractRowView.GetIconAddress(_preview[i]), _ct).Forget();
			}

			hideRewards(_preview.Count);
		}

		// 변이 — 위험도 점 · 효과(아이콘 · 이름 · 설명). 클리어 전 방은 "클리어 후 적용" 을 붙이고 흐리게.
		private void bindMutation(Table_FieldRoom.Row room)
		{
			RoomMutation mutation = FieldProgress.GetMutation(room);
			setDisplay(_mutation, mutation != null);
			if (mutation == null)
			{
				return;
			}

			bool pending = FieldProgress.GetState(room.ID) != FieldRoomState.Cleared;
			setDisplay(_mutationNote, pending);
			RoomMutationView.BuildPips(_mutationPips, mutation.risk);
			for (int i = 0; i < MaxMutationEffects; i++)
			{
				Table_RoomMutation.Row row = (i < mutation.effects.Count) ? Table_RoomMutation.Get(mutation.effects[i]) : null;
				setDisplay(_effectRows[i], row != null);
				if (row == null)
				{
					continue;
				}

				_effectRows[i].EnableInClassList("room-info__pending", pending);
				_effectNames[i].text = Loc.Get(row.Name);
				_effectDescs[i].text = Loc.Get(row.Desc);
				_icons.SetAsync(_effectIcons[i], row.Icon, _ct).Forget();
			}
		}

		private void hideRewards(int from)
		{
			for (int i = from; i < MaxRewards; i++)
			{
				setDisplay(_rewardChips[i], false);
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

			Color gradeColor = ContractRowView.GetGradeColor(_gradeColors, row.Grade);
			_contractGrade.text = ItemGradeNames.Get(row.Grade) + "\n" + ContractRowView.FormatKind(row.TargetType);
			_contractGrade.style.color = gradeColor;
			ContractRowView.SetBorderColor(_contract, gradeColor);
			_contractGoal.text = ContractRowView.FormatGoal(slot).Replace("\n", " · ");
			_contractFill.style.width = Length.Percent(ContractRowView.GetProgressRatio(slot) * 100f);
			_contractProgress.text = ContractRowView.FormatProgress(slot);

			// 보상 — 의뢰 카드와 같은 미리보기(층 의뢰 보상 앞 2개 × 배율)
			ContractRowView.BuildRewardPreview(slot, _preview);
			for (int i = 0; i < MaxContractRewards; i++)
			{
				bool has = i < _preview.Count;
				setDisplay(_contractChips[i], has);
				if (has == true)
				{
					_contractCounts[i].text = CurrencyFormat.Short(_preview[i].count);
					_icons.SetAsync(_contractIcons[i], ContractRowView.GetIconAddress(_preview[i]), _ct).Forget();
				}
			}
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
				return Loc.Get(Localization.Room_NotEnterable);
			}

			if (FieldDirector.HasInstance == false)
			{
				return null;
			}

			FieldDirector director = FieldDirector.Instance;
			if (director.CurrentRoomId == room.ID)
			{
				return Loc.Get(Localization.Room_Current);
			}

			if (director.CanLeave == false)
			{
				return (director.InEncounter == true) ? Loc.Get(Localization.Room_InEncounter) : Loc.Get(Localization.Room_InAltar);
			}

			if (director.CurrentFieldId == room.FieldID && director.CanTeleport(room.ID) == false)
			{
				return Loc.Get(Localization.Room_CannotMove);
			}

			return null;
		}

		// NPC 방 — 보상 자리에 NPC 이름과 여는 기능 (월드진행 설계 8.4).
		private void bindNpc(Table_FieldRoom.Row room)
		{
			hideRewards(0);
			setDisplay(_rewardMult, false);

			IReadOnlyList<Table_NpcSpawn.Row> spawns = QuestCatalog.GetSpawnsOfRoom(room.ID);
			Table_Npc.Row npc = (spawns.Count > 0) ? Table_Npc.Get(spawns[0].NpcID) : null;
			_rewardCaption.text = (npc == null) ? string.Empty : QuestCatalog.GetNpcLabel(npc);

			UnlockContent content = findVisitUnlock(room.ID);
			setDisplay(_altarText, content != UnlockContent.None);
			if (content != UnlockContent.None)
			{
				_altarText.text = Loc.Format(Localization.Room_NpcFunction, ContentLock.GetName(content));
			}
		}

		// 그 방을 찾아가 여는 콘텐츠 — 방문 퀘스트의 UnlockContent.
		private static UnlockContent findVisitUnlock(int roomId)
		{
			IReadOnlyList<QuestCatalog.BakedQuest> chain = QuestCatalog.Chain;
			for (int i = 0; i < chain.Count; i++)
			{
				QuestCatalog.BakedQuest baked = chain[i];
				if (baked.target.type == QuestTargetType.RoomVisit && baked.target.roomId == roomId && baked.row.UnlockContent != UnlockContent.None)
				{
					return baked.row.UnlockContent;
				}
			}

			return UnlockContent.None;
		}

		private static string formatRoomType(FieldRoomType type)
		{
			switch (type)
			{
				case FieldRoomType.Start:
					return Loc.Get(Localization.RoomType_Start);
				case FieldRoomType.Side:
					return Loc.Get(Localization.RoomType_Side);
				case FieldRoomType.Final:
					return Loc.Get(Localization.RoomType_Final);
				case FieldRoomType.Altar:
					return Loc.Get(Localization.Common_Altar);
				case FieldRoomType.Npc:
					return Loc.Get(Localization.RoomType_Npc);
				default:
					return Loc.Get(Localization.Common_Normal);
			}
		}

		private static void setDisplay(VisualElement element, bool visible)
		{
			element.style.display = (visible == true) ? DisplayStyle.Flex : DisplayStyle.None;
		}
	}
}
