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
	//  - Stage / Time : 올라갈 계급("E 계급") 또는 월드보스 배수("3배"), 남은 시간
	public class TrialDungeonUI : ToolkitScreen
	{
		private Label _stageText;
		private Label _timeText;

		private Action<DungeonStageStartedEvent> _onStageStarted;

		// 마지막으로 그린 남은 초 — 바뀐 프레임에만 문자열을 만든다.
		private int _lastRemainSecond = -1;

		// 광폭화 문구를 그렸다는 표시 — 남은 초로는 나올 수 없는 값.
		private const int BerserkMarker = -2;

		protected override void OnBind(VisualElement root)
		{
			_stageText = root.Q<Label>("stage");
			_timeText = root.Q<Label>("time");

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
		}

		// ── 이벤트 ────────────────────────────────────────────────────

		private void onStageStarted(DungeonStageStartedEvent evt)
		{
			// 단계 대신 올라갈 계급을 적는다(상태줄 폭 185px).
			if (_stageText != null)
			{
				_stageText.text = (evt.DungeonType == EDT.Dungeon.WorldBoss) ? worldBossTitle() : trialTitle(evt.Stage);
			}

			_lastRemainSecond = -1;
		}

		// 시험을 보는 계급 → 올라갈 계급 이름.
		private static string trialTitle(int rank)
		{
			EDT.Table_MercenaryRank.Row next = EDT.Table_MercenaryRank.Get(rank + 1);
			return (next != null) ? Loc.Format(Localization.Common_RankName, next.Name) : string.Empty;
		}

		// 월드보스 — 이번 판의 배수. 재소환하면 새 판의 시작 이벤트로 다시 쓴다.
		private static string worldBossTitle()
		{
			int multiplier = DungeonDirector.HasInstance ? DungeonDirector.Instance.WorldBossMultiplier : 0;
			return (multiplier > 0) ? Loc.Format(Localization.WorldBoss_Multiplier, multiplier) : string.Empty;
		}

		// ── 표시 ──────────────────────────────────────────────────────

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
