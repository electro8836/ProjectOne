using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Challenges;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Localizing;
using ProjectOne.Map;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.UserData;

namespace ProjectOne.UI
{
	// 도전 콘텐츠 화면 (UIPrefab_ChallengePopup, 도전콘텐츠 설계 5장). 레이아웃은 UIToolkit/Popups/Challenge/ChallengePopup.uxml.
	// 증명의 전장 · 콜로세움 · 룬석 광산이 같은 틀을 쓰고, 인자(Challenge.ID)로 배경 · 색 · 내용을 바꾼다. 메뉴 팝업의 버튼 3개가 연다.
	//
	// 단계는 다섯 칸씩 보인다. 잠긴 단계도 골라 정보를 볼 수 있고 [입장] 만 막힌다.
	// 필드 밖이거나 조우 · 지역 보스 도전 중이면 들어가지 않는다.
	public sealed class ChallengePopup : UIPopup<int, NoResult>
	{
		private const int StagesPerPage = 5;
		private const string SelectedClass = "challenge-stage--selected";
		private const string CurrentClass = "challenge-stage--current";
		private const string LockedClass = "challenge-stage--locked";
		private const string EmptyClass = "challenge-stage--empty";
		private const string BigClass = "challenge--big";
		private const string OffClass = "challenge__button--off";

		// 단계 한 칸의 요소
		private struct StageCell
		{
			public Button root;
			public Label number;
			public Label state;
		}

		[SerializeField] private ItemGradeColorTable _gradeColors;	// 등급 색상 SO

		private readonly ToolkitIconLoader _icons = new ToolkitIconLoader();
		private readonly StageCell[] _cells = new StageCell[StagesPerPage];
		private readonly List<int> _targets = new List<int>();
		private readonly List<int> _kinds = new List<int>();
		private readonly List<string> _shownDrops = new List<string>();
		private readonly List<GrantedReward> _granted = new List<GrantedReward>();

		private VisualElement _popup;
		private Label _title;
		private Label _rule;
		private Label _bestStage;
		private Label _bestTime;
		private Label _power;
		private Label _condition;
		private Label _rewardTitle;
		private Label _daily;
		private Label _passHint;
		private VisualElement _rewards;
		private Button _prev;
		private Button _next;
		private Button _sweep;
		private Button _enter;

		private Table_Challenge.Row _challenge;
		private int _maxStage;
		private int _pageStart;		// 첫 칸의 단계
		private int _selected;
		private bool _pending;		// 입장 · 소탕 응답을 기다리는 중

		protected override void OnBind(VisualElement root)
		{
			_popup = root.Q("popup");
			_title = root.Q<Label>("title");
			_rule = root.Q<Label>("rule");
			_bestStage = root.Q<Label>("best-stage");
			_bestTime = root.Q<Label>("best-time");
			_power = root.Q<Label>("power");
			_condition = root.Q<Label>("condition");
			_rewardTitle = root.Q<Label>("reward-title");
			_daily = root.Q<Label>("daily");
			_passHint = root.Q<Label>("pass-hint");
			_rewards = root.Q("rewards");

			buildCells(root.Q("stages"));

			_prev = root.Q<Button>("prev");
			_prev.clicked += onPrevClicked;
			_next = root.Q<Button>("next");
			_next.clicked += onNextClicked;
			_sweep = root.Q<Button>("sweep");
			_sweep.clicked += onSweepClicked;
			_enter = root.Q<Button>("enter");
			_enter.clicked += onEnterClicked;
			root.Q<Button>("close").clicked += onCloseClicked;
			root.Q("dim").RegisterCallback<ClickEvent>(onDimClicked);

			EventManager.Instance.Subscribe<ChallengeChangedEvent>(onChallengeChanged);
		}

		protected override void OnDestroy()
		{
			if (IsBound == true)
			{
				EventManager.Instance.Unsubscribe<ChallengeChangedEvent>(onChallengeChanged);
			}

			_icons.ReleaseAll();
			base.OnDestroy();
		}

