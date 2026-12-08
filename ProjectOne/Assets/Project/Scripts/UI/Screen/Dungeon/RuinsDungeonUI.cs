using System;
using UnityEngine;
using UnityEngine.UIElements;
using ProjectOne.Dungeon;
using ProjectOne.Event;

namespace ProjectOne.UI
{
	// 유적던전의 진행 표시(UI Toolkit, UIToolkit/HUD/Dungeon/RuinsDungeonHud.uxml). 미궁 HUD 와 같이 던전 입장 시 UIManager.EnsureDungeonHudAsync 가 만들고 종료 시 파괴한다.
	//
	// 구성 (입장 안내는 DungeonMessage 가 띄운다)
	//  - Stage / Time : 단계("n단계"), 남은 시간
	public class RuinsDungeonUI : ToolkitScreen
	{
		private Label _stageText;
		private Label _timeText;

		private Action<DungeonStageStartedEvent> _onStageStarted;

		// 마지막으로 그린 남은 초 — 바뀐 프레임에만 문자열을 만든다.
		private int _lastRemainSecond = -1;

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

		// 재도전·다음 단계도 같은 HUD 로 다시 시작한다 — 표시를 처음 상태로 돌린다.
		private void onStageStarted(DungeonStageStartedEvent evt)
		{
			// 승급 시험도 이 HUD 를 쓴다 — 단계 대신 "E 계급"처럼 올라갈 계급을 적는다(상태줄 폭 185px).
			if (evt.DungeonType != EDT.Dungeon.Ruins && evt.DungeonType != EDT.Dungeon.Trial)
			{
				return;
			}

			if (_stageText != null)
			{
				_stageText.text = (evt.DungeonType == EDT.Dungeon.Trial) ? trialTitle(evt.Stage) : evt.Stage + "단계";
			}

			_lastRemainSecond = -1;
		}

		// 시험을 보는 계급 → 올라갈 계급 이름.
		private static string trialTitle(int rank)
		{
			EDT.Table_MercenaryRank.Row next = EDT.Table_MercenaryRank.Get(rank + 1);
			return (next != null) ? next.Name + " 계급" : string.Empty;
		}

		// ── 표시 ──────────────────────────────────────────────────────

		// 남은 시간의 소유자는 DungeonDirector 다 — 여기서 따로 세지 않는다.
		private void refreshRemainTime()
		{
			if (_timeText == null || DungeonDirector.HasInstance == false)
			{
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
