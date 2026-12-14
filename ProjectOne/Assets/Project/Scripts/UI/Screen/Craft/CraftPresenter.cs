using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using EDT;
using ProjectOne.Event;
using ProjectOne.Forge;
using ProjectOne.Items;
using ProjectOne.Network;
using ProjectOne.Shared;
using ProjectOne.Upgrade;
using ProjectOne.UserData;
using UnityEngine;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 제작 화면 모드 — CraftScreen.uxml 의 mode-0 ~ mode-4 순서와 일대일로 맞춘다.
	public enum CraftMode
	{
		Craft,		// 조합법 (CraftPresenter.Forge.cs)
		Reforge,
		Enhance,
		Promote,
		Transfer,
	}

	// 장비를 올려 두는 등록 칸.
	public enum CraftSlotRoot
	{
		Reforge,
		Enhance,		// Enhance/ItemRoot
		PromotePrev,	// Promote/PrevItemRoot — 현재 장비
		PromoteNext,	// Promote/NextItemRoot — 승급 후 미리보기
		TransferSource,	// Transfer/SourceItemRoot
		TransferTarget,	// Transfer/TargetItemRoot
	}

	// 그리드 슬롯 1칸 렌더 데이터 — 장착 여부는 인스턴스가 아니라 Loadout 이 정하므로 함께 넘긴다.
	public struct CraftSlotData
	{
		public EquipmentInstance instance;
		public bool equipped;
	}

	// 제작 화면 Presenter — 모드·필터 탭 상태와 등록된 장비를 들고, 강화·승급·전이 로직(ProjectOne.Upgrade)과
	// 재련(ProjectOne.Forge)을 호출한다. 제작 모드(조합법)는 CraftPresenter.Forge.cs 가 맡는다.
	public sealed partial class CraftPresenter : Presenter<CraftUI>
	{
		private const string EQUIPMENT_POPUP_ADDRESS = "UIPrefab_EquipmentPopup";
		private const string CONSUMABLE_POPUP_ADDRESS = "UIPrefab_ConsumablePopup";

		// 필터 탭 인덱스 — 프리펩 Bottom/TabMenu_Middle 의 Hierarchy 순서와 일대일로 맞춘다.
		private const int TAB_ALL = 0;
		private const int TAB_WEAPON = 1;
		private const int TAB_ARMOR = 2;
		private const int TAB_ACCESSORY = 3;
		private const int TAB_RELIC = 4;

		private const Localization MSG_MAX_LEVEL = Localization.Craft_MaxLevel;
		private const Localization MSG_MAX_GRADE = Localization.Craft_MaxGrade;
		private const Localization MSG_NOT_MAX_LEVEL = Localization.Craft_NotMaxLevel;
		private const Localization MSG_MAX_QUALITY = Localization.Craft_MaxQuality;
		private const Localization MSG_NO_REFORGE = Localization.Craft_NoReforge;

		// 그리드 정렬 기준 — Button_Sorting 클릭 시 선언 순서대로 순환한다 (EquipmentPresenter 와 같은 규칙).
		private enum SortModes
		{
			Grade,		// 등급순(기본)
			Enhance,	// 강화도순
			Quality,	// 품질순
		}

		private const int SORT_MODE_COUNT = 3;
		private const string SORT_MODE_PREF_KEY = "CraftSortMode";

		private CraftMode _mode = CraftMode.Craft;
		private int _filterTab = TAB_ALL;
		private SortModes _sortMode = SortModes.Grade;

		// 모드별 등록 장비 UID. 0 이면 빈 칸.
		private long _reforgeUid;
		private long _enhanceUid;
		private long _promoteUid;
		private long _sourceUid;
		private long _targetUid;

		// 재련에 보호석·재련석을 넣을지. 모자라면 다시 그릴 때 꺼진다.
		private bool _useProtect;
		private bool _useStone;
		private int _reforgeFromQuality;	// 응답 문구용 — 요청 시점 품질

		// 이번 rebuild 끝에 실행 성공 연출을 재생할지. 실행 성공 응답에서만 채운다.
		private bool _pendingPop;
		private bool _pendingForgePop;	// 제작 성공 — 결과 칸 강조

		// 승급·전이 서버 응답 대기 중 — 응답 전 재실행을 막는다. 강화는 EnhanceBatcher 가 묶어 보내므로 쓰지 않는다.
		private bool _pendingGrowth;
		private bool _isDisposed;

		private readonly List<CraftSlotData> _gridData = new List<CraftSlotData>();
		private readonly List<UpgradeCost> _costs = new List<UpgradeCost>(3);
		private readonly List<ForgeItemCost> _reforgeItems = new List<ForgeItemCost>(4);

		// 승급 후 미리보기용 가상 인스턴스. 인벤토리에 넣지 않고 표시에만 쓴다.
		private readonly EquipmentInstance _previewInstance = new EquipmentInstance();

		private CancellationTokenSource _rebuildCts;	// rebuild 단위 취소 (연속 호출 경합 방지)

		protected override void OnInitialize()
		{
			view.OnModeSelected += onModeSelected;
			view.OnLockedModeClicked += onLockedModeClicked;
			view.OnFilterSelected += onFilterSelected;
			view.OnGridSlotClicked += onGridSlotClicked;
			view.OnRegisteredSlotClicked += onRegisteredSlotClicked;
			view.OnActionClicked += onActionClicked;
			view.OnActionHeld += onActionHeld;
			view.OnCancelClicked += onCancelClicked;
			view.OnSortClicked += onSortClicked;
			view.OnReforgeStoneClicked += onReforgeStoneClicked;

			EventManager.Instance.Subscribe<EquipmentChangeEvent>(onEquipmentChanged);
			EventManager.Instance.Subscribe<InventoryChangeEvent>(onInventoryChanged);
			EventManager.Instance.Subscribe<ResourceChangeEvent>(onResourceChanged);

			initializeForge();
			loadSortMode();
		}

		protected override void OnDispose()
		{
			_isDisposed = true;

			// 닫기 없이 파괴되는 경우(씬 전환)에도 모아 둔 강화를 보낸다.
			EnhanceBatcher.Instance.Flush();

			if (_rebuildCts != null)
			{
				_rebuildCts.Cancel();
				_rebuildCts.Dispose();
				_rebuildCts = null;
			}

			view.OnModeSelected -= onModeSelected;
			view.OnLockedModeClicked -= onLockedModeClicked;
			view.OnFilterSelected -= onFilterSelected;
			view.OnGridSlotClicked -= onGridSlotClicked;
			view.OnRegisteredSlotClicked -= onRegisteredSlotClicked;
			view.OnActionClicked -= onActionClicked;
			view.OnActionHeld -= onActionHeld;
			view.OnCancelClicked -= onCancelClicked;
			view.OnSortClicked -= onSortClicked;
			view.OnReforgeStoneClicked -= onReforgeStoneClicked;

			EventManager.Instance.Unsubscribe<EquipmentChangeEvent>(onEquipmentChanged);
			EventManager.Instance.Unsubscribe<InventoryChangeEvent>(onInventoryChanged);
			EventManager.Instance.Unsubscribe<ResourceChangeEvent>(onResourceChanged);
			disposeForge();
		}

		// 열 때마다 제작 모드·전체 탭·빈 등록 칸에서 시작한다. 조합법 탭과 고른 조합법은 이어서 보인다.
		// 제작이 아직 잠겼으면(장비 강화만 해금) 강화 모드에서 시작한다. 재련도 제작과 함께 열린다.
		public override UniTask OnOpenAsync(CancellationToken ct)
		{
			bool craftLocked = ContentLock.IsUnlocked(UnlockContent.Craft) == false;
			view.SetModeLocked((int)CraftMode.Craft, craftLocked);
			view.SetModeLocked((int)CraftMode.Reforge, craftLocked);

			_mode = (craftLocked == true) ? CraftMode.Enhance : CraftMode.Craft;
			_filterTab = TAB_ALL;
			clearAllRegistrations();

			view.SelectModeTab((int)_mode);	// Select 는 OnTabChanged 를 발행하지 않으므로 직접 rebuild
			view.SelectFilterTab(_filterTab);
			applyRecipeTabView();
			view.ShowMode(_mode);
			view.SetSortLabel(getSortLabel(_sortMode));

			rebuild();
			return UniTask.CompletedTask;
		}

		// 모아 둔 강화를 창이 닫힐 때 바로 보낸다.
		public override UniTask OnCloseAsync()
		{
			EnhanceBatcher.Instance.Flush();
			return UniTask.CompletedTask;
		}

		// 모드를 지정하고 그 모드의 등록 칸에 장비를 올린 채로 시작한다 (장비 정보 팝업의 강화/승급 버튼).
		// 전이는 원본·대상 두 칸이라 한 장비로 미리 채울 대상이 정해지지 않는다 — 강화·승급만 받는다.
		public void Preselect(CraftMode mode, long uid)
		{
			_mode = mode;
			clearAllRegistrations();

			if (mode == CraftMode.Enhance)
			{
				_enhanceUid = uid;
			}
			else if (mode == CraftMode.Promote)
			{
				_promoteUid = uid;
			}

			view.SelectModeTab((int)_mode);
			view.ShowMode(_mode);
			rebuild();
		}

		// ── View 입력 핸들러 ──────────────────────────────────────────────

		// 모드를 바꾸면 모든 등록을 푼다 — 다른 모드에 올려 둔 장비가 그리드에서 계속 빠져 있지 않게.
		private void onModeSelected(int index)
		{
			_mode = (CraftMode)index;
			clearAllRegistrations();

			view.ShowMode(_mode);
			rebuild();
		}

		private void onLockedModeClicked(int index)
		{
			ContentLock.CheckOrNotify(UnlockContent.Craft);
		}

		private void onFilterSelected(int index)
		{
			_filterTab = index;
			rebuild();
		}

		// 정렬 버튼 — 기준을 다음 것으로 넘기고 라벨을 갱신한 뒤 다시 그린다.
		private void onSortClicked()
		{
			_sortMode = (SortModes)(((int)_sortMode + 1) % SORT_MODE_COUNT);
			UnityEngine.PlayerPrefs.SetInt(SORT_MODE_PREF_KEY, (int)_sortMode);
			UnityEngine.PlayerPrefs.Save();

			view.SetSortLabel(getSortLabel(_sortMode));
			rebuild();
		}

		// 그리드 클릭 — 현재 모드의 등록 칸에 올린다. 이미 차 있으면 교체한다.
		// 전이는 원본이 비었으면 원본, 아니면 대상 칸에 올린다.
		private void onGridSlotClicked(long uid)
		{
			switch (_mode)
			{
			case CraftMode.Reforge:
				_reforgeUid = uid;
				break;

			case CraftMode.Enhance:
				_enhanceUid = uid;
				break;

			case CraftMode.Promote:
				_promoteUid = uid;
				break;

			case CraftMode.Transfer:
				if (_sourceUid == 0)
				{
					_sourceUid = uid;
				}
				else
				{
					_targetUid = uid;
				}
				break;
			}

			rebuild();
		}

		// 등록 칸 클릭 — 올려 둔 장비의 정보 팝업을 읽기 전용으로 연다.
		// 읽기 전용 오버로드는 인벤토리를 조회하지 않으므로 승급 미리보기(가상 인스턴스)도 열린다.
		private void onRegisteredSlotClicked(CraftSlotRoot type)
		{
			EquipmentInstance instance = null;
			switch (type)
			{
			case CraftSlotRoot.Reforge:
				instance = findEquipment(_reforgeUid);
				break;

			case CraftSlotRoot.Enhance:
				instance = findEquipment(_enhanceUid);
				break;

			case CraftSlotRoot.PromotePrev:
				instance = findEquipment(_promoteUid);
				break;

			case CraftSlotRoot.PromoteNext:
				// 미리보기 칸의 슬롯은 승급 가능할 때만 존재하므로 가상 인스턴스가 곧 표시 대상이다.
				instance = _previewInstance;
				break;

			case CraftSlotRoot.TransferSource:
				instance = findEquipment(_sourceUid);
				break;

			case CraftSlotRoot.TransferTarget:
				instance = findEquipment(_targetUid);
				break;
			}

			if (instance == null)
			{
				return;
			}

			UIManager.Instance.ShowItemInfoPopupAsync(EQUIPMENT_POPUP_ADDRESS, instance, view.GetDestroyToken()).Forget();
		}

		// 실행 — 강화는 즉시 적용하고 묶어 보낸다(EnhanceBatcher).
		// 재련·승급·전이는 로컬로 미리 판정해 서버에 요청하고, 차감·변경은 서버 응답에서 반영한다.
		// 제작 모드는 이 버튼이 없다 — 조합법 트리의 제작하기 버튼(onForgeActionClicked)을 쓴다.
		private void onActionClicked()
		{
			if (_mode == CraftMode.Craft)
			{
				return;
			}

			if (_mode == CraftMode.Enhance)
			{
				enhance();
				return;
			}

			if (_pendingGrowth == true || NetworkManager.Instance.IsLoggedIn == false)
			{
				return;
			}

			switch (_mode)
			{
			case CraftMode.Reforge:
				requestReforge(findEquipment(_reforgeUid));
				break;

			case CraftMode.Promote:
				requestPromote(findEquipment(_promoteUid));
				break;

			case CraftMode.Transfer:
				requestTransfer(findEquipment(_sourceUid), findEquipment(_targetUid));
				break;
			}
		}

		// 누른 채 반복 — 강화만 반복한다.
		private void onActionHeld()
		{
			if (_mode == CraftMode.Enhance)
			{
				enhance();
			}
		}

		// 강화 1회 — 즉시 적용되므로 서버를 기다리지 않고 연출한다.
		// 적용 중 재화·장비 이벤트로 rebuild 가 먼저 돌 수 있어, 연출은 적용이 끝난 뒤의 rebuild 에 싣는다.
		private void enhance()
		{
			if (EnhanceBatcher.Instance.TryEnhance(findEquipment(_enhanceUid)) == false)
			{
				return;
			}

			_pendingPop = true;
			rebuild();
		}

		private void requestReforge(EquipmentInstance instance)
		{
			if (ForgeService.GetReforgeBlock(instance) != ReforgeBlock.None)
			{
				return;
			}

			if (ForgeService.IsReforgeAffordable(instance, _useProtect, _useStone) == false)
			{
				return;
			}

			ForgeReforgeRequest request = new ForgeReforgeRequest();
			request.uid = instance.uid;
			request.fromQuality = instance.quality;
			request.useProtect = _useProtect;
			request.useStone = _useStone;
			_reforgeFromQuality = instance.quality;
			_pendingGrowth = true;
			NetworkManager.Instance.RequestForgeReforge(request, onReforgeResponse);
		}

		// 돌 칸 — 넣기/빼기. 모자라면 넣지 않고 알린다.
		private void onReforgeStoneClicked(int index)
		{
			EquipmentInstance instance = findEquipment(_reforgeUid);
			if (instance == null || ForgeService.GetReforgeBlock(instance) != ReforgeBlock.None)
			{
				return;
			}

			bool isProtect = index == CraftUI.REFORGE_PROTECT;
			bool turnOn = isProtect ? (_useProtect == false) : (_useStone == false);
			if (turnOn == true)
			{
				ForgeItemCost protect;
				ForgeItemCost stone;
				ForgeService.GetReforgeStones(instance, out protect, out stone);
				ForgeItemCost cost = isProtect ? protect : stone;
				if (cost.IsEnough == false)
				{
					Table_Item.Row row = Table_Item.Get(cost.itemId);
					UIManager.Instance.ShowAlertMessage(Loc.Format(Localization.Craft_NotEnoughItem, (row != null) ? Loc.Get(row.Name) : string.Empty));
					return;
				}
			}

			if (isProtect == true)
			{
				_useProtect = turnOn;
			}
			else
			{
				_useStone = turnOn;
			}

			rebuild();
		}

		// 계정 반영은 창이 닫혔어도 한다 — 서버에는 이미 저장됐다.
		private void onReforgeResponse(bool success, ForgeReforgeResponse data, string error)
		{
			_pendingGrowth = false;

			if (success == false || data == null)
			{
				Debug.LogWarning($"[Craft] 재련 실패: {error}");
				return;
			}

			ForgeService.ApplyReforgeResponse(data);

			if (_isDisposed == true)
			{
				return;
			}

			// rolled 가 0 이면 상태만 맞춘 응답이다.
			if (data.rolled > 0 && data.equipment != null)
			{
				UIManager.Instance.ShowAlertMessage(getReforgeMessage(_reforgeFromQuality, data.rolled, data.equipment.quality));
				_pendingPop = true;
			}

			rebuild();
		}

		private void requestPromote(EquipmentInstance instance)
		{
			if (EquipmentUpgrade.CanPromote(instance) == false)
			{
				return;
			}

			EquipmentUpgrade.GetPromoteCost(instance, _costs);
			if (EquipmentUpgrade.IsAffordable(_costs) == false)
			{
				return;
			}

			EquipmentPromoteRequest request = new EquipmentPromoteRequest();
			request.uid = instance.uid;
			_pendingGrowth = true;
			NetworkManager.Instance.RequestEquipmentPromote(request, onGrowthResponse);
		}

		private void requestTransfer(EquipmentInstance source, EquipmentInstance target)
		{
			if (EquipmentTransfer.GetBlock(source, target) != TransferBlock.None)
			{
				return;
			}

			EquipmentTransferRequest request = new EquipmentTransferRequest();
			request.sourceUid = source.uid;
			request.targetUid = target.uid;
			_pendingGrowth = true;
			NetworkManager.Instance.RequestEquipmentTransfer(request, onGrowthResponse);
		}

		// 계정 반영은 창이 닫혔어도 한다 — 서버에는 이미 저장됐다. 연출·다시 그리기만 창이 살아 있을 때 한다.
		// 반영 중 재화·장비 이벤트로 rebuild 가 먼저 돌 수 있어, 연출은 반영이 끝난 뒤의 rebuild 에 싣는다.
		private void onGrowthResponse(bool success, EquipmentGrowthResponse data, string error)
		{
			_pendingGrowth = false;

			if (success == false || data == null)
			{
				Debug.LogWarning($"[Craft] 장비 성장 실패: {error}");
				return;
			}

			EquipmentUpgrade.ApplyGrowthResponse(data);

			if (_isDisposed == true)
			{
				return;
			}

			_pendingPop = true;
			rebuild();
		}

		// 현재 모드의 등록을 모두 푼다.
		private void onCancelClicked()
		{
			switch (_mode)
			{
			case CraftMode.Reforge:
				_reforgeUid = 0;
				break;

			case CraftMode.Enhance:
				_enhanceUid = 0;
				break;

			case CraftMode.Promote:
				_promoteUid = 0;
				break;

			case CraftMode.Transfer:
				_sourceUid = 0;
				_targetUid = 0;
				break;
			}

			rebuild();
		}

		private void onEquipmentChanged(EquipmentChangeEvent e)
		{
			rebuild();
		}

		private void onInventoryChanged(InventoryChangeEvent e)
		{
			rebuild();
		}

		// 보유량이 바뀌면 비용 부족 표시와 버튼 상태가 달라진다.
		private void onResourceChanged(ResourceChangeEvent e)
		{
			rebuild();
		}

		// ── 렌더 ──────────────────────────────────────────────────────────

		private void rebuild()
		{
			if (_rebuildCts != null)
			{
				_rebuildCts.Cancel();
				_rebuildCts.Dispose();
			}

			_rebuildCts = CancellationTokenSource.CreateLinkedTokenSource(view.GetDestroyToken());
			rebuildAsync(_rebuildCts.Token).Forget();
		}

		private async UniTaskVoid rebuildAsync(CancellationToken ct)
		{
			// 사라진 장비(판매 등)가 등록 칸에 남지 않도록 먼저 정리한다.
			validateRegistrations();

			// 제작 모드는 장비 목록·등록 칸 대신 조합법 목록·트리를 그린다.
			if (_mode == CraftMode.Craft)
			{
				await renderForgeAsync(ct);
				if (ct.IsCancellationRequested == false && _pendingForgePop == true)
				{
					view.PlayForgePop();
					_pendingForgePop = false;
				}

				return;
			}

			buildGridData();
			await view.RenderGridAsync(_gridData, ct);
			if (ct.IsCancellationRequested == true)
			{
				return;
			}

			switch (_mode)
			{
			case CraftMode.Reforge:
				await renderReforgeAsync(ct);
				break;

			case CraftMode.Enhance:
				await renderEnhanceAsync(ct);
				break;

			case CraftMode.Promote:
				await renderPromoteAsync(ct);
				break;

			case CraftMode.Transfer:
				await renderTransferAsync(ct);
				break;
			}

			if (ct.IsCancellationRequested == true)
			{
				return;
			}

			// 아이콘 바인딩이 끝난 뒤에 재생한다 — 바뀐 등급·레벨이 보이는 채로 커졌다 줄어야 한다.
			if (_pendingPop == true)
			{
				playPop();
				_pendingPop = false;
			}
		}

		// 재련 — 보호석 · 칸 · 재련석 + 지금 품질 안내 + 비용(재료 · 재화).
		private async UniTask renderReforgeAsync(CancellationToken ct)
		{
			EquipmentInstance instance = findEquipment(_reforgeUid);
			await view.RenderRegisteredAsync(CraftSlotRoot.Reforge, instance, ct);

			string disableMessage = null;
			string info = Loc.Get(Localization.Craft_ReforgeGuide);
			bool canRun = false;
			ForgeItemCost protect = new ForgeItemCost();
			ForgeItemCost stone = new ForgeItemCost();
			_reforgeItems.Clear();
			_costs.Clear();
			if (instance != null)
			{
				info = Loc.Format(Localization.Craft_ReforgeInfo, EquipmentQuality.Format(instance.quality));

				ReforgeBlock block = ForgeService.GetReforgeBlock(instance);
				if (block == ReforgeBlock.MaxQuality)
				{
					disableMessage = Loc.Get(MSG_MAX_QUALITY);
				}
				else if (block == ReforgeBlock.Invalid)
				{
					disableMessage = Loc.Get(MSG_NO_REFORGE);
				}
				else
				{
					ForgeService.GetReforgeStones(instance, out protect, out stone);

					// 넣기로 한 돌이 다 떨어졌으면 끈다.
					_useProtect = _useProtect && protect.IsEnough;
					_useStone = _useStone && stone.IsEnough;

					ForgeService.GetReforgeCosts(instance, _reforgeItems, _costs);
					canRun = ForgeService.IsReforgeAffordable(instance, _useProtect, _useStone);
				}
			}

			view.SetReforgeInfo(info);
			await view.RenderReforgeStonesAsync(protect.itemId > 0, protect, _useProtect, stone, _useStone, ct);
			await view.RenderRequirementAsync(CraftMode.Reforge, instance != null, _reforgeItems, _costs, disableMessage, ct);

			view.SetActionInteractable(CraftMode.Reforge, canRun);
			view.SetCancelVisible(CraftMode.Reforge, instance != null);
		}

		// 재련 결과 문구 — 보호석으로 지켰으면 굴린 값도 알려 준다.
		private static string getReforgeMessage(int from, int rolled, int now)
		{
			if (now != rolled)
			{
				return Loc.Format(Localization.Craft_ReforgeProtected, EquipmentQuality.Format(rolled), EquipmentQuality.Format(now));
			}

			return Loc.Format(Localization.Craft_ReforgeResult, EquipmentQuality.Format(from), EquipmentQuality.Format(now));
		}

		private async UniTask renderEnhanceAsync(CancellationToken ct)
		{
			EquipmentInstance instance = findEquipment(_enhanceUid);
			await view.RenderRegisteredAsync(CraftSlotRoot.Enhance, instance, ct);

			string disableMessage = null;
			_costs.Clear();
			if (instance != null)
			{
				if (EquipmentUpgrade.CanEnhance(instance) == false)
				{
					disableMessage = Loc.Get(MSG_MAX_LEVEL);
				}
				else
				{
					EquipmentUpgrade.GetEnhanceCost(instance, _costs);
				}
			}

			await view.RenderRequirementAsync(CraftMode.Enhance, instance != null, _costs, disableMessage, ct);

			bool canRun = disableMessage == null && EquipmentUpgrade.IsAffordable(_costs);
			view.SetActionInteractable(CraftMode.Enhance, instance != null && canRun);
			view.SetCancelVisible(CraftMode.Enhance, instance != null);
		}

		// 승급 가능하면 NextItemRoot 에 다음 등급 미리보기를, 불가하면 이유 문구와 빈 칸을 보여준다.
		private async UniTask renderPromoteAsync(CancellationToken ct)
		{
			EquipmentInstance instance = findEquipment(_promoteUid);
			await view.RenderRegisteredAsync(CraftSlotRoot.PromotePrev, instance, ct);

			string disableMessage = null;
			EquipmentInstance preview = null;
			_costs.Clear();
			if (instance != null)
			{
				PromoteBlock block = EquipmentUpgrade.GetPromoteBlock(instance);
				disableMessage = getPromoteMessage(block);
				if (block == PromoteBlock.None)
				{
					preview = buildPreview(instance);
					EquipmentUpgrade.GetPromoteCost(instance, _costs);
				}
			}

			await view.RenderRegisteredAsync(CraftSlotRoot.PromoteNext, preview, ct);
			await view.RenderRequirementAsync(CraftMode.Promote, instance != null, _costs, disableMessage, ct);

			bool canRun = preview != null && EquipmentUpgrade.IsAffordable(_costs);
			view.SetActionInteractable(CraftMode.Promote, canRun);
			view.SetCancelVisible(CraftMode.Promote, instance != null);
		}

		// 비용은 두 칸이 모두 찼을 때만 보인다.
		private async UniTask renderTransferAsync(CancellationToken ct)
		{
			EquipmentInstance source = findEquipment(_sourceUid);
			EquipmentInstance target = findEquipment(_targetUid);
			await view.RenderRegisteredAsync(CraftSlotRoot.TransferSource, source, ct);
			await view.RenderRegisteredAsync(CraftSlotRoot.TransferTarget, target, ct);

			bool ready = source != null && target != null;
			_costs.Clear();
			if (ready == true)
			{
				EquipmentTransfer.GetCost(source, target, _costs);
			}

			await view.RenderRequirementAsync(CraftMode.Transfer, ready, _costs, null, ct);

			view.SetActionInteractable(CraftMode.Transfer, ready == true && EquipmentTransfer.GetBlock(source, target) == TransferBlock.None);
			view.SetCancelVisible(CraftMode.Transfer, source != null || target != null);
		}

		private void playPop()
		{
			switch (_mode)
			{
			case CraftMode.Reforge:
				view.PlayPop(CraftSlotRoot.Reforge);
				break;

			case CraftMode.Enhance:
				view.PlayPop(CraftSlotRoot.Enhance);
				break;

			case CraftMode.Promote:
				view.PlayPop(CraftSlotRoot.PromoteNext);
				break;

			case CraftMode.Transfer:
				view.PlayPop(CraftSlotRoot.TransferSource);
				view.PlayPop(CraftSlotRoot.TransferTarget);
				break;
			}
		}

		// 그리드는 보유 장비 전체(장착중 포함)에서 필터 탭에 맞고 현재 모드에 등록되지 않은 것만 나열한다.
		// 전이는 원본이 등록되면 그 원본의 대상이 될 수 있는 장비만 남긴다.
		private void buildGridData()
		{
			_gridData.Clear();

			Loadout loadout = Account.Instance.Loadout;
			IReadOnlyList<EquipmentInstance> all = Account.Instance.Inventory.GetAllEquipments();
			EquipmentInstance source = (_mode == CraftMode.Transfer) ? findEquipment(_sourceUid) : null;

			for (int i = 0; i < all.Count; i++)
			{
				EquipmentInstance instance = all[i];
				Table_Equipment.Row equip = instance.Equipment;
				if (equip == null)
				{
					continue;
				}

				if (matchesTab(equip.EquipSlotType) == false)
				{
					continue;
				}

				if (isRegistered(instance.uid) == true)
				{
					continue;
				}

				if (source != null && isTransferTarget(source, instance) == false)
				{
					continue;
				}

				CraftSlotData data;
				data.instance = instance;
				data.equipped = loadout.GetSlot(equip.EquipSlotType) == instance.uid;
				_gridData.Add(data);
			}

			sortGrid();
		}

		// 현재 정렬 기준에 맞는 비교자를 골라 그리드를 정렬한다.
		private void sortGrid()
		{
			switch (_sortMode)
			{
			case SortModes.Enhance:
				_gridData.Sort(compareByEnhance);
				break;

			case SortModes.Quality:
				_gridData.Sort(compareByQuality);
				break;

			default:
				_gridData.Sort(compareEquipment);
				break;
			}
		}

		// 대상 자격 — 같은 착용 부위, 다른 인스턴스, 교체할 차이가 있고 비용 행이 있는 것.
		// 재화 부족은 대상의 문제가 아니므로 걸러내지 않는다 (버튼만 막힌다).
		private bool isTransferTarget(EquipmentInstance source, EquipmentInstance candidate)
		{
			TransferBlock block = EquipmentTransfer.GetBlock(source, candidate);
			return block == TransferBlock.None || block == TransferBlock.NotEnough;
		}

		private bool isRegistered(long uid)
		{
			switch (_mode)
			{
			case CraftMode.Reforge:
				return uid == _reforgeUid;

			case CraftMode.Enhance:
				return uid == _enhanceUid;

			case CraftMode.Promote:
				return uid == _promoteUid;

			case CraftMode.Transfer:
				return uid == _sourceUid || uid == _targetUid;
			}

			return false;
		}

		// 착용 부위 → 필터 탭 (EquipmentPresenter.matchesTab 과 같은 매핑).
		private bool matchesTab(EquipSlotTypes slot)
		{
			switch (_filterTab)
			{
			case TAB_ALL:
				return true;

			case TAB_WEAPON:
				return slot == EquipSlotTypes.Weapon;

			case TAB_ARMOR:
				return slot == EquipSlotTypes.Helmet || slot == EquipSlotTypes.Armor
					|| slot == EquipSlotTypes.Gloves || slot == EquipSlotTypes.Boots;

			case TAB_ACCESSORY:
				return slot == EquipSlotTypes.Ring || slot == EquipSlotTypes.Amulet;

			case TAB_RELIC:
				return slot == EquipSlotTypes.Relic;
			}

			return false;
		}

		// 등급 내림차순 → 동급은 강화 레벨 내림차순 → 그래도 같으면 UID 오름차순.
		private int compareEquipment(CraftSlotData a, CraftSlotData b)
		{
			int ga = (int)a.instance.grade;
			int gb = (int)b.instance.grade;
			if (ga != gb)
			{
				return gb.CompareTo(ga);
			}

			if (a.instance.level != b.instance.level)
			{
				return b.instance.level.CompareTo(a.instance.level);
			}

			return a.instance.uid.CompareTo(b.instance.uid);
		}

		// 강화 레벨 내림차순 → 동레벨은 등급 내림차순 → 그래도 같으면 UID 오름차순.
		private int compareByEnhance(CraftSlotData a, CraftSlotData b)
		{
			if (a.instance.level != b.instance.level)
			{
				return b.instance.level.CompareTo(a.instance.level);
			}

			return compareGradeThenUid(a, b);
		}

		// 품질 내림차순 → 동일 품질은 등급 내림차순 → 그래도 같으면 UID 오름차순.
		private int compareByQuality(CraftSlotData a, CraftSlotData b)
		{
			if (a.instance.quality != b.instance.quality)
			{
				return b.instance.quality.CompareTo(a.instance.quality);
			}

			return compareGradeThenUid(a, b);
		}

		// 강화도·품질 정렬의 공통 뒤순위 — 등급 내림차순 → UID 오름차순.
		private int compareGradeThenUid(CraftSlotData a, CraftSlotData b)
		{
			int ga = (int)a.instance.grade;
			int gb = (int)b.instance.grade;
			if (ga != gb)
			{
				return gb.CompareTo(ga);
			}

			return a.instance.uid.CompareTo(b.instance.uid);
		}

		// 저장된 정렬 기준을 불러온다. 범위 밖 값은 기본값(등급순)으로 되돌린다.
		private void loadSortMode()
		{
			int saved = UnityEngine.PlayerPrefs.GetInt(SORT_MODE_PREF_KEY, (int)SortModes.Grade);
			if (saved < 0 || saved >= SORT_MODE_COUNT)
			{
				saved = (int)SortModes.Grade;
			}

			_sortMode = (SortModes)saved;
		}

		// 정렬 버튼에 표시할 기준명.
		private string getSortLabel(SortModes mode)
		{
			switch (mode)
			{
			case SortModes.Enhance:
				return Loc.Get(Localization.Common_SortEnhance);

			case SortModes.Quality:
				return Loc.Get(Localization.Common_SortQuality);
			}

			return Loc.Get(Localization.Common_SortGrade);
		}

		// ── 내부 ──────────────────────────────────────────────────────────

		// 승급 후 모습 — 등급만 다음 것으로 바꾼다 (레벨·품질은 승급에서 유지된다).
		private EquipmentInstance buildPreview(EquipmentInstance instance)
		{
			_previewInstance.uid = 0;
			_previewInstance.itemId = instance.itemId;
			_previewInstance.grade = EquipmentUpgrade.GetNextGrade(instance);
			_previewInstance.level = instance.level;
			_previewInstance.quality = instance.quality;
			return _previewInstance;
		}

		private string getPromoteMessage(PromoteBlock block)
		{
			switch (block)
			{
			case PromoteBlock.MaxGrade:
				return Loc.Get(MSG_MAX_GRADE);

			case PromoteBlock.NotMaxLevel:
				return Loc.Get(MSG_NOT_MAX_LEVEL);
			}

			return null;
		}

		private EquipmentInstance findEquipment(long uid)
		{
			if (uid == 0)
			{
				return null;
			}

			return Account.Instance.Inventory.GetEquipment(uid);
		}

		private void validateRegistrations()
		{
			if (findEquipment(_reforgeUid) == null)
			{
				_reforgeUid = 0;
			}

			if (findEquipment(_enhanceUid) == null)
			{
				_enhanceUid = 0;
			}

			if (findEquipment(_promoteUid) == null)
			{
				_promoteUid = 0;
			}

			if (findEquipment(_sourceUid) == null)
			{
				_sourceUid = 0;
			}

			if (findEquipment(_targetUid) == null)
			{
				_targetUid = 0;
			}
		}

		private void clearAllRegistrations()
		{
			_reforgeUid = 0;
			_useProtect = false;
			_useStone = false;
			_enhanceUid = 0;
			_promoteUid = 0;
			_sourceUid = 0;
			_targetUid = 0;
			_pendingPop = false;
		}
	}
}