		protected override void OnShow(int challengeId)
		{
			_challenge = Table_Challenge.Get(challengeId);
			if (_challenge == null)
			{
				Debug.LogError($"[ChallengePopup] Challenge 행 없음 — {challengeId}");
				return;
			}

			_popup.AddToClassList("challenge--" + challengeId);
			_title.text = Loc.Get(Table_Map.Get(_challenge.MapID).Name);
			_rule.text = Loc.Get(_challenge.Rule);
			_maxStage = ChallengeRules.GetMaxStage(challengeId);

			// 지금 도전할 단계를 가운데 두고 연다.
			_selected = Account.Instance.Challenge.GetCurrentStage(challengeId);
			_pageStart = clampPage(_selected - StagesPerPage / 2);
			refreshAll();
		}

		// 소탕으로 횟수가 줄었을 때.
		private void onChallengeChanged(ChallengeChangedEvent e)
		{
			if (_challenge != null)
			{
				refreshAll();
			}
		}

		// ── 단계 선택 ─────────────────────────────────────────────────

		private void buildCells(VisualElement parent)
		{
			for (int i = 0; i < StagesPerPage; i++)
			{
				StageCell cell = new StageCell();
				cell.root = new Button();
				cell.root.AddToClassList("challenge-stage");
				cell.root.userData = i;
				cell.root.RegisterCallback<ClickEvent>(onStageClicked);

				cell.number = addLabel(cell.root, "challenge-stage__no");
				cell.state = addLabel(cell.root, "challenge-stage__state");
				VisualElement lockIcon = new VisualElement();
				lockIcon.AddToClassList("challenge-stage__lock");
				lockIcon.pickingMode = PickingMode.Ignore;
				cell.root.Add(lockIcon);

				parent.Add(cell.root);
				_cells[i] = cell;
			}
		}

		private static Label addLabel(VisualElement parent, string className)
		{
			Label label = new Label();
			label.AddToClassList(className);
			label.pickingMode = PickingMode.Ignore;
			parent.Add(label);
			return label;
		}

		private void onStageClicked(ClickEvent evt)
		{
			int stage = _pageStart + (int)((VisualElement)evt.currentTarget).userData;
			if (stage > _maxStage || stage == _selected)
			{
				return;
			}

			_selected = stage;
			refreshStages();
			refreshSelected();
		}

		private void onPrevClicked()
		{
			_pageStart = clampPage(_pageStart - StagesPerPage);
			refreshStages();
		}

		private void onNextClicked()
		{
			_pageStart = clampPage(_pageStart + StagesPerPage);
			refreshStages();
		}

		private int clampPage(int start)
		{
			return Mathf.Clamp(start, 1, Mathf.Max(1, _maxStage - StagesPerPage + 1));
		}

		// ── 내용 ──────────────────────────────────────────────────────

		private void refreshAll()
		{
			ChallengeBook book = Account.Instance.Challenge;
			int highest = book.GetHighestStage(_challenge.ID);
			_bestStage.text = (highest > 0) ? Loc.Format(Localization.Common_Stage, highest) : Loc.Get(Localization.Challenge_NoRecord);
			_bestTime.text = (highest > 0) ? FormatTime(book.GetBestTimeMs(_challenge.ID)) : Loc.Get(Localization.Challenge_NoRecord);

			int remaining = book.GetRemaining(_challenge.ID);
			_daily.text = Loc.Format(Localization.Challenge_DailyLeft, remaining, book.GetDailyCount(_challenge.ID));
			bool showHint = Account.Instance.HeroPass.IsPurchased == false && _challenge.PassBonusCount > 0;
			_passHint.style.display = (showHint == true) ? DisplayStyle.Flex : DisplayStyle.None;
			if (showHint == true)
			{
				_passHint.text = Loc.Format(Localization.Challenge_PassHint, _challenge.PassBonusCount);
			}

			_sweep.EnableInClassList(OffClass, remaining <= 0 || highest <= 0);
			refreshStages();
			refreshSelected();
		}

