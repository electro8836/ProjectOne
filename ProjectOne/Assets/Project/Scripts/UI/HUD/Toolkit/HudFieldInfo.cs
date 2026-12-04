using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Shared;

namespace ProjectOne.UI
{
	// 필드 정보 (월드진행 설계 8장) — 위쪽 가운데에 층 이름 · 방 이름 · 방 게이지를 보이고,
	// 클리어 전 방의 게이지가 100% 면 판 아래에 [수호자 도전] 탭을 매단다.
	// 방 이동 페이드도 맡는다 — 둘 다 필드에만 있고 같은 이벤트 흐름(FieldDirector)을 받는다.
	public sealed class HudFieldInfo
	{
		private readonly VisualElement _panel;
		private readonly VisualElement _mapInfo;
		private readonly VisualElement _fade;
		private readonly Label _floor;
		private readonly Label _room;
		private readonly VisualElement _gaugeFill;
		private readonly Label _gaugeText;
		private readonly Button _gate;

		private int _fieldId;

		// 마지막으로 쓴 값 — 같은 값이면 다시 쓰지 않는다.
		private int _shownRoom = -1;
		private int _shownPoints = -1;
		private int _shownMax = -1;
		private FieldRoomState _shownState = FieldRoomState.Locked;

		public HudFieldInfo(VisualElement root)
		{
			_panel = root.Q("field-info");
			_mapInfo = root.Q("map-info");
			_fade = root.Q("field-fade");
			_floor = root.Q<Label>("field-name");
			_room = root.Q<Label>("field-room");
			_gaugeFill = root.Q("field-gauge-fill");
			_gaugeText = root.Q<Label>("field-gauge-text");
			_gate = root.Q<Button>("field-gate");

			_gate.clicked += onChallengeClicked;

			EventManager.Instance.Subscribe<FieldRoomEnteredEvent>(onRoomEntered);
			EventManager.Instance.Subscribe<FieldProgressChangedEvent>(onProgressChanged);
			EventManager.Instance.Subscribe<FieldEncounterChangedEvent>(onEncounterChanged);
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
			EventManager.Instance.Unsubscribe<FieldRoomEnteredEvent>(onRoomEntered);
			EventManager.Instance.Unsubscribe<FieldProgressChangedEvent>(onProgressChanged);
			EventManager.Instance.Unsubscribe<FieldEncounterChangedEvent>(onEncounterChanged);
			EventManager.Instance.Unsubscribe<FieldFadeEvent>(onFade);
			EventManager.Instance.Unsubscribe<GameStateChangedEvent>(onGameStateChanged);
		}

		private void onRoomEntered(FieldRoomEnteredEvent e)
		{
			show(e.FieldId);
		}

		private void onProgressChanged(FieldProgressChangedEvent e)
		{
			refresh();
		}

		private void onEncounterChanged(FieldEncounterChangedEvent e)
		{
			refresh();
		}

		// 도전 가능 여부는 FieldDirector 가 판정한다 — 버튼은 누르기만 한다.
		private void onChallengeClicked()
		{
			if (FieldDirector.HasInstance == true)
			{
				FieldDirector.Instance.StartChallenge();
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
			_shownRoom = -1;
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
			_floor.text = field.Name + " " + field.Order.ToString() + "층";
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
			FieldRoom room = director.CurrentRoom;
			if (room == null)
			{
				return;
			}

			Table_FieldRoom.Row data = room.Data;
			FieldRoomState state = FieldProgress.GetState(data.ID);
			bool roomChanged = data.ID != _shownRoom || state != _shownState;
			if (roomChanged == true)
			{
				_shownRoom = data.ID;
				_shownState = state;
				_room.text = data.Name;
			}

			// 클리어한 방의 게이지는 한 바퀴마다 바인딩 보상이다.
			int max = data.GaugeMax;
			int points = Mathf.Min(FieldProgress.GetGauge(data.ID), max);
			if (points != _shownPoints || max != _shownMax || roomChanged == true)
			{
				_shownPoints = points;
				_shownMax = max;
				float ratio = (max > 0) ? (float)points / max : 0f;
				_gaugeFill.style.width = Length.Percent(Mathf.Clamp01(ratio) * 100f);
				string percent = Mathf.FloorToInt(ratio * 100f).ToString() + "%";
				_gaugeText.text = (state == FieldRoomState.Cleared) ? "보상 " + percent : percent;
			}

			_gate.EnableInClassList("field-gate--shown", director.CanChallenge == true);
		}
	}
}
