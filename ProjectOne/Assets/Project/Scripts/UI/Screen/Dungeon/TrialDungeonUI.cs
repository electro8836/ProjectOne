using System;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Dungeon;
using ProjectOne.Event;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 승급 시험 · 월드보스의 진행 표시(UI Toolkit, UIToolkit/HUD/Dungeon/TrialDungeonHud.uxml). 입장 시 UIManager.EnsureDungeonHudAsync 가 만들고 종료 시 파괴한다.
	//
	// 구성 (입장 안내는 DungeonMessage 가 띄운다)
	//  - Stage / Time : 올라갈 작위 이름("기사") 또는 월드보스 배수("3배"), 남은 시간
	public class TrialDungeonUI : ToolkitScreen
	{
		private Label _stageText;
		private Label _timeText;
		private Label _portalText;
		private VisualElement _portalRow;
		private int _lastPortals = -1;

		private VisualElement _chainRow;
		private Label _chainText;
		private VisualElement _chainFill;
		private int _lastChain = -1;
		private bool _lastFrenzy;
		private int _lastChainFill = -1;
		private bool _chainShown = true;

		private Action<DungeonStageStartedEvent> _onStageStarted;

		// 마지막으로 그린 남은 초 — 바뀐 프레임에만 문자열을 만든다.
		private int _lastRemainSecond = -1;

		// 광폭화 문구를 그렸다는 표시 — 남은 초로는 나올 수 없는 값.
		private const int BerserkMarker = -2;

		protected override void OnBind(VisualElement root)
		{
			_stageText = root.Q<Label>("stage");
			_timeText = root.Q<Label>("time");
			_portalText = root.Q<Label>("portals");
			_portalRow = root.Q<VisualElement>("portal-row");
			_chainRow = root.Q<VisualElement>("chain-row");
			_chainText = root.Q<Label>("chain");
			_chainFill = root.Q<VisualElement>("chain-fill");

			_onStageStarted = onStageStarted;
			EventManager.Instance.Subscribe<DungeonStageStartedEvent>(_onStageStarted);
		}

		protected override void OnDestroy()
		{
			if (IsBound == true)
			{
				EventManager.Instance.Unsubscribe<DungeonStageStartedEvent>(_onStageStarted);
			}

			base.OnDestroy();
		}

		private void Update()
		{
			refreshRemainTime();
			refreshPortals();
			refreshChain();
		}

		// ── 이벤트 ────────────────────────────────────────────────────

		private void onStageStarted(DungeonStageStartedEvent evt)
		{
			// 단계 대신 올라갈 작위를 적는다(상태줄 폭 185px).
			if (_stageText != null)
			{
				_stageText.text = (evt.DungeonType == EDT.Dungeon.WorldBoss) ? worldBossTitle() : trialTitle(evt.Stage);
			}

			_lastRemainSecond = -1;
			_lastPortals = -1;
			if (_portalRow != null)
			{
				_portalRow.style.display = (evt.DungeonType == EDT.Dungeon.WorldBoss) ? DisplayStyle.Flex : DisplayStyle.None;
			}
		}

		// 시험을 보는 작위 → 올라갈 작위 이름.
		private static string trialTitle(int rank)
		{
			EDT.Table_MercenaryRank.Row next = EDT.Table_MercenaryRank.Get(rank + 1);
			return (next != null) ? Loc.Get(next.Name) : string.Empty;
		}

		// 월드보스 — 보스 이름.
		private static string worldBossTitle()
		{
			EDT.Table_WorldBoss.Row boss = DungeonDirector.HasInstance ? EDT.Table_WorldBoss.Get(DungeonDirector.Instance.Stage) : null;
			return (boss != null) ? Loc.Get(boss.Name) : string.Empty;
		}

		// ── 표시 ──────────────────────────────────────────────────────

		// 균열 처치 연쇄 — 통로에 있는 동안만 보인다. 바뀔 때만 다시 쓴다(막대는 1% 단위).
		private void refreshChain()
		{
			if (_chainRow == null)
			{
				return;
			}

			bool shown = RiftChain.IsActive;
			if (shown != _chainShown)
			{
				_chainShown = shown;
				_chainRow.style.display = (shown == true) ? DisplayStyle.Flex : DisplayStyle.None;
			}

			if (shown == false)
			{
				return;
			}

			bool frenzy = RiftChain.IsFrenzy;
			if (RiftChain.Chain != _lastChain || frenzy != _lastFrenzy)
			{
				_lastChain = RiftChain.Chain;
				_lastFrenzy = frenzy;
				_chainText.text = Loc.Format((frenzy == true) ? Localization.Rift_Frenzy : Localization.Rift_ChainCount, _lastChain);
				_chainRow.EnableInClassList("dungeon-chain--frenzy", frenzy);
			}

			int fill = Mathf.RoundToInt(RiftChain.Remain / RiftChain.ChainWindow * 100f);
			if (fill != _lastChainFill)
			{
				_lastChainFill = fill;
				_chainFill.style.width = Length.Percent(fill);
			}
		}

		// 균열 남은 포탈 — 바뀔 때만 다시 쓴다.
		private void refreshPortals()
		{
			if (_portalText == null || DungeonDirector.HasInstance == false)
			{
				return;
			}

			WorldBossMode mode = DungeonDirector.Instance.CurrentMode as WorldBossMode;
			if (mode == null || mode.PortalsLeft == _lastPortals)
			{
				return;
			}

			_lastPortals = mode.PortalsLeft;
			_portalText.text = Loc.Format(Localization.Rift_PortalCount, _lastPortals, WorldBossMode.PortalCount);
		}

		// 남은 시간의 소유자는 DungeonDirector 다 — 여기서 따로 세지 않는다.
		private void refreshRemainTime()
		{
			if (_timeText == null || DungeonDirector.HasInstance == false)
			{
				return;
			}

			// 월드보스는 시간이 다 되면 판을 끝내지 않고 광폭화한다 — 시계 자리에 그 사실을 적는다.
			if (DungeonDirector.Instance.IsTimedOut == true && DungeonDirector.Instance.DungeonType == EDT.Dungeon.WorldBoss)
			{
				if (_lastRemainSecond != BerserkMarker)
				{
					_lastRemainSecond = BerserkMarker;
					_timeText.text = Loc.Get(Localization.Dungeon_Berserk);
				}

				return;
			}

			int second = Mathf.CeilToInt(DungeonDirector.Instance.RemainTime);
			if (second < 0)
			{
				second = 0;
			}

			if (second == _lastRemainSecond)
			{
				return;
			}

			_lastRemainSecond = second;
			_timeText.text = (second / 60).ToString("00") + ":" + (second % 60).ToString("00");
		}
	}
}