		private void refreshStages()
		{
			ChallengeBook book = Account.Instance.Challenge;
			int highest = book.GetHighestStage(_challenge.ID);
			for (int i = 0; i < _cells.Length; i++)
			{
				int stage = _pageStart + i;
				StageCell cell = _cells[i];
				bool open = book.IsStageOpen(_challenge.ID, stage);
				cell.number.text = stage.ToString();
				cell.state.text = Loc.Get((stage <= highest) ? Localization.Challenge_StateCleared : Localization.Challenge_StateCurrent);
				cell.root.EnableInClassList(EmptyClass, stage > _maxStage);
				cell.root.EnableInClassList(CurrentClass, open == true && stage > highest);
				cell.root.EnableInClassList(LockedClass, open == false);
				cell.root.EnableInClassList(SelectedClass, stage == _selected);
			}

			_prev.SetEnabled(_pageStart > 1);
			_next.SetEnabled(_pageStart + StagesPerPage <= _maxStage);
		}

		// 고른 단계의 정보 · 보상. 큰 보상/일반 표시는 고른 단계에 따라 바뀐다.
		private void refreshSelected()
		{
			Table_ChallengeStage.Row stage = ChallengeRules.GetStage(_challenge.ID, _selected);
			if (stage == null)
			{
				return;
			}

			ChallengeRules.GetTargets(_challenge, stage, _targets);
			_power.text = stage.RecommendedPower.ToString("N0");
			_condition.text = formatCondition();

			bool big = Account.Instance.Challenge.IsBigRun(_challenge.ID, _selected);
			_popup.EnableInClassList(BigClass, big);
			_rewardTitle.text = Loc.Get((big == true) ? Localization.Challenge_BigReward : Localization.Challenge_NormalReward);
			refreshRewards(big);

			_enter.EnableInClassList(OffClass, Account.Instance.Challenge.IsStageOpen(_challenge.ID, _selected) == false);
		}

		// 목표 처치 수 / 정예 이름 / 등급별 광석 수
		private string formatCondition()
		{
			if (_challenge.Dungeon == EDT.Dungeon.ProvingGround)
			{
				return Loc.Format(Localization.Challenge_ConditionKill, _targets.Count);
			}

			bool ore = _challenge.Dungeon == EDT.Dungeon.RuneMine;
			string names = string.Empty;
			int i = 0;
			while (i < _targets.Count)
			{
				// 같은 대상은 이어서 나온다 — 묶어서 센다.
				int count = 1;
				while (i + count < _targets.Count && _targets[i + count] == _targets[i])
				{
					count++;
				}

				names += ((i > 0) ? " · " : string.Empty) + Loc.Get(Table_Monster.Get(_targets[i]).Name);
				if (ore == true || count > 1)
				{
					names += " " + count;
				}

				i += count;
			}

			return Loc.Format((ore == true) ? Localization.Challenge_ConditionOre : Localization.Challenge_ConditionElite, names);
		}

		// 이 단계의 대상에게서 나올 수 있는 드랍 — 같은 재화 · 아이템은 한 칸.
		private void refreshRewards(bool big)
		{
			_rewards.Clear();
			_shownDrops.Clear();
			_kinds.Clear();
			for (int i = 0; i < _targets.Count; i++)
			{
				if (_kinds.Contains(_targets[i]) == true)
				{
					continue;
				}

				_kinds.Add(_targets[i]);
				IReadOnlyList<Table_ChallengeDrop.Row> drops = ChallengeRules.GetDrops(_targets[i]);
				for (int d = 0; d < drops.Count; d++)
				{
					float chance = (big == true) ? drops[d].BigChance : drops[d].NormalChance;
					if (chance <= 0f || _shownDrops.Contains(drops[d].TargetID) == true)
					{
						continue;
					}

					_shownDrops.Add(drops[d].TargetID);
					addRewardCell(drops[d]);
				}
			}
		}

		private void addRewardCell(Table_ChallengeDrop.Row drop)
		{
			if (ChallengeRules.TryGetTarget(drop, out EDT.Currency currency, out int itemId) == false)
			{
				return;
			}

			ItemCellView cell = new ItemCellView(_rewards, _gradeColors, _icons);
			cell.Tag = drop;
			cell.OnClicked += onRewardClicked;
			if (drop.RewardType == RewardType.Currency)
			{
				cell.BindCurrencyAsync(currency, 0, destroyCancellationToken).Forget();
				cell.SetCountText(string.Empty);
				return;
			}

			cell.BindItemAsync(Table_Item.Get(itemId), 1, destroyCancellationToken).Forget();
		}

