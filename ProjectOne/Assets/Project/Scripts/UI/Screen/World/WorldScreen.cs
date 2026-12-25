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
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.Localizing;
using ProjectOne.Utils;

namespace ProjectOne.UI
{
	// 모험 탭 (UIPrefab_WorldScreen, 월드진행 설계 8.2). 레이아웃은 UIToolkit/Screens/World/WorldScreen.uxml.
	//
	// 네비게이션 바의 모험 탭 · 필드의 지도 버튼이 연다.
	//   위    : 월드 줄(◀ 월드 ▶ · 진행도). 월드를 넘기면 아래 내용이 그 월드 것으로 바뀐다.
	//   지도  : 월드 전체를 한 장으로 보인다(WorldMapView). 방을 누르면 아래 판에 정보가 나오고 [이동]으로 간다.
	//   균열  : 포탈 화면(균열 설계 2.2) — 지도의 월드보스를 누르면 바뀐다. 보스의 큰 그림 · 옵션 기록 · 설명 · 옵션 · 보상 · 소환석 · [열기].
	//           월드를 완료(마지막 지역 보스 처치)해야 열린다. 고른 옵션 · 소환석 사용은 기기에 저장해 다음에 그대로 보인다.
	//           HUD 메뉴 [균열] · 마지막 지역 출구는 OpenRiftAsync 로 이 화면을 균열 쪽으로 연다.
	// 이동: 지금 지역의 방이면 순간이동, 다른 지역이면 그 지역 씬을 다시 로드해 그 방에서 시작한다(설계 7.4).
	// 수호자 조우 중에는 이동하지 않는다.
	public sealed class WorldScreen : ToolkitScreen
	{
		private const Localization BossLocked = Localization.World_BossLocked;
		private const Localization BossUnavailable = Localization.Rift_Unavailable;
		private const string RiftWorldPrefKey = "Rift.World";		// 마지막으로 연 균열 월드
		private const string RiftOptionsPrefKey = "Rift.Options";	// 켠 옵션 ID 를 쉼표로 이은 것
		private const string RiftStonePrefKey = "Rift.UseStone";	// 소환석 사용 (1 = 켬)

		private sealed class OptionChip
		{
			public Table_RiftOption.Row option;
			public VisualElement root;
		}

		[SerializeField] private CharacterPreview _characterPreview;	// 같은 오브젝트 — 지도의 현재 위치에 세울 내 캐릭터를 찍는다
		[SerializeField] private EDT.Currency[] _headerCurrencies = { EDT.Currency.Gold, EDT.Currency.Dia };	// 제목 줄 재화 캡슐(최대 3)

		private readonly ToolkitIconLoader _icons = new ToolkitIconLoader();
		private readonly List<int> _worlds = new List<int>();
		private readonly List<OptionChip> _optionChips = new List<OptionChip>();
		private readonly List<int> _selectedOptions = new List<int>();

		private HeaderCurrencyBar _currencyBar;
		private WorldMapView _map;
		private CancellationToken _ct;

		private Button _worldPrev;
		private Button _worldNext;
		private Label _worldNumber;
		private Label _worldName;
		private VisualElement _worldFill;
		private Label _worldPercent;

		private bool _bossPending;
		private VisualElement _mapView;
		private VisualElement _bossView;
		private Button _riftBack;

		private VisualElement _bossPortrait;
		private Label _bossRecord;
		private Label _bossName;
		private Label _bossPower;
		private Label _bossDesc;
		private Label _bossPattern;
		private VisualElement _riftOptions;
		private Label _riftBonus;
		private Label _stoneCount;
		private int _stoneShown = -1;
		private Label _bossFree;
		private Button _stoneUse;
		private bool _useStone;
		private Label _rewardDaily;
		private Label _rewardRepeat;
		private Label _rewardFirst;
		private Button _bossChallenge;
		private readonly List<RewardPreviewItem> _rewardBuffer = new List<RewardPreviewItem>(4);
		private readonly System.Text.StringBuilder _rewardText = new System.Text.StringBuilder(64);

		private int _worldId;
		private int _bossId;
		private bool _riftShown;

