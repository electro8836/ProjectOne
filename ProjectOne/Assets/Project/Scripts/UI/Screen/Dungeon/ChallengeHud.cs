using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Challenges;
using ProjectOne.Dungeon;
using ProjectOne.Localizing;
using ProjectOne.Shared;
using ProjectOne.Unit;

namespace ProjectOne.UI
{
	// 도전 콘텐츠 HUD(UIPrefab_ChallengeHud, 도전콘텐츠 설계 4장). 레이아웃은 UIToolkit/HUD/Dungeon/ChallengeHud.uxml.
	// 입장 시 UIManager.EnsureDungeonHudAsync 가 만들고 종료 시 파괴한다.
	//
	//  - 증명의 전장: 웨이브 · 처치 수 / 콜로세움: 정예별 체력 / 룬석 광산: 등급별 남은 광석
	//  - 공통: 남은 시간 · 큰 보상 표시 · 이번 판 획득 · 시작 셈 · 대박 알림 · [나가기]
	// 값의 소유자는 DungeonDirector · 모드 · ChallengeRun 이다 — 바뀐 값만 다시 쓴다.
	public sealed class ChallengeHud : ToolkitScreen
	{
		private const string PanelOnClass = "challenge-top__panel--on";
		private const string CenterOnClass = "challenge-center--on";
		private const string JackpotClass = "challenge-center--jackpot";
		private const int LowSecond = 10;
		private const float StartTextSeconds = 0.8f;
		private const float JackpotTextSeconds = 1.5f;

		private struct EliteRow
		{
			public Monster monster;
			public VisualElement root;
			public VisualElement fill;
			public int percent;
			public bool dead;
		}

		private struct LootRow
		{
			public VisualElement root;
			public VisualElement icon;
			public Label count;
			public string address;
		}

		private readonly ToolkitIconLoader _icons = new ToolkitIconLoader();
		private readonly List<EliteRow> _elites = new List<EliteRow>(3);
		private readonly List<LootRow> _loots = new List<LootRow>();
		private readonly VisualElement[] _ores = new VisualElement[ChallengeRules.OreGradeCount];
		private readonly Label[] _oreCounts = new Label[ChallengeRules.OreGradeCount];
		private readonly int[] _lastOres = new int[ChallengeRules.OreGradeCount];

		private Label _title;
		private Label _big;
		private Label _time;
		private VisualElement _wavePanel;
		private Label _wave;
		private Label _kills;
		private VisualElement _killFill;
		private VisualElement _elitePanel;
		private VisualElement _orePanel;
		private VisualElement _loot;
		private Label _center;

		private ChallengeRunDto _run;		// 그리고 있는 판 — 다시 시작하면 바뀐다
		private int _lastSecond;
		private int _lastWave;
		private int _lastKills;
		private int _lastCountdown;
		private int _lastLootVersion;
		private int _lastJackpotVersion;
		private float _centerRemain;
		private bool _exiting;

		protected override void OnBind(VisualElement root)
		{
			_title = root.Q<Label>("title");
			_big = root.Q<Label>("big");
			_time = root.Q<Label>("time");
			_wavePanel = root.Q("wave-panel");
			_wave = root.Q<Label>("wave");
			_kills = root.Q<Label>("kills");
			_killFill = root.Q("kill-fill");
			_elitePanel = root.Q("elite-panel");
			_orePanel = root.Q("ore-panel");
			_loot = root.Q("loot");
			_center = root.Q<Label>("center");
			root.Q<Button>("exit").clicked += onExitClicked;
			buildOres();
		}

		protected override void OnDestroy()
		{
			_icons.ReleaseAll();
			base.OnDestroy();
		}

		private void Update()
		{
			if (DungeonDirector.HasInstance == false || ChallengeRun.IsActive == false)
			{
				return;
			}

			ChallengeModeBase mode = DungeonDirector.Instance.CurrentMode as ChallengeModeBase;
			if (mode == null)
			{
				return;
			}

			if (_run != ChallengeRun.Run)
			{
				resetRun(mode);
			}

			refreshTime();
			refreshCenter(mode);
			refreshLoot();

			if (mode is ProvingGroundMode)
			{
				refreshWave((ProvingGroundMode)mode);
			}
			else if (mode is ColosseumMode)
			{
				refreshElites((ColosseumMode)mode);
			}
			else
			{
				refreshOres();
			}
		}