		private void onRewardClicked(ItemCellView cell, long uid, int id)
		{
			Table_ChallengeDrop.Row drop = (Table_ChallengeDrop.Row)cell.Tag;
			ChallengeRules.TryGetTarget(drop, out EDT.Currency currency, out int itemId);
			string title;
			string desc;
			if (drop.RewardType == RewardType.Currency)
			{
				Table_Currency.Row row = Table_Currency.Get(currency);
				title = Loc.Get(row.Name);
				desc = Loc.Get(row.Desc);
			}
			else
			{
				Table_Item.Row row = Table_Item.Get(itemId);
				title = Loc.Get(row.Name);
				desc = Loc.Get(row.Desc);
			}

			UIManager.Instance.ShowTooltipAsync(title, desc, cell.Root, destroyCancellationToken).Forget();
		}

		// 90초 안의 기록이라 소수 둘째 자리까지 적는다. 예: 1:05.32
		public static string FormatTime(int ms)
		{
			int centi = ms / 10;
			return (centi / 6000) + ":" + (centi / 100 % 60).ToString("00") + "." + (centi % 100).ToString("00");
		}

		// ── 입장 · 소탕 ───────────────────────────────────────────────

		private void onEnterClicked()
		{
			if (_pending == true)
			{
				return;
			}

			if (Account.Instance.Challenge.IsStageOpen(_challenge.ID, _selected) == false)
			{
				UIManager.Instance.ShowAlertMessage(Loc.Get(Localization.Challenge_StageLocked));
				return;
			}

			if (canEnter() == false)
			{
				UIManager.Instance.ShowAlertMessage(Loc.Get(Localization.Challenge_Unavailable));
				return;
			}

			enterAsync().Forget();
		}

		private static bool canEnter()
		{
			return FieldDirector.HasInstance == true && FieldDirector.Instance.CanLeave == true;
		}

		private async UniTaskVoid enterAsync()
		{
			_pending = true;
			ChallengeRunDto run = await ChallengeEntry.StartAsync(_challenge.ID, _selected, destroyCancellationToken);
			_pending = false;
			if (run == null || this == null)
			{
				return;
			}

			// 응답을 기다리는 사이 조우 · 지역 보스 도전이 시작됐으면 들어가지 않는다.
			if (canEnter() == false)
			{
				ChallengeEntry.SettleFailed(run);
				UIManager.Instance.ShowAlertMessage(Loc.Get(Localization.Challenge_Unavailable));
				return;
			}

			MapNavigator.StartChallenge(run);
			Close(default);
		}

		private void onSweepClicked()
		{
			if (_pending == true)
			{
				return;
			}

			ChallengeBook book = Account.Instance.Challenge;
			if (book.GetHighestStage(_challenge.ID) <= 0)
			{
				UIManager.Instance.ShowAlertMessage(Loc.Get(Localization.Challenge_SweepNoStage));
				return;
			}

			if (book.GetRemaining(_challenge.ID) <= 0)
			{
				UIManager.Instance.ShowAlertMessage(Loc.Get(Localization.Challenge_SweepNoCount));
				return;
			}

			sweepAsync(book.GetHighestStage(_challenge.ID)).Forget();
		}

		private async UniTaskVoid sweepAsync(int stage)
		{
			_pending = true;
			CommonPopupData data = new CommonPopupData();
			data.title = Loc.Get(Localization.Challenge_Sweep);
			data.desc = Loc.Format(Localization.Challenge_SweepConfirm, stage, _challenge.SweepPermille / 10);
			data.button1Text = Loc.Get(Localization.Common_Cancel);
			data.button2Text = Loc.Get(Localization.Challenge_Sweep);
			CommonPopupResult result = await UIManager.Instance.ShowCommonPopupAsync(data, destroyCancellationToken);
			if (result != CommonPopupResult.Button2)
			{
				_pending = false;
				return;
			}

			bool swept = await ChallengeEntry.SweepAsync(_challenge.ID, _granted, destroyCancellationToken);
			_pending = false;
			if (swept == true && this != null)
			{
				UIManager.Instance.ShowRewardPopupAsync(new List<GrantedReward>(_granted), destroyCancellationToken).Forget();
			}
		}

		private void onCloseClicked()
		{
			Close(default);
		}

		private void onDimClicked(ClickEvent evt)
		{
			Close(default);
		}
	}
}