		protected override void OnBind(VisualElement root)
		{
			_ct = this.GetCancellationTokenOnDestroy();

			_worldPrev = root.Q<Button>("world-prev");
			_worldNext = root.Q<Button>("world-next");
			_worldNumber = root.Q<Label>("world-number");
			_worldName = root.Q<Label>("world-name");
			_worldFill = root.Q("world-fill");
			_worldPercent = root.Q<Label>("world-percent");
			_worldPrev.clicked += onWorldPrevClicked;
			_worldNext.clicked += onWorldNextClicked;

			_mapView = root.Q("map-view");
			_bossView = root.Q("boss-view");
			_riftBack = root.Q<Button>("rift-back");
			_riftBack.clicked += onRiftBackClicked;

			_bossPortrait = root.Q("boss-portrait");
			_bossRecord = root.Q<Label>("boss-record");
			_bossName = root.Q<Label>("boss-name");
			_bossPower = root.Q<Label>("boss-power");
			_bossDesc = root.Q<Label>("boss-desc");
			_bossPattern = root.Q<Label>("boss-pattern");
			_riftOptions = root.Q("rift-options");
			_riftBonus = root.Q<Label>("rift-bonus");
			_stoneCount = root.Q<Label>("boss-stone-count");
			Table_Currency.Row stone = Table_Currency.Get(EDT.Currency.WorldBossStone);
			root.Q<Label>("boss-stone-name").text = (stone != null) ? Loc.Get(stone.Name) : string.Empty;
			_icons.SetAsync(root.Q("boss-stone-icon"), (stone != null) ? stone.Icon : string.Empty, _ct).Forget();
			_bossFree = root.Q<Label>("boss-free");
			_stoneUse = root.Q<Button>("boss-stone-use");
			_stoneUse.clicked += onStoneUseClicked;
			_rewardDaily = root.Q<Label>("boss-reward-daily");
			_rewardRepeat = root.Q<Label>("boss-reward-repeat");
			_rewardFirst = root.Q<Label>("boss-reward-first");
			_bossChallenge = root.Q<Button>("boss-challenge");
			_bossChallenge.clicked += onBossChallengeClicked;

			_map = new WorldMapView(root, _icons, _ct);
			_map.OnMoveClicked += moveTo;
			_map.OnBossClicked += onMapBossClicked;
			_characterPreview.OnTextureReady += _map.SetHeroTexture;

			_currencyBar = new HeaderCurrencyBar(root.Q("header-currencies"), _headerCurrencies, _icons, _ct);

			EventManager.Instance.Subscribe<FieldProgressChangedEvent>(onProgressChanged);
			EventManager.Instance.Subscribe<ResourceChangeEvent>(onResourceChanged);
		}

		protected override void OnDestroy()
		{
			if (IsBound == true)
			{
				EventManager.Instance.Unsubscribe<FieldProgressChangedEvent>(onProgressChanged);
				EventManager.Instance.Unsubscribe<ResourceChangeEvent>(onResourceChanged);
				_worldPrev.clicked -= onWorldPrevClicked;
				_worldNext.clicked -= onWorldNextClicked;
				_riftBack.clicked -= onRiftBackClicked;
				_bossChallenge.clicked -= onBossChallengeClicked;
				_stoneUse.clicked -= onStoneUseClicked;
				_characterPreview.OnTextureReady -= _map.SetHeroTexture;
				_map.OnMoveClicked -= moveTo;
				_map.OnBossClicked -= onMapBossClicked;
				_map.Dispose();
				_currencyBar.Dispose();
			}

			_icons.ReleaseAll();
			base.OnDestroy();
		}

		// 결과창 [포탈 화면] — 사냥터로 돌아간 뒤 열 월드. 0 이면 없음.
		private static int _pendingRiftWorld;

		// 다음에 사냥터에 들어가면 포탈 화면을 연다(WorldState 접속 팝업 다음).
		public static void SetPendingRift(int worldId)
		{
			_pendingRiftWorld = worldId;
		}

		public static async UniTask TryOpenPendingRiftAsync()
		{
			if (_pendingRiftWorld <= 0)
			{
				return;
			}

			int worldId = _pendingRiftWorld;
			_pendingRiftWorld = 0;
			await OpenRiftAsync(worldId, CancellationToken.None);
		}

		// 모험 탭을 균열 쪽으로 연다 — HUD 메뉴 [균열](worldId 0 = 마지막으로 연 월드) · 마지막 지역 출구(그 월드).
		public static async UniTask OpenRiftAsync(int worldId, CancellationToken ct)
		{
			WorldScreen screen = await UIManager.Instance.OpenTabAsync(UIScreenId.World, ct) as WorldScreen;
			if (screen != null)
			{
				screen.showRift(worldId);
			}
		}