		private void resetRun(ChallengeModeBase mode)
		{
			_run = ChallengeRun.Run;
			_lastSecond = -1;
			_lastWave = -1;
			_lastKills = -1;
			_lastCountdown = 0;
			_lastLootVersion = -1;
			_lastJackpotVersion = ChallengeRun.JackpotVersion;
			_centerRemain = 0f;

			Table_Challenge.Row challenge = Table_Challenge.Get(_run.challengeId);
			_title.text = Loc.Get(Table_Map.Get(challenge.MapID).Name) + " " + Loc.Format(Localization.Common_Stage, _run.stage);
			_big.EnableInClassList("challenge-top__big--on", _run.isBig);
			_wavePanel.EnableInClassList(PanelOnClass, mode is ProvingGroundMode);
			_elitePanel.EnableInClassList(PanelOnClass, mode is ColosseumMode);
			_orePanel.EnableInClassList("challenge-top__ores--on", mode is RuneMineMode);

			_elitePanel.Clear();
			_elites.Clear();
			for (int i = 0; i < _ores.Length; i++)
			{
				int count = ChallengeRun.GetRemaining(ChallengeRules.GetOreMonsterId(i));
				_ores[i].style.display = (count > 0) ? DisplayStyle.Flex : DisplayStyle.None;
				_lastOres[i] = -1;
			}
		}

		// ── 공통 ──────────────────────────────────────────────────────

		private void refreshTime()
		{
			int second = Mathf.Max(0, Mathf.CeilToInt(DungeonDirector.Instance.RemainTime));
			if (second == _lastSecond)
			{
				return;
			}

			_lastSecond = second;
			_time.text = (second / 60) + ":" + (second % 60).ToString("00");
			_time.EnableInClassList("challenge-top__time--low", second <= LowSecond);
		}

		// 시작 셈(3 · 2 · 1 · 시작!)과 대박 알림이 같은 자리를 쓴다.
		private void refreshCenter(ChallengeModeBase mode)
		{
			if (mode.Countdown != _lastCountdown)
			{
				_lastCountdown = mode.Countdown;
				if (_lastCountdown > 0)
				{
					showCenter(_lastCountdown.ToString(), float.MaxValue, false);
				}
				else
				{
					showCenter(Loc.Get(Localization.Challenge_Start), StartTextSeconds, false);
				}
			}

			if (ChallengeRun.JackpotVersion != _lastJackpotVersion)
			{
				_lastJackpotVersion = ChallengeRun.JackpotVersion;
				showCenter(Loc.Get(Localization.Challenge_Jackpot), JackpotTextSeconds, true);
			}

			if (_centerRemain > 0f)
			{
				_centerRemain -= Time.deltaTime;
				if (_centerRemain <= 0f)
				{
					_center.RemoveFromClassList(CenterOnClass);
				}
			}
		}

		private void showCenter(string text, float seconds, bool jackpot)
		{
			_center.text = text;
			_center.EnableInClassList(JackpotClass, jackpot);
			_center.AddToClassList(CenterOnClass);
			_centerRemain = seconds;
		}

		private void refreshLoot()
		{
			if (ChallengeRun.LootVersion == _lastLootVersion)
			{
				return;
			}

			_lastLootVersion = ChallengeRun.LootVersion;
			IReadOnlyList<RolledReward> loot = ChallengeRun.Loot;
			for (int i = 0; i < loot.Count; i++)
			{
				if (i == _loots.Count)
				{
					_loots.Add(createLootRow());
				}

				LootRow row = _loots[i];
				string address = getIconAddress(loot[i]);
				if (row.address != address)
				{
					row.address = address;
					_loots[i] = row;
					_icons.SetAsync(row.icon, address, destroyCancellationToken).Forget();
				}

				row.count.text = loot[i].count.ToString("N0");
				row.root.style.display = DisplayStyle.Flex;
			}

			for (int i = loot.Count; i < _loots.Count; i++)
			{
				_loots[i].root.style.display = DisplayStyle.None;
			}
		}

		private LootRow createLootRow()
		{
			LootRow row = new LootRow();
			row.root = addElement(_loot, "challenge-loot__row");
			row.icon = addElement(row.root, "challenge-loot__icon");
			row.count = addLabel(row.root, "challenge-loot__count");
			return row;
		}

		private static string getIconAddress(RolledReward reward)
		{
			if (reward.type == RewardType.Currency)
			{
				Table_Currency.Row currency = Table_Currency.Get(reward.currency);
				return (currency != null) ? currency.Icon : string.Empty;
			}

			Table_Item.Row item = Table_Item.Get(reward.itemId);
			return (item != null) ? item.Icon : string.Empty;
		}

