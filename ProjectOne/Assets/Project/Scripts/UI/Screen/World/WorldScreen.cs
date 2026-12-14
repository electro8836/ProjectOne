using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Currency;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Map;
using ProjectOne.Mercenaries;
using ProjectOne.Network;
using ProjectOne.Reward;
using ProjectOne.UserData;
using ProjectOne.Shared;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 모험 탭 (UIPrefab_WorldScreen, 월드진행 설계 8.3). 레이아웃은 UIToolkit/Screens/World/WorldScreen.uxml.
	//
	// 네비게이션 바의 모험 탭이 연다 — 마을 · 필드 어디서나.
	//   위    : [필드 | 월드보스 | 용병] 토글 + 월드 판(◀ 월드 ▶ · 진행도). 월드를 넘기면 아래 내용이 그 월드 것으로 바뀐다.
	//           마지막으로 고른 토글은 기기에 저장해 다음에 열 때 그대로 연다.
	//   필드  : 층 칩 · 고른 층의 지도 판(FieldMapPanel) · 제단 도크(모든 월드 공통).
	//           들어갈 수 있는 방이나 발견한 제단을 누르면 그 방으로 간다.
	//   월드보스: 그 월드의 보스 초상화 줄 · 고른 보스의 큰 그림 · 설명 · 보상 · 소환석 · [도전].
	//           월드를 완료(마지막 층 보스 처치)해야 열린다. 보상 · 전투는 아직 없어 "준비 중"이다.
	//   용병  : 월드에 묶이지 않아 월드 판을 숨기고 제목을 "용병단"으로 바꾼다. 계급 판 · 다음 승급 시험 · 의뢰(계급 설계 5장).
	//           의뢰 칸은 받지 않음 [수락][교체] · 받음 [이동][포기] · 완료 [보고]. [이동]은 필드 토글로 바꿔 걸린 방의 방 정보 시트를 연다.
	//           [승급 시험]은 누적 공적이 모자라면 꺼지고, 아니면 서버 런을 받아 시험 전투장으로 간다.
	// 방 칸 · 의뢰 [이동] → 방 정보 시트(월드진행 설계 8.4)의 [이동]으로 간다. 제단 도크는 바로 간다.
	// 이동: 지금 층의 방이면 순간이동, 다른 층이거나 마을이면 그 층 씬을 다시 로드해 그 방에서 시작한다(설계 7.4).
	// 수호자 조우 · 제단 판 중에는 이동하지 않는다.
	public sealed class WorldScreen : ToolkitScreen
	{
		private const Localization ComingSoon = Localization.Common_ComingSoon;
		private const Localization BossLocked = Localization.World_BossLocked;
		private const string ModePrefKey = "AdventureTab.Mode";	// 마지막 토글 — Mode* 값
		private const Localization TitleAdventure = Localization.Nav_Adventure;
		private const Localization TitleMercenary = Localization.Unlock_Mercenary;
		private const Localization ReportPending = Localization.World_ReportPending;
		private const Localization NotEnoughDia = Localization.World_NotEnoughDia;
		private const Localization TrialUnavailable = Localization.World_TrialUnavailable;
		private const Localization BossUnavailable = Localization.World_BossUnavailable;
		private const Localization AcceptFull = Localization.World_AcceptFull;

		private const int ModeField = 0;
		private const int ModeBoss = 1;
		private const int ModeMercenary = 2;

		private sealed class FloorChip
		{
			public Button root;
			public Label name;
			public Label state;
		}

		private sealed class AltarCard
		{
			public Table_FieldAltar.Row altar;
			public VisualElement root;
			public VisualElement icon;
			public Label mark;
			public Label name;
			public VisualElement bottom;
			public Label stage;
			public Label sealText;
		}

		private sealed class BossCard
		{
			public Table_WorldBoss.Row boss;
			public VisualElement root;
		}

		[SerializeField] private EDT.Currency[] _headerCurrencies = { EDT.Currency.Gold, EDT.Currency.Dia };	// 제목 줄 재화 캡슐(최대 3)
		[SerializeField] private ItemGradeColorTable _gradeColors;	// 등급 색상 SO — 의뢰 등급 색

		private readonly ToolkitIconLoader _icons = new ToolkitIconLoader();
		private readonly List<int> _worlds = new List<int>();
		private readonly List<Table_Field.Row> _fields = new List<Table_Field.Row>();
		private readonly List<FloorChip> _floorChips = new List<FloorChip>();
		private readonly List<AltarCard> _altarCards = new List<AltarCard>();
		private readonly List<BossCard> _bossCards = new List<BossCard>();
		private readonly List<ContractRowView> _contractRows = new List<ContractRowView>();
		private readonly List<GrantedReward> _granted = new List<GrantedReward>();

		private HeaderCurrencyBar _currencyBar;
		private FieldMapPanel _panel;
		private CancellationToken _ct;

		private VisualElement _banner;
		private Button _worldPrev;
		private Button _worldNext;
		private Label _worldNumber;
		private Label _worldName;
		private VisualElement _worldFill;
		private Label _worldPercent;

		private Button _modeField;
		private Button _modeBoss;
		private Button _modeMercenary;
		private Label _headerTitle;
		private VisualElement _mercenaryView;
		private Label _mercBadge;
		private Label _mercRankName;
		private Label _mercRankStats;
		private Label _mercTrialTitle;
		private Label _mercTrialSub;
		private Button _mercTrialButton;
		private VisualElement _mercMeritFill;
		private Label _mercMeritText;
		private Label _contractTitle;
		private VisualElement _mercToggleBadge;
		private ScrollView _contractList;
		private bool _contractPending;
		private int _pendingSlot = -1;		// 보고·교체 요청 중인 칸 — 응답의 새 의뢰가 이 칸에 걸린다
		private bool _trialPending;
		private bool _bossPending;
		private VisualElement _bossLock;
		private VisualElement _mercLock;
		private VisualElement _fieldView;
		private VisualElement _bossView;

		private ScrollView _floors;
		private ScrollView _altars;
		private VisualElement _gridArea;
		private VisualElement _grid;

		private ScrollView _bosses;
		private VisualElement _bossPortrait;
		private Label _bossName;
		private Label _bossPower;
		private Label _bossDesc;
		private Label _bossPattern;
		private Label _bossTip;
		private Label _stoneCount;
		private int _stoneShown = -1;
		private Label _bossFree;
		private Label _rewardNormal;
		private Label _rewardUnique;
		private Label _rewardFirst;
		private Button _bossChallenge;
		private readonly List<RewardPreviewItem> _rewardBuffer = new List<RewardPreviewItem>(4);
		private readonly System.Text.StringBuilder _rewardText = new System.Text.StringBuilder(64);

		private int _worldId;
		private int _fieldId;
		private int _bossId;
		private int _mode;
		private Vector2 _gridLayout;		// 마지막으로 배율을 건 (남은 자리 폭, 높이) — 바뀔 때만 다시 건다
		private Vector2 _gridSize;

		protected override void OnBind(VisualElement root)
		{
			_ct = this.GetCancellationTokenOnDestroy();

			_banner = root.Q("world-banner");
			_worldPrev = root.Q<Button>("world-prev");
			_worldNext = root.Q<Button>("world-next");
			_worldNumber = root.Q<Label>("world-number");
			_worldName = root.Q<Label>("world-name");
			_worldFill = root.Q("world-fill");
			_worldPercent = root.Q<Label>("world-percent");
			_worldPrev.clicked += onWorldPrevClicked;
			_worldNext.clicked += onWorldNextClicked;

			_modeField = root.Q<Button>("mode-field");
			_modeBoss = root.Q<Button>("mode-boss");
			_modeMercenary = root.Q<Button>("mode-mercenary");
			_headerTitle = root.Q<Label>("header-title");
			_mercenaryView = root.Q("mercenary-view");
			_mercBadge = root.Q<Label>("merc-badge");
			_mercRankName = root.Q<Label>("merc-rank-name");
			_mercRankStats = root.Q<Label>("merc-rank-stats");
			_mercTrialTitle = root.Q<Label>("merc-trial-title");
			_mercTrialSub = root.Q<Label>("merc-trial-sub");
			_mercTrialButton = root.Q<Button>("merc-trial-button");
			_mercTrialButton.clicked += onTrialClicked;
			_mercMeritFill = root.Q("merc-merit-fill");
			_mercMeritText = root.Q<Label>("merc-merit-text");
			_contractTitle = root.Q<Label>("merc-contracts-title");
			_mercToggleBadge = root.Q("merc-toggle-badge");
			_contractList = root.Q<ScrollView>("merc-contracts");
			_contractList.AddManipulator(new ScrollDragManipulator(_contractList));
			_bossLock = root.Q("boss-lock");
			_mercLock = root.Q("merc-lock");
			_fieldView = root.Q("field-view");
			_bossView = root.Q("boss-view");
			_modeField.clicked += onModeFieldClicked;
			_modeBoss.RegisterCallback<ClickEvent>(onModeBossClicked);
			_modeMercenary.clicked += onModeMercenaryClicked;

			_floors = root.Q<ScrollView>("floors");
			_floors.AddManipulator(new ScrollDragManipulator(_floors));
			_altars = root.Q<ScrollView>("altars");
			_altars.AddManipulator(new ScrollDragManipulator(_altars));
			_gridArea = root.Q("grid-area");
			_grid = root.Q("grid");
			_gridArea.RegisterCallback<GeometryChangedEvent>(onGridGeometryChanged);
			_grid.RegisterCallback<GeometryChangedEvent>(onGridGeometryChanged);

			_bosses = root.Q<ScrollView>("bosses");
			_bosses.AddManipulator(new ScrollDragManipulator(_bosses));
			_bossPortrait = root.Q("boss-portrait");
			_bossName = root.Q<Label>("boss-name");
			_bossPower = root.Q<Label>("boss-power");
			_bossDesc = root.Q<Label>("boss-desc");
			_bossPattern = root.Q<Label>("boss-pattern");
			_bossTip = root.Q<Label>("boss-tip");
			_stoneCount = root.Q<Label>("boss-stone-count");
			Table_Currency.Row stone = Table_Currency.Get(EDT.Currency.WorldBossStone);
			root.Q<Label>("boss-stone-name").text = (stone != null) ? Loc.Get(stone.Name) : string.Empty;
			_icons.SetAsync(root.Q("boss-stone-icon"), (stone != null) ? stone.Icon : string.Empty, _ct).Forget();
			_bossFree = root.Q<Label>("boss-free");
			_rewardNormal = root.Q<Label>("boss-reward-normal");
			_rewardUnique = root.Q<Label>("boss-reward-unique");
			_rewardFirst = root.Q<Label>("boss-reward-first");
			_bossChallenge = root.Q<Button>("boss-challenge");
			_bossChallenge.clicked += onBossChallengeClicked;

			_panel = new FieldMapPanel(root);
			_panel.GradeColors = _gradeColors;
			_panel.OnRoomClicked += onRoomClicked;

			_currencyBar = new HeaderCurrencyBar(root.Q("header-currencies"), _headerCurrencies, _icons, _ct);

			EventManager.Instance.Subscribe<FieldProgressChangedEvent>(onProgressChanged);
			EventManager.Instance.Subscribe<ResourceChangeEvent>(onResourceChanged);
			EventManager.Instance.Subscribe<MercenaryChangedEvent>(onMercenaryChanged);
		}

		protected override void OnDestroy()
		{
			if (IsBound == true)
			{
				EventManager.Instance.Unsubscribe<FieldProgressChangedEvent>(onProgressChanged);
				EventManager.Instance.Unsubscribe<ResourceChangeEvent>(onResourceChanged);
				EventManager.Instance.Unsubscribe<MercenaryChangedEvent>(onMercenaryChanged);
				for (int i = 0; i < _contractRows.Count; i++)
				{
					_contractRows[i].OnAction -= onContractAction;
				}

				_worldPrev.clicked -= onWorldPrevClicked;
				_worldNext.clicked -= onWorldNextClicked;
				_modeField.clicked -= onModeFieldClicked;
				_modeMercenary.clicked -= onModeMercenaryClicked;
				_mercTrialButton.clicked -= onTrialClicked;
				_bossChallenge.clicked -= onBossChallengeClicked;
				_panel.OnRoomClicked -= onRoomClicked;
				_panel.Dispose();
				_currencyBar.Dispose();
			}

			_icons.ReleaseAll();
			base.OnDestroy();
		}

		public override UniTask OnOpenAsync(CancellationToken ct)
		{
			collectWorlds();
			buildAltars();
			refreshAltars();

			setWorld(FieldProgress.GetCurrentWorldId());
			refreshMercenary();
			refreshContracts();

			int mode = PlayerPrefs.GetInt(ModePrefKey, ModeField);
			if (mode == ModeBoss && isBossOpen() == false)
			{
				mode = ModeField;
			}

			bool mercenaryOpen = ContentLock.IsUnlocked(UnlockContent.Mercenary);
			setVisible(_mercLock, mercenaryOpen == false);
			if (mode == ModeMercenary && mercenaryOpen == false)
			{
				mode = ModeField;
			}

			setMode(mode);
			refreshStone();
			return UniTask.CompletedTask;
		}

		// ── 월드 ──────────────────────────────────────────────────────

		// 월드 ID 를 오름차순으로 — 넘김 순서다.
		private void collectWorlds()
		{
			_worlds.Clear();
			Dictionary<int, Table_World.Row>.Enumerator e = Table_World.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				_worlds.Add(e.Current.Key);
			}

			_worlds.Sort();
		}

		// 월드를 바꾼다 — 층 칩 · 지도 · 보스 목록을 그 월드 것으로 다시 만든다.
		private void setWorld(int worldId)
		{
			_worldId = worldId;

			Table_World.Row world = Table_World.Get(worldId);
			_worldNumber.text = Loc.Format(Localization.World_Number, worldId);
			_worldName.text = (world != null) ? Loc.Get(world.Name) : string.Empty;
			_icons.SetAsync(_banner, (world != null) ? world.Icon : string.Empty, _ct).Forget();

			buildFloors();
			selectField(initialFieldId());
			buildBosses();
			refreshWorld();

			if (_mode == ModeBoss && isBossOpen() == false)
			{
				setMode(ModeField);
			}
		}

		private void refreshWorld()
		{
			FieldProgress.GetWorldProgress(_worldId, out int cleared, out int total);
			float ratio = (total > 0) ? (float)cleared / total : 0f;
			_worldFill.style.width = Length.Percent(ratio * 100f);
			_worldPercent.text = Mathf.FloorToInt(ratio * 100f).ToString() + "%";

			_worldPrev.SetEnabled(neighborWorld(-1) != 0);
			_worldNext.SetEnabled(neighborWorld(1) != 0);
			setVisible(_bossLock, isBossOpen() == false);
		}

		// 앞뒤로 넘길 열린 월드. 없으면 0.
		private int neighborWorld(int step)
		{
			int index = _worlds.IndexOf(_worldId) + step;
			if (index < 0 || index >= _worlds.Count)
			{
				return 0;
			}

			int worldId = _worlds[index];
			return (FieldProgress.IsWorldOpen(worldId) == true) ? worldId : 0;
		}

		private void onWorldPrevClicked()
		{
			int worldId = neighborWorld(-1);
			if (worldId != 0)
			{
				setWorld(worldId);
			}
		}

		private void onWorldNextClicked()
		{
			int worldId = neighborWorld(1);
			if (worldId != 0)
			{
				setWorld(worldId);
			}
		}

		// ── 필드 · 월드보스 · 길드 전환 ───────────────────────────────

		// 월드보스는 월드를 완료하고, 그 월드에 보스가 있어야 열린다.
		// 월드보스는 메인 퀘스트 해금 + 그 월드를 끝까지 깬 뒤에 열린다.
		private bool isBossOpen()
		{
			return ContentLock.IsUnlocked(UnlockContent.WorldBoss) == true && _bossCards.Count > 0 && FieldProgress.IsWorldCleared(_worldId) == true;
		}

		private void setMode(int mode)
		{
			_mode = mode;
			_modeField.EnableInClassList("world-toggle__item--on", mode == ModeField);
			_modeBoss.EnableInClassList("world-toggle__item--on", mode == ModeBoss);
			_modeMercenary.EnableInClassList("world-toggle__item--on", mode == ModeMercenary);
			_fieldView.EnableInClassList("world__view--hidden", mode != ModeField);
			_bossView.EnableInClassList("world__view--hidden", mode != ModeBoss);
			_mercenaryView.EnableInClassList("world__view--hidden", mode != ModeMercenary);
			setVisible(_banner, mode != ModeMercenary);
			_headerTitle.text = (mode == ModeMercenary) ? Loc.Get(TitleMercenary) : Loc.Get(TitleAdventure);
		}

		private void onModeFieldClicked()
		{
			if (_mode != ModeField)
			{
				setMode(ModeField);
				saveMode();
			}
		}

		private void onModeMercenaryClicked()
		{
			if (ContentLock.CheckOrNotify(UnlockContent.Mercenary) == false)
			{
				return;
			}

			if (_mode != ModeMercenary)
			{
				setMode(ModeMercenary);
				saveMode();
			}
		}

		private void onModeBossClicked(ClickEvent e)
		{
			if (_mode == ModeBoss)
			{
				return;
			}

			if (isBossOpen() == false)
			{
				string message = (_bossCards.Count == 0) ? Loc.Get(ComingSoon) : Loc.Get(BossLocked);
				if (_bossCards.Count > 0 && ContentLock.IsUnlocked(UnlockContent.WorldBoss) == false)
				{
					message = ContentLock.GetGuide(UnlockContent.WorldBoss);
				}

				UIManager.Instance.ShowTooltipAsync(message, string.Empty, (VisualElement)e.currentTarget, _ct).Forget();
				return;
			}

			_bosses.scrollOffset = Vector2.zero;
			setMode(ModeBoss);
			saveMode();
		}

		// 사용자가 고른 토글만 저장한다 — 잠긴 월드로 넘겨 필드로 돌아온 것은 저장하지 않는다.
		private void saveMode()
		{
			PlayerPrefs.SetInt(ModePrefKey, _mode);
			PlayerPrefs.Save();
		}

		// ── 용병 ──────────────────────────────────────────────────────

		// 계급 판과 다음 승급 시험. 계급은 서버만 바꾸므로 열 때 한 번 그린다.
		private void refreshMercenary()
		{
			MercenaryBook book = Account.Instance.Mercenary;
			Table_MercenaryRank.Row row = book.Row;
			_mercBadge.text = (row != null) ? row.Name : string.Empty;
			_mercRankName.text = (row != null) ? Loc.Format(Localization.Common_RankName, row.Name) : string.Empty;
			_mercRankStats.text = formatRankStats(row);

			// 공적 바 — 누적 / 다음 시험 필요. 마지막 계급이면 누적만.
			int required = book.RequiredMerit;
			float ratio = (required > 0) ? Mathf.Clamp01((float)book.Merit / required) : 1f;
			_mercMeritFill.style.width = Length.Percent(ratio * 100f);
			_mercMeritText.text = (required > 0) ? book.Merit.ToString("N0") + " / " + required.ToString("N0") : book.Merit.ToString("N0");

			Table_MercenaryRank.Row next = book.NextRow;
			setVisible(_mercTrialButton, next != null);
			if (next == null)
			{
				_mercTrialTitle.text = Loc.Get(Localization.World_TopRank);
				_mercTrialSub.text = string.Empty;
				return;
			}

			bool enough = book.HasEnoughMerit;
			_mercTrialButton.SetEnabled(enough);
			_mercTrialTitle.text = Loc.Format(Localization.World_NextTrial, next.Name);
			_mercTrialSub.text = (enough == true)
				? Loc.Format(Localization.World_TrialBonus, formatRankStats(next)) + formatTimeLimit(MercenaryRules.GetTrial(book.Rank))
				: Loc.Format(Localization.World_NeedMerit, required.ToString("N0"));
		}

		private static string formatTimeLimit(Table_MercenaryTrial.Row trial)
		{
			if (trial == null || trial.TimeLimit <= 0)
			{
				return string.Empty;
			}

			int minutes = trial.TimeLimit / 60;
			int seconds = trial.TimeLimit % 60;
			string time;
			if (seconds == 0)
			{
				time = Loc.Format(Localization.Time_Minute, minutes);
			}
			else
			{
				time = (minutes > 0) ? Loc.Format(Localization.Time_MinuteSecond, minutes, seconds) : Loc.Format(Localization.Time_Second, seconds);
			}

			return " · " + Loc.Format(Localization.World_TimeLimit, time);
		}

		// [승급 시험] — 서버에서 런을 받은 뒤 시험 전투장으로 간다. 조우·제단 판 중이면 들어가지 않는다.
		private void onTrialClicked()
		{
			if (_trialPending == true)
			{
				return;
			}

			if (FieldDirector.HasInstance == true && FieldDirector.Instance.CanLeave == false)
			{
				UIManager.Instance.ShowTooltipAsync(Loc.Get(TrialUnavailable), string.Empty, _mercTrialButton, _ct).Forget();
				return;
			}

			_trialPending = true;
			NetworkManager.Instance.RequestMercenaryTrialStart(Account.Instance.Mercenary.Rank, onTrialStarted);
		}

		private void onTrialStarted(bool success, MercenaryTrialStartResponse data, string error)
		{
			_trialPending = false;
			if (success == false || data == null)
			{
				Debug.LogWarning($"[WorldScreen] 승급 시험 입장 실패: {error}");
				if (this != null)
				{
					UIManager.Instance.ShowTooltipAsync(Loc.Get(TrialUnavailable), string.Empty, _mercTrialButton, _ct).Forget();
				}

				return;
			}

			MapNavigator.StartTrial(Account.Instance.Mercenary.Rank, data.runId);
			UIManager.Instance.CloseWindowAsync().Forget();
		}

		// 의뢰 게시판 — 칸 수만큼 행을 만들어 두고 다시 그린다. 진행·보고·교체 때마다(MercenaryChangedEvent) 부른다.
		private void refreshContracts()
		{
			MercenaryBook book = Account.Instance.Mercenary;
			IReadOnlyList<ContractSlotDto> contracts = book.Contracts;
			while (_contractRows.Count < contracts.Count)
			{
				ContractRowView row = new ContractRowView(_contractList.contentContainer, _contractRows.Count, _icons, _gradeColors);
				row.OnAction += onContractAction;
				_contractRows.Add(row);
			}

			int freeLeft = book.FreeSwapsLeft;
			int swapCost = book.SwapCost;
			bool canAccept = book.AcceptedCount < book.AcceptLimit;
			for (int i = 0; i < _contractRows.Count; i++)
			{
				_contractRows[i].Bind((i < contracts.Count) ? contracts[i] : null, freeLeft, swapCost, canAccept, _ct);
				_contractRows[i].SetInteractable(_contractPending == false);
			}

			_contractTitle.text = Loc.Format(Localization.World_ContractTitle, book.AcceptedCount, book.AcceptLimit);

			_mercToggleBadge.EnableInClassList("world-toggle__badge--on", book.HasReportable == true && ContentLock.IsUnlocked(UnlockContent.Mercenary) == true);
		}

		// 계급은 승급 시험 정산으로 바뀐다 — 계급 판도 같이 다시 그린다.
		private void onMercenaryChanged(MercenaryChangedEvent e)
		{
			refreshMercenary();
			refreshContracts();
			_panel.Refresh();
		}

		private void onContractAction(ContractRowView row, ContractRowView.ContractAction action)
		{
			if (_contractPending == true)
			{
				return;
			}

			switch (action)
			{
				case ContractRowView.ContractAction.Report:
					_pendingSlot = row.Slot;
					setContractPending(true);
					NetworkManager.Instance.RequestContractReport(row.Slot, onContractReported);
					return;

				case ContractRowView.ContractAction.Accept:
					if (Account.Instance.Mercenary.CanAccept(row.Slot) == false)
					{
						UIManager.Instance.ShowTooltipAsync(Loc.Get(AcceptFull), string.Empty, row.Button, _ct).Forget();
						return;
					}

					_pendingSlot = row.Slot;
					setContractPending(true);
					NetworkManager.Instance.RequestContractAccept(row.Slot, onContractAccepted);
					return;

				case ContractRowView.ContractAction.Abandon:
					_pendingSlot = row.Slot;
					setContractPending(true);
					NetworkManager.Instance.RequestContractAbandon(row.Slot, onContractAbandoned);
					return;

				case ContractRowView.ContractAction.Move:
					showContractRoom(row.Slot);
					return;

				case ContractRowView.ContractAction.Swap:
				{
					int cost = Account.Instance.Mercenary.SwapCost;
					if (cost > 0 && CurrencyManager.Instance.GetAmount(EDT.Currency.Dia) < cost)
					{
						UIManager.Instance.ShowTooltipAsync(Loc.Get(NotEnoughDia), string.Empty, row.Button, _ct).Forget();
						return;
					}

					_pendingSlot = row.Slot;
					setContractPending(true);
					NetworkManager.Instance.RequestContractSwap(row.Slot, onContractSwapped);
					return;
				}
			}
		}

		// [이동] — 필드 토글로 바꾸고 걸린 방의 월드 · 층을 고른 뒤 방 정보 팝업을 연다(계급 설계 5장).
		private void showContractRoom(int slotIndex)
		{
			ContractSlotDto slot = Account.Instance.Mercenary.GetSlot(slotIndex);
			Table_FieldRoom.Row room = (slot != null) ? Table_FieldRoom.Get(slot.roomId) : null;
			Table_Field.Row field = (room != null) ? Table_Field.Get(room.FieldID) : null;
			if (field == null)
			{
				return;
			}

			setMode(ModeField);
			saveMode();
			if (field.WorldID != _worldId)
			{
				setWorld(field.WorldID);
			}

			selectField(field.ID);
			showRoomAsync(room.ID).Forget();
		}

		private void onContractAccepted(bool success, ContractAcceptResponse data, string error)
		{
			applyContractResponse(success, (data != null) ? data.mercenary : null, error, "수락");	// 번역 제외
		}

		private void onContractAbandoned(bool success, ContractAbandonResponse data, string error)
		{
			applyContractResponse(success, (data != null) ? data.mercenary : null, error, "포기");	// 번역 제외
		}

		private void applyContractResponse(bool success, MercenaryDto mercenary, string error, string label)
		{
			int slot = _pendingSlot;
			if (success == false || mercenary == null)
			{
				Debug.LogWarning($"[WorldScreen] 의뢰 {label} 실패: {error}");
				setContractPending(false);
				return;
			}

			_contractPending = false;
			Account.Instance.Mercenary.ApplyServer(mercenary, slot);
		}

		// 화면이 닫힌 뒤에 와도 데이터는 반영한다 — 화면 갱신은 MercenaryChangedEvent 가 한다.
		private void onContractReported(bool success, ContractReportResponse data, string error)
		{
			int slot = _pendingSlot;
			if (success == false || data == null)
			{
				Debug.LogWarning($"[WorldScreen] 의뢰 보고 실패 — 서버 진행도가 아직 따라오지 않았을 수 있다(바닥 드랍 미정산): {error}");
				setContractPending(false);
				if (this != null && _contractRows.Count > 0)
				{
					UIManager.Instance.ShowTooltipAsync(Loc.Get(ReportPending), string.Empty, _contractList, _ct).Forget();
				}

				return;
			}

			_granted.Clear();
			RewardGranter.FromServer(data.rewards, data.equipments, _granted);
			RewardGranter.ApplyAll(_granted, false);
			_contractPending = false;
			Account.Instance.Mercenary.ApplyServer(data.mercenary, slot);
		}

		private void onContractSwapped(bool success, ContractSwapResponse data, string error)
		{
			int slot = _pendingSlot;
			if (success == false || data == null)
			{
				Debug.LogWarning($"[WorldScreen] 의뢰 교체 실패: {error}");
				setContractPending(false);
				return;
			}

			if (data.diaSpent > 0)
			{
				CurrencyManager.Instance.TrySpend(EDT.Currency.Dia, data.diaSpent);
			}

			_contractPending = false;
			Account.Instance.Mercenary.ApplyServer(data.mercenary, slot);
		}

		private void setContractPending(bool pending)
		{
			_contractPending = pending;
			if (this == null)
			{
				return;
			}

			for (int i = 0; i < _contractRows.Count; i++)
			{
				_contractRows[i].SetInteractable(pending == false);
			}
		}

		// 계급 행의 옵션 2개를 스탯 표시 형식(StatDetail.DisplayFormat)으로 잇는다.
		private static string formatRankStats(Table_MercenaryRank.Row row)
		{
			if (row == null)
			{
				return string.Empty;
			}

			return formatRankOption(row.Opt1_ID, row.Opt1_Val) + " · " + formatRankOption(row.Opt2_ID, row.Opt2_Val);
		}

		private static string formatRankOption(EDT.Option option, float value)
		{
			StatDetail detail;
			if (StatOptionText.TryGetStatDetail(option, out detail) == false)
			{
				return string.Empty;
			}

			return StatOptionText.FormatStat(detail, value, true);
		}

		// ── 층 선택 ───────────────────────────────────────────────────

		// 처음 고를 층 — 지금 층, 아니면 열린 층 중 가장 앞선 층
		private int initialFieldId()
		{
			int current = FieldProgress.GetCurrentFieldId();
			int last = (_fields.Count > 0) ? _fields[0].ID : 0;
			for (int i = 0; i < _fields.Count; i++)
			{
				if (_fields[i].ID == current)
				{
					return current;
				}

				if (FieldProgress.IsOpen(_fields[i]) == true)
				{
					last = _fields[i].ID;
				}
			}

			return last;
		}

		private void buildFloors()
		{
			_floors.Clear();
			_floorChips.Clear();
			_floors.scrollOffset = Vector2.zero;
			FieldProgress.CollectFields(_worldId, _fields);
			for (int i = 0; i < _fields.Count; i++)
			{
				FloorChip chip = new FloorChip();
				chip.root = new Button();
				chip.root.AddToClassList("world-floor");
				chip.root.userData = i;
				chip.root.RegisterCallback<ClickEvent>(onFloorClicked);
				addLabel(chip.root, "world-floor__order", Loc.Format(Localization.Common_Floor, _fields[i].Order));
				VisualElement info = addElement(chip.root, "world-floor__info");
				chip.name = addLabel(info, "world-floor__name", string.Empty);
				chip.state = addLabel(info, "world-floor__state", string.Empty);
				_floors.Add(chip.root);
				_floorChips.Add(chip);
			}
		}

		// 열린 층은 지역 이름 + 상태(완주 ✓ 또는 진행 %), 열리지 않은 층은 번호만 흐리게
		private void refreshFloors()
		{
			for (int i = 0; i < _fields.Count; i++)
			{
				Table_Field.Row field = _fields[i];
				FloorChip chip = _floorChips[i];
				bool open = FieldProgress.IsOpen(field);
				chip.root.SetEnabled(open);
				chip.root.EnableInClassList("world-floor--selected", field.ID == _fieldId);
				chip.name.text = (open == true) ? Loc.Get(field.Name) : string.Empty;

				FieldProgress.GetFloorProgress(field.ID, out int cleared, out int total);
				bool done = total > 0 && cleared >= total;
				chip.state.text = (open == false) ? string.Empty : (done == true ? "✓" : Mathf.FloorToInt(total > 0 ? 100f * cleared / total : 0f).ToString() + "%");
				chip.state.EnableInClassList("world-floor__state--done", done);
			}
		}

		private void selectField(int fieldId)
		{
			_fieldId = fieldId;
			_panel.SetField(fieldId);
			refreshFloors();
		}

		private void onFloorClicked(ClickEvent e)
		{
			VisualElement target = e.currentTarget as VisualElement;
			int index = (int)target.userData;
			Table_Field.Row field = _fields[index];
			if (field.ID == _fieldId || FieldProgress.IsOpen(field) == false)
			{
				return;
			}

			selectField(field.ID);
		}

		// 격자는 전체 지도와 같은 칸 크기로 만들고, 남은 자리에 꼭 맞게 배율을 건다 — 층마다 격자 크기가 달라도 같은 자리에 들어간다.
		private void onGridGeometryChanged(GeometryChangedEvent e)
		{
			Rect area = _gridArea.contentRect;
			Rect grid = _grid.layout;
			Vector2 areaSize = new Vector2(area.width, area.height);
			Vector2 gridSize = new Vector2(grid.width, grid.height);
			if (gridSize.x <= 0f || gridSize.y <= 0f || areaSize.x <= 0f || areaSize.y <= 0f)
			{
				return;
			}

			if ((areaSize - _gridLayout).sqrMagnitude < 0.25f && (gridSize - _gridSize).sqrMagnitude < 0.25f)
			{
				return;
			}

			_gridLayout = areaSize;
			_gridSize = gridSize;
			float scale = Mathf.Min(areaSize.x / gridSize.x, areaSize.y / gridSize.y);
			_grid.style.left = (areaSize.x - gridSize.x) * 0.5f;
			_grid.style.top = (areaSize.y - gridSize.y) * 0.5f;
			_grid.style.scale = new Scale(new Vector3(scale, scale, 1f));
		}

		// ── 제단 도크 ─────────────────────────────────────────────────

		// 모든 월드의 제단을 ID 순으로 — 제단은 초반부터 후반까지 쓰므로 고른 월드에 묶지 않는다.
		private void buildAltars()
		{
			_altars.Clear();
			_altarCards.Clear();

			Dictionary<int, Table_FieldAltar.Row>.Enumerator e = Table_FieldAltar.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				AltarCard card = new AltarCard();
				card.altar = e.Current.Value;
				_altarCards.Add(card);
			}

			_altarCards.Sort(compareAltar);

			for (int i = 0; i < _altarCards.Count; i++)
			{
				AltarCard card = _altarCards[i];
				card.root = new VisualElement();
				card.root.AddToClassList("world-altar");
				card.root.AddToClassList("sfx-click");
				card.root.userData = card;
				card.root.RegisterCallback<ClickEvent>(onAltarClicked);
				_altars.Add(card.root);

				card.icon = addElement(card.root, "world-altar__icon");
				card.mark = addLabel(card.root, "world-altar__mark", "?");

				VisualElement info = addElement(card.root, "world-altar__info");
				card.name = addLabel(info, "world-altar__name", string.Empty);
				card.bottom = addElement(info, "world-altar__bottom");
				card.stage = addLabel(card.bottom, "world-altar__stage", string.Empty);
				VisualElement sealIcon = addElement(card.bottom, "world-altar__seal-icon");
				card.sealText = addLabel(card.bottom, "world-altar__seal-text", string.Empty);

				Table_Currency.Row seal = Table_Currency.Get(card.altar.ActivateCurrency);
				string address = (seal != null) ? seal.Icon : string.Empty;
				_icons.SetAsync(card.icon, address, _ct).Forget();
				_icons.SetAsync(sealIcon, address, _ct).Forget();
			}
		}

		private void refreshAltars()
		{
			int currentRoom = FieldDirector.HasInstance == true ? FieldDirector.Instance.CurrentRoomId : 0;
			for (int i = 0; i < _altarCards.Count; i++)
			{
				AltarCard card = _altarCards[i];
				Table_FieldAltar.Row altar = card.altar;
				bool found = FieldProgress.IsAltarDiscovered(altar.ID);

				card.root.EnableInClassList("world-altar--hidden", found == false);
				card.root.EnableInClassList("world-altar--here", found == true && altar.RoomID == currentRoom);
				setVisible(card.icon, found);
				setVisible(card.mark, found == false);
				setVisible(card.bottom, found);
				if (found == false)
				{
					card.name.text = Loc.Get(Localization.World_AltarUnknown);
					continue;
				}

				int seals = CurrencyManager.Instance.GetAmount(altar.ActivateCurrency);
				card.name.text = Loc.Get(altar.Name);
				card.stage.text = Loc.Format(Localization.Common_Stage, FieldProgress.GetAltarOpenStage(altar.ID));
				card.sealText.text = "x" + seals.ToString("N0");
				card.sealText.EnableInClassList("world-altar__seal-text--empty", seals <= 0);
			}
		}

		private static int compareAltar(AltarCard a, AltarCard b)
		{
			return a.altar.ID.CompareTo(b.altar.ID);
		}

		private void onAltarClicked(ClickEvent e)
		{
			VisualElement target = e.currentTarget as VisualElement;
			AltarCard card = (target != null) ? target.userData as AltarCard : null;
			if (card == null || FieldProgress.IsAltarDiscovered(card.altar.ID) == false)
			{
				return;
			}

			moveTo(card.altar.RoomID);
		}

		// ── 월드보스 ──────────────────────────────────────────────────

		// 고른 월드의 보스를 Order 순으로 초상화 칸을 만들고 첫 보스를 고른다.
		private void buildBosses()
		{
			_bosses.Clear();
			_bossCards.Clear();
			_bosses.scrollOffset = Vector2.zero;

			Dictionary<int, Table_WorldBoss.Row>.Enumerator e = Table_WorldBoss.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				if (e.Current.Value.WorldID != _worldId)
				{
					continue;
				}

				BossCard card = new BossCard();
				card.boss = e.Current.Value;
				_bossCards.Add(card);
			}

			_bossCards.Sort(compareBoss);

			for (int i = 0; i < _bossCards.Count; i++)
			{
				BossCard card = _bossCards[i];
				card.root = new VisualElement();
				card.root.AddToClassList("boss-card");
				card.root.AddToClassList("sfx-click");
				card.root.userData = card;
				card.root.RegisterCallback<ClickEvent>(onBossClicked);
				_bosses.Add(card.root);

				VisualElement portrait = addElement(card.root, "boss-card__portrait");
				addLabel(card.root, "boss-card__name", Loc.Get(card.boss.Name));
				_icons.SetAsync(portrait, card.boss.Portrait, _ct).Forget();
			}

			selectBoss((_bossCards.Count > 0) ? _bossCards[0].boss.ID : 0);
		}

		private void selectBoss(int bossId)
		{
			_bossId = bossId;
			for (int i = 0; i < _bossCards.Count; i++)
			{
				_bossCards[i].root.EnableInClassList("boss-card--selected", _bossCards[i].boss.ID == bossId);
			}

			Table_WorldBoss.Row boss = Table_WorldBoss.Get(bossId);
			if (boss == null)
			{
				return;
			}

			_bossName.text = Loc.Get(boss.Name);
			_bossPower.text = boss.RecommendedPower.ToString("N0");
			_bossDesc.text = Loc.Get(boss.Desc);
			_bossPattern.text = Loc.Get(boss.Pattern);
			_bossTip.text = Loc.Get(boss.Tip);
			_icons.SetAsync(_bossPortrait, boss.Portrait, _ct).Forget();

			// 일반 = 확정 보상, 고유 = 대량 · 완제품 확률 보상, 첫 처치 = 1회 보상 (설계 6.4)
			_rewardNormal.text = buildRewardText(boss.FixedRewardGroupID, 0);
			_rewardUnique.text = buildRewardText(boss.BulkRewardGroupID, boss.ProductRewardGroupID);
			_rewardFirst.text = (FieldProgress.IsWorldBossFirstKilled(bossId) == true) ? Loc.Get(Localization.Common_Claimed) : buildRewardText(boss.FirstKillRewardGroupID, 0);
			refreshBossFree();
		}

		// 보상 칸 글 — 그룹의 구성품을 "이름 ×수량" 줄로 늘어놓는다. 비었으면 "없음".
		private string buildRewardText(int groupId, int extraGroupId)
		{
			_rewardBuffer.Clear();
			RewardPreview.Build(groupId, _rewardBuffer);
			RewardPreview.Build(extraGroupId, _rewardBuffer);

			_rewardText.Clear();
			for (int i = 0; i < _rewardBuffer.Count; i++)
			{
				if (_rewardText.Length > 0)
				{
					_rewardText.Append('\n');
				}

				_rewardText.Append(getRewardName(_rewardBuffer[i])).Append(" ×").Append(_rewardBuffer[i].count);
			}

			return (_rewardText.Length > 0) ? _rewardText.ToString() : Loc.Get(Localization.Common_None);
		}

		private static string getRewardName(RewardPreviewItem item)
		{
			if (item.type == RewardType.Currency)
			{
				Table_Currency.Row currency = Table_Currency.Get(item.currency);
				return (currency != null) ? Loc.Get(currency.Name) : string.Empty;
			}

			Table_Item.Row row = Table_Item.Get(item.itemId);
			return (row != null) ? Loc.Get(row.Name) : string.Empty;
		}

		// 오늘 무료 입장 — 하루 1회, 소환석 1개 몫 (설계 6.1).
		private void refreshBossFree()
		{
			bool free = _bossId > 0 && FieldProgress.IsWorldBossFree(_bossId) == true;
			_bossFree.text = (free == true) ? Loc.Get(Localization.World_BossFreeLeft) : Loc.Get(Localization.World_BossFreeUsed);
			_bossFree.EnableInClassList("boss-stone__sub--free", free);
		}

		// 소환석 보유 수 — 바뀔 때만 쓴다. 0 이면 붉게.
		private void refreshStone()
		{
			int count = CurrencyManager.Instance.GetAmount(EDT.Currency.WorldBossStone);
			if (count == _stoneShown)
			{
				return;
			}

			_stoneShown = count;
			_stoneCount.text = Loc.Format(Localization.Common_OwnedCount, count.ToString("N0"));
			_stoneCount.EnableInClassList("boss-stone__count--empty", count <= 0);
		}

		private static int compareBoss(BossCard a, BossCard b)
		{
			return a.boss.Order.CompareTo(b.boss.Order);
		}

		private void onBossClicked(ClickEvent e)
		{
			VisualElement target = e.currentTarget as VisualElement;
			BossCard card = (target != null) ? target.userData as BossCard : null;
			if (card == null || card.boss.ID == _bossId)
			{
				return;
			}

			selectBoss(card.boss.ID);
		}

		// [도전] — 배수를 고르고 판을 받은 뒤 아레나로 간다. 조우 · 제단 판 중이면 들어가지 않는다.
		private void onBossChallengeClicked()
		{
			if (_bossPending == true || _bossId <= 0)
			{
				return;
			}

			if (FieldDirector.HasInstance == true && FieldDirector.Instance.CanLeave == false)
			{
				UIManager.Instance.ShowTooltipAsync(Loc.Get(BossUnavailable), string.Empty, _bossChallenge, _ct).Forget();
				return;
			}

			challengeBossAsync(_bossId).Forget();
		}

		private async UniTaskVoid challengeBossAsync(int bossId)
		{
			_bossPending = true;
			WorldBossRunDto run = await WorldBossEntry.ChooseAndStartAsync(bossId, _ct);
			_bossPending = false;
			if (run == null || _ct.IsCancellationRequested == true)
			{
				if (this != null && _bossId == bossId)
				{
					refreshBossFree();
				}

				return;
			}

			MapNavigator.StartWorldBoss(bossId, run.multiplier, run.runId);
			UIManager.Instance.CloseWindowAsync().Forget();
		}

		// ── 이동 ──────────────────────────────────────────────────────

		// 방 칸 → 방 정보 팝업. 이동은 팝업의 [이동]이 한다(월드진행 설계 8.4).
		private void onRoomClicked(int roomId)
		{
			showRoomAsync(roomId).Forget();
		}

		// 팝업이 떠 있는 동안 그 칸을 선택 표시하고, [이동]으로 닫히면 그 방으로 간다.
		private async UniTask showRoomAsync(int roomId)
		{
			_panel.SelectedRoomId = roomId;
			int target = await UIManager.Instance.ShowPopupAsync<RoomInfoPopup, int, int>(UIPopupId.RoomInfo, roomId, _ct);
			if (this == null)
			{
				return;
			}

			_panel.SelectedRoomId = 0;
			if (target != 0)
			{
				moveTo(target);
			}
		}

		// 지금 층이면 순간이동, 아니면 그 층 씬을 다시 띄워 그 방에서 시작한다. 갈 수 없으면 반응하지 않는다.
		private void moveTo(int roomId)
		{
			Table_FieldRoom.Row room = Table_FieldRoom.Get(roomId);
			if (FieldMapPanel.IsEnterable(room) == false)
			{
				return;
			}

			if (FieldDirector.HasInstance == true)
			{
				FieldDirector director = FieldDirector.Instance;
				if (director.CurrentFieldId == room.FieldID)
				{
					if (director.CanTeleport(roomId) == false)
					{
						return;
					}

					director.TeleportTo(roomId);
					UIManager.Instance.CloseWindowAsync().Forget();
					return;
				}

				if (director.CanLeave == false)
				{
					return;
				}
			}

			MapNavigator.EnterField(room.FieldID, roomId);
			UIManager.Instance.CloseWindowAsync().Forget();
		}

		// ── 이벤트 · 도우미 ───────────────────────────────────────────

		private void onProgressChanged(FieldProgressChangedEvent e)
		{
			_panel.Refresh();
			refreshFloors();
			refreshAltars();
			refreshWorld();
		}

		private void onResourceChanged(ResourceChangeEvent e)
		{
			if (e.CurrencyType == EDT.Currency.WorldBossStone)
			{
				refreshStone();
				return;
			}

			for (int i = 0; i < _altarCards.Count; i++)
			{
				if (_altarCards[i].altar.ActivateCurrency == e.CurrencyType)
				{
					refreshAltars();
					return;
				}
			}
		}

		private static void setVisible(VisualElement element, bool visible)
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

		private static Label addLabel(VisualElement parent, string className, string text)
		{
			Label label = new Label(text);
			label.AddToClassList(className);
			label.pickingMode = PickingMode.Ignore;
			parent.Add(label);
			return label;
		}
	}
}