		public override UniTask OnOpenAsync(CancellationToken ct)
		{
			loadRiftPrefs();
			collectWorlds();

			setWorld(FieldProgress.GetCurrentWorldId());
			setRiftShown(false);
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

		// 월드를 바꾼다 — 지도 · 보스를 그 월드 것으로 다시 만든다.
		private void setWorld(int worldId)
		{
			_worldId = worldId;

			Table_World.Row world = Table_World.Get(worldId);
			_worldNumber.text = Loc.Format(Localization.World_Number, worldId);
			_worldName.text = (world != null) ? Loc.Get(world.Name) : string.Empty;

			buildBosses();
			_map.SetWorld(worldId, Table_WorldBoss.Get(_bossId));
			refreshWorld();

			if (_riftShown == true && isBossOpen() == false)
			{
				setRiftShown(false);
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

		// ── 지도 · 균열 전환 ───────────────────────────────

		// 균열은 월드를 완료하고, 그 월드에 월드보스가 있어야 열린다.
		private bool isBossOpen()
		{
			return _bossId > 0 && FieldProgress.IsWorldCleared(_worldId) == true;
		}

		// 균열 쪽으로 바꾼다 — 열 수 있는 월드가 없으면 그대로 둔다.
		private void showRift(int worldId)
		{
			if (worldId <= 0)
			{
				worldId = PlayerPrefs.GetInt(RiftWorldPrefKey, 0);
			}

			if (FieldProgress.IsWorldCleared(worldId) == false)
			{
				worldId = lastClearedWorld();
			}

			if (worldId <= 0)
			{
				return;
			}

			if (worldId != _worldId)
			{
				setWorld(worldId);
			}

			if (isBossOpen() == true)
			{
				setRiftShown(true);
			}
		}

		// 완료한 월드 중 가장 뒤. 없으면 0.
		private int lastClearedWorld()
		{
			for (int i = _worlds.Count - 1; i >= 0; i--)
			{
				if (FieldProgress.IsWorldCleared(_worlds[i]) == true)
				{
					return _worlds[i];
				}
			}

			return 0;
		}

		private void setRiftShown(bool shown)
		{
			_riftShown = shown;
			_mapView.EnableInClassList("world__view--hidden", shown);
			_bossView.EnableInClassList("world__view--hidden", shown == false);
		}

		private void onRiftBackClicked()
		{
			setRiftShown(false);
		}

		// 뒤로가기 — 균열을 보고 있으면 지도로 돌아간다.
		public override bool OnBackPressed()
		{
			if (_riftShown == true)
			{
				setRiftShown(false);
				return true;
			}

			return base.OnBackPressed();
		}

		// 지도의 월드보스 — 월드를 완료했으면 균열 포탈로, 아니면 여는 조건을 알린다.
		private void onMapBossClicked()
		{
			if (isBossOpen() == false)
			{
				UIManager.Instance.ShowTooltipAsync(Loc.Get(BossLocked), string.Empty, Root.Q("map-boss"), _ct).Forget();
				return;
			}

			setRiftShown(true);
		}

		// ── 월드보스 ──────────────────────────────────────────────────

		// 고른 월드의 월드보스(Order 가 가장 앞선 것)와 그 월드에 허용된 옵션 칸을 만든다.
		private void buildBosses()
		{
			Table_WorldBoss.Row found = null;
			Dictionary<int, Table_WorldBoss.Row>.Enumerator e = Table_WorldBoss.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_WorldBoss.Row row = e.Current.Value;
				if (row.WorldID == _worldId && (found == null || row.Order < found.Order))
				{
					found = row;
				}
			}

			_bossId = (found != null) ? found.ID : 0;
			buildOptions(found);
			if (found == null)
			{
				return;
			}

			_bossName.text = Loc.Get(found.Name);
			_bossPower.text = found.RecommendedPower.ToString("N0");
			_bossDesc.text = Loc.Get(found.Desc);
			_bossPattern.text = Loc.Get(found.Pattern);
			_icons.SetAsync(_bossPortrait, found.Portrait, _ct).Forget();

			// 하루 첫 처치 = 확정 + 대량 확률 + 완제품(한 줄로 줄인다), 그 뒤 = 반복 그룹, 첫 처치 = 1회 (균열 설계 7.3)
			_rewardDaily.text = buildRewardText(found.FixedRewardGroupID, found.BulkRewardGroupID);
			if (found.ProductRewardGroupID > 0)
			{
				_rewardDaily.text += "\n" + Loc.Get(Localization.Rift_ProductChance);
			}

			_rewardRepeat.text = buildRewardText(found.RepeatRewardGroupID, 0);
			_rewardFirst.text = (FieldProgress.IsWorldBossFirstKilled(found.ID) == true) ? Loc.Get(Localization.Common_Claimed) : buildRewardText(found.FirstKillRewardGroupID, 0);
			refreshRecord();
			refreshBossFree();
		}

		// 옵션 기록 — 옵션을 가장 많이 켜고 깬 판(같으면 빠른 판).
		private void refreshRecord()
		{
			if (FieldProgress.GetWorldBossRecord(_bossId, out int options, out long ms) == false)
			{
				_bossRecord.text = Loc.Get(Localization.Rift_NoRecord);
				return;
			}

			_bossRecord.text = Loc.Format(Localization.Rift_Record, options, NumberFormat.ToClock((int)(ms / 1000)));
		}

		// ── 균열 옵션 ─────────────────────────────────────────────────

		// 공통 옵션 + 그 월드 고유 옵션을 ID 순으로. 켜 둔 옵션은 다른 월드에서 고른 것도 그대로 기억한다.
		private void buildOptions(Table_WorldBoss.Row boss)
		{
			_riftOptions.Clear();
			_optionChips.Clear();
			if (boss != null)
			{
				Dictionary<int, Table_RiftOption.Row>.Enumerator e = Table_RiftOption.All().GetEnumerator();
				while (e.MoveNext() == true)
				{
					if (WorldBossRules.IsOptionAllowed(boss, e.Current.Value) == true)
					{
						OptionChip chip = new OptionChip();
						chip.option = e.Current.Value;
						_optionChips.Add(chip);
					}
				}
			}

			_optionChips.Sort(compareOption);
			for (int i = 0; i < _optionChips.Count; i++)
			{
				OptionChip chip = _optionChips[i];
				chip.root = new VisualElement();
				chip.root.AddToClassList("rift-option");
				chip.root.AddToClassList("sfx-click");
				chip.root.EnableInClassList("rift-option--unique", chip.option.WorldID > 0);
				chip.root.userData = chip;
				chip.root.RegisterCallback<ClickEvent>(onOptionClicked);
				_riftOptions.Add(chip.root);

				VisualElement face = addElement(chip.root, "rift-option__face");
				VisualElement icon = addElement(face, "rift-option__icon");
				VisualElement text = addElement(face, "rift-option__text");
				addLabel(text, "rift-option__name", Loc.Get(chip.option.Name));
				addLabel(text, "rift-option__bonus", "+" + (chip.option.RewardPermille / 10).ToString() + "%");
				_icons.SetAsync(icon, chip.option.Icon, _ct).Forget();
			}

			refreshOptions();
		}

		private static int compareOption(OptionChip a, OptionChip b)
		{
			return a.option.ID.CompareTo(b.option.ID);
		}

		// 칸 켜짐 표시와 합계(보상 증가 · 제한 시간).
		private void refreshOptions()
		{
			for (int i = 0; i < _optionChips.Count; i++)
			{
				_optionChips[i].root.EnableInClassList("rift-option--on", _selectedOptions.Contains(_optionChips[i].option.ID));
			}

			int[] options = collectOptions();
			int bonus = (WorldBossRules.GetBonusPermille(options) - WorldBossRules.PermilleBase) / 10;
			int timeLimit = WorldBossRules.GetTimeLimit(Table_WorldBoss.Get(_bossId), options);
			_riftBonus.text = Loc.Format(Localization.Rift_OptionBonus, bonus, NumberFormat.ToClock(timeLimit));
		}

		// 켜면 효과 설명을 잠깐 보인다.
		private void onOptionClicked(ClickEvent e)
		{
			VisualElement target = e.currentTarget as VisualElement;
			OptionChip chip = (target != null) ? target.userData as OptionChip : null;
			if (chip == null)
			{
				return;
			}

			if (_selectedOptions.Remove(chip.option.ID) == false)
			{
				_selectedOptions.Add(chip.option.ID);
				UIManager.Instance.ShowTooltipAsync(Loc.Get(chip.option.Name), Loc.Get(chip.option.Desc), target, _ct).Forget();
			}

			saveRiftPrefs();
			refreshOptions();
		}

		// 이 월드에서 켠 옵션 — 다른 월드 고유 옵션은 빼고 보낸다.
		private int[] collectOptions()
		{
			int count = 0;
			for (int i = 0; i < _optionChips.Count; i++)
			{
				if (_selectedOptions.Contains(_optionChips[i].option.ID) == true)
				{
					count++;
				}
			}

			int[] options = new int[count];
			int index = 0;
			for (int i = 0; i < _optionChips.Count; i++)
			{
				if (_selectedOptions.Contains(_optionChips[i].option.ID) == true)
				{
					options[index] = _optionChips[i].option.ID;
					index++;
				}
			}

			return options;
		}

		private void loadRiftPrefs()
		{
			_selectedOptions.Clear();
			string[] parts = PlayerPrefs.GetString(RiftOptionsPrefKey, string.Empty).Split(',');
			for (int i = 0; i < parts.Length; i++)
			{
				if (int.TryParse(parts[i], out int id) == true && Table_RiftOption.Get(id) != null && _selectedOptions.Contains(id) == false)
				{
					_selectedOptions.Add(id);
				}
			}

			_useStone = PlayerPrefs.GetInt(RiftStonePrefKey, 0) == 1;
		}

		private void saveRiftPrefs()
		{
			PlayerPrefs.SetString(RiftOptionsPrefKey, string.Join(",", _selectedOptions));
			PlayerPrefs.SetInt(RiftStonePrefKey, (_useStone == true) ? 1 : 0);
			PlayerPrefs.Save();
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

		// ── 소환석 ────────────────────────────────────────────────────

		// 오늘 첫 처치 보상 — 보스마다 하루 1회 (균열 설계 7.3).
		private void refreshBossFree()
		{
			bool daily = _bossId > 0 && FieldProgress.IsWorldBossDailyAvailable(_bossId) == true;
			_bossFree.text = (daily == true) ? Loc.Get(Localization.World_BossFreeLeft) : Loc.Get(Localization.World_BossFreeUsed);
			_bossFree.EnableInClassList("boss-stone__sub--free", daily);
			refreshStoneUse();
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
			refreshStoneUse();
		}

		private bool canUseStone()
		{
			return WorldBossEntry.CanUseStone(_bossId);
		}

		private void refreshStoneUse()
		{
			bool usable = canUseStone();
			_stoneUse.EnableInClassList("boss-stone__use--on", usable == true && _useStone == true);
			_stoneUse.EnableInClassList("boss-stone__use--disabled", usable == false);
		}

		private void onStoneUseClicked()
		{
			if (canUseStone() == false)
			{
				bool daily = _bossId > 0 && FieldProgress.IsWorldBossDailyAvailable(_bossId) == true;
				Localization message = (daily == true) ? Localization.Rift_StoneDailyLeft : Localization.Rift_StoneEmpty;
				UIManager.Instance.ShowTooltipAsync(Loc.Get(message), string.Empty, _stoneUse, _ct).Forget();
				return;
			}

			_useStone = !_useStone;
			saveRiftPrefs();
			refreshStoneUse();
		}

		// [열기] — 켠 옵션 · 소환석으로 판을 받고 아레나로 간다. 조우 중이면 들어가지 않는다.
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

			PlayerPrefs.SetInt(RiftWorldPrefKey, _worldId);
			PlayerPrefs.Save();
			challengeBossAsync(_bossId, collectOptions(), _useStone == true && canUseStone() == true).Forget();
		}

		private async UniTaskVoid challengeBossAsync(int bossId, int[] options, bool useStone)
		{
			_bossPending = true;
			WorldBossRunDto run = await WorldBossEntry.StartAsync(bossId, options, useStone, _ct);
			_bossPending = false;
			if (run == null || _ct.IsCancellationRequested == true)
			{
				if (this != null && _bossId == bossId)
				{
					refreshBossFree();
				}

				return;
			}

			MapNavigator.StartWorldBoss(run);
			UIManager.Instance.CloseWindowAsync().Forget();
		}

		// ── 이동 ──────────────────────────────────────────────────────

		// 지금 지역이면 순간이동, 아니면 그 지역 씬을 다시 띄워 그 방에서 시작한다. 갈 수 없으면 반응하지 않는다.
		private void moveTo(int roomId)
		{
			Table_FieldRoom.Row room = Table_FieldRoom.Get(roomId);
			if (WorldMapView.IsEnterable(room) == false)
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
			_map.Refresh();
			refreshWorld();
		}

		private void onResourceChanged(ResourceChangeEvent e)
		{
			if (e.CurrencyType == EDT.Currency.WorldBossStone)
			{
				refreshStone();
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