		// ── 증명의 전장 ───────────────────────────────────────────────

		private void refreshWave(ProvingGroundMode mode)
		{
			if (mode.Wave != _lastWave)
			{
				_lastWave = mode.Wave;
				_wave.text = Loc.Format(Localization.Challenge_Wave, _lastWave, mode.WaveCount);
			}

			if (ChallengeRun.KillCount != _lastKills)
			{
				_lastKills = ChallengeRun.KillCount;
				_kills.text = Loc.Format(Localization.Challenge_Kills, _lastKills, ChallengeRun.TotalCount);
				_killFill.style.width = Length.Percent((float)_lastKills / Mathf.Max(1, ChallengeRun.TotalCount) * 100f);
			}
		}

		// ── 콜로세움 ──────────────────────────────────────────────────

		private void refreshElites(ColosseumMode mode)
		{
			for (int i = _elites.Count; i < mode.Elites.Count; i++)
			{
				_elites.Add(createEliteRow(mode.Elites[i]));
			}

			for (int i = 0; i < _elites.Count; i++)
			{
				EliteRow row = _elites[i];

				// 쓰러진 몬스터는 풀로 돌아간다 — 그 뒤의 값은 보지 않는다.
				if (row.dead == true)
				{
					continue;
				}

				row.dead = row.monster == null || row.monster.IsDead;
				int percent = (row.dead == true) ? 0 : Mathf.CeilToInt(row.monster.Vitals.Hp / Mathf.Max(1f, row.monster.Stats.GetStat(Stat.Stat_MaxHp)) * 100f);
				if (percent != row.percent)
				{
					row.percent = percent;
					row.fill.style.width = Length.Percent(percent);
				}

				if (row.dead == true)
				{
					row.root.AddToClassList("challenge-elite--dead");
				}

				_elites[i] = row;
			}
		}

		private EliteRow createEliteRow(Monster monster)
		{
			EliteRow row = new EliteRow();
			row.monster = monster;
			row.percent = -1;
			row.root = addElement(_elitePanel, "challenge-elite");
			addLabel(row.root, "challenge-elite__name").text = Loc.Get(Table_Monster.Get(monster.GetTableID()).Name);
			row.fill = addElement(addElement(row.root, "challenge-bar"), "challenge-bar__fill");
			return row;
		}

		// ── 룬석 광산 ─────────────────────────────────────────────────

		private void buildOres()
		{
			for (int i = 0; i < _ores.Length; i++)
			{
				_ores[i] = addElement(_orePanel, "challenge-ore");
				_ores[i].AddToClassList("challenge-ore--" + (i + 1));
				addElement(_ores[i], "challenge-ore__icon");
				_oreCounts[i] = addLabel(_ores[i], "challenge-ore__count");
			}
		}

		private void refreshOres()
		{
			for (int i = 0; i < _ores.Length; i++)
			{
				int count = ChallengeRun.GetRemaining(ChallengeRules.GetOreMonsterId(i));
				if (count == _lastOres[i])
				{
					continue;
				}

				_lastOres[i] = count;
				_oreCounts[i].text = count.ToString();
				_ores[i].EnableInClassList("challenge-ore--done", count == 0);
			}
		}

		// ── 나가기 ────────────────────────────────────────────────────

		private void onExitClicked()
		{
			if (_exiting == false && ChallengeRun.IsCounting == true)
			{
				exitAsync().Forget();
			}
		}

		// 묻는 동안 게임을 멈춘다 — 제한 시간도 멈춘다.
		private async UniTaskVoid exitAsync()
		{
			_exiting = true;
			Time.timeScale = 0f;

			CommonPopupData data = new CommonPopupData();
			data.title = Loc.Get(Localization.Common_Leave);
			data.desc = Loc.Get(Localization.Challenge_ExitConfirm);
			data.button1Text = Loc.Get(Localization.Common_Cancel);
			data.button2Text = Loc.Get(Localization.Common_Leave);
			CommonPopupResult result = await UIManager.Instance.ShowCommonPopupAsync(data, destroyCancellationToken);

			Time.timeScale = 1f;
			_exiting = false;
			if (result == CommonPopupResult.Button2 && DungeonDirector.HasInstance == true)
			{
				DungeonDirector.Instance.RequestExit();
			}
		}

		// ── 내부 ──────────────────────────────────────────────────────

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
