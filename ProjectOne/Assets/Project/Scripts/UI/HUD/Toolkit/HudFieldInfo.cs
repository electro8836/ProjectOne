using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Shared;

namespace ProjectOne.UI
{
	// 필드 정보 패널 (월드진행 설계 8장) — 필드에서 미니맵·맵 이름 판 자리에
	// 지역 이름 · 단계(좌우로 고르기) · 단계 게이지 · 관문 [도전] 버튼을 보인다.
	// 단계 교체 페이드도 맡는다 — 둘 다 필드에만 있고 같은 이벤트 흐름(FieldDirector)을 받는다.
	public sealed class HudFieldInfo
	{
		private readonly VisualElement _panel;
		private readonly VisualElement _mapInfo;
		private readonly VisualElement _fade;
		private readonly Label _name;
		private readonly Label _stage;
		private readonly Button _prev;
		private readonly Button _next;
		private readonly VisualElement _gaugeFill;
		private readonly Label _gaugeText;
		private readonly Button _gate;

		private int _fieldId;

		// 마지막으로 쓴 값 — 같은 값이면 다시 쓰지 않는다.
		private int _shownStage = -1;
		private int _shownPoints = -1;
		private int _shownMax = -1;

		public HudFieldInfo(VisualElement root)
		{
			_panel = root.Q("field-info");
			_mapInfo = root.Q("map-info");
			_fade = root.Q("field-fade");
			_name = root.Q<Label>("field-name");
			_stage = root.Q<Label>("field-stage");
			_prev = root.Q<Button>("field-stage-prev");
			_next = root.Q<Button>("field-stage-next");
			_gaugeFill = root.Q("field-gauge-fill");
			_gaugeText = root.Q<Label>("field-gauge-text");
			_gate = root.Q<Button>("field-gate");

			_prev.clicked += onPrevClicked;
			_next.clicked += onNextClicked;
			_gate.clicked += onGateClicked;

			EventManager.Instance.Subscribe<FieldStageEnteredEvent>(onStageEntered);
			EventManager.Instance.Subscribe<FieldProgressChangedEvent>(onProgressChanged);
			EventManager.Instance.Subscribe<FieldArenaChangedEvent>(onArenaChanged);
			EventManager.Instance.Subscribe<FieldFadeEvent>(onFade);
			EventManager.Instance.Subscribe<GameStateChangedEvent>(onGameStateChanged);

			// HUD 가 이미 진행 중인 필드 위에 세워지면 입장 이벤트를 놓친다 — 지금 상태를 직접 읽는다.
			if (FieldDirector.HasInstance == true && FieldDirector.Instance.CurrentFieldId > 0)
			{
				show(FieldDirector.Instance.CurrentFieldId);
			}
		}

		public void Dispose()
		{
			EventManager.Instance.Unsubscribe<FieldStageEnteredEvent>(onStageEntered);
			EventManager.Instance.Unsubscribe<FieldProgressChangedEvent>(onProgressChanged);
			EventManager.Instance.Unsubscribe<FieldArenaChangedEvent>(onArenaChanged);
			EventManager.Instance.Unsubscribe<FieldFadeEvent>(onFade);
			EventManager.Instance.Unsubscribe<GameStateChangedEvent>(onGameStateChanged);
		}

		private void onStageEntered(FieldStageEnteredEvent e)
		{
			show(e.FieldId);
		}

		private void onProgressChanged(FieldProgressChangedEvent e)
		{
			refresh();
		}

		private void onArenaChanged(FieldArenaChangedEvent e)
		{
			refresh();
		}

		// 단계 이동 가능 여부는 FieldDirector 가 판정한다 — 버튼은 누르기만 한다.
		private void onPrevClicked()
		{
			if (FieldDirector.HasInstance == true)
			{
				FieldDirector.Instance.SelectStage(FieldDirector.Instance.CurrentStage - 1);
			}
		}

		private void onNextClicked()
		{
			if (FieldDirector.HasInstance == true)
			{
				FieldDirector.Instance.SelectStage(FieldDirector.Instance.CurrentStage + 1);
			}
		}

		private void onGateClicked()
		{
			if (FieldDirector.HasInstance == true)
			{
				FieldDirector.Instance.EnterGate();
			}
		}

		private void onFade(FieldFadeEvent e)
		{
			_fade.EnableInClassList("field-fade--dark", e.Dark);
		}

		// 필드를 떠나면 숨기고 맵 이름 판을 돌려준다. 페이드가 걸린 채 씬이 바뀌어도 풀어 둔다.
		private void onGameStateChanged(GameStateChangedEvent e)
		{
			if (HudContexts.FromState(e.StateType) == HudContext.Field)
			{
				return;
			}

			_fieldId = 0;
			_panel.EnableInClassList("field-info--shown", false);
			_mapInfo.EnableInClassList("map-info--field", false);
			_fade.EnableInClassList("field-fade--dark", false);
		}

		private void show(int fieldId)
		{
			Table_Field.Row field = Table_Field.Get(fieldId);
			if (field == null)
			{
				Debug.LogError($"[HudFieldInfo] Table_Field.Get({fieldId}) == null");
				return;
			}

			_fieldId = fieldId;
			_name.text = field.Name + " " + field.WorldID.ToString() + "-" + field.Order.ToString();
			_panel.EnableInClassList("field-info--shown", true);
			_mapInfo.EnableInClassList("map-info--field", true);
			refresh();
		}

		private void refresh()
		{
			if (_fieldId <= 0 || FieldDirector.HasInstance == false)
			{
				return;
			}

			FieldDirector director = FieldDirector.Instance;
			bool inArena = director.InGateArena;
			int stage = director.CurrentStage;
			int highest = FieldProgress.GetHighestStage(_fieldId);

			if (stage != _shownStage)
			{
				_shownStage = stage;
				_stage.text = stage.ToString() + "단계";
			}

			_prev.SetEnabled(inArena == false && stage > 1);
			_next.SetEnabled(inArena == false && stage < highest);

			Table_FieldStage.Row row = FieldStageRules.FindStage(_fieldId, stage);
			int max = (row != null) ? row.GaugeMax : 0;
			int points = Mathf.Min(FieldProgress.GetGauge(director.CurrentStageId), max);
			if (points != _shownPoints || max != _shownMax)
			{
				_shownPoints = points;
				_shownMax = max;
				float ratio = (max > 0) ? (float)points / max : 0f;
				_gaugeFill.style.width = Length.Percent(Mathf.Clamp01(ratio) * 100f);
				_gaugeText.text = Mathf.FloorToInt(ratio * 100f).ToString() + "%";
			}

			_gate.EnableInClassList("field-gate--shown", inArena == false && FieldProgress.IsGateOpen(_fieldId) == true);
		}
	}
}
