using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.UIElements;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Unit;

namespace ProjectOne.UI
{
	// 필드 문 방향 화살표 (월드진행 설계 8장 방향 표시 토글).
	//
	// 필드 정보 판의 토글을 켜면 지금 방의 문(숨은 문 제외)마다 마커 하나 — 문이 화면 영역(door-markers 레이어) 밖일 때만
	// 히어로를 중심으로 반지름 MarkerRadius 원 위, 문 쪽 자리에 상태색 원 + 화살촉으로 뜬다. 문이 화면 안이면 문 그림이 보이니 숨긴다.
	// 상태색: 열림 초록 · 잠김 빨강 · 다음 층 출구 금색 (미니맵 문 색과 같다). 켬/끔은 기기에 저장한다.
	//
	// 마커 위치는 카메라가 이번 프레임 위치로 옮겨진 뒤(CinemachineCore.CameraUpdatedEvent) 잡는다 — Update 에서 잡으면 한 프레임 늦어 떨린다.
	public sealed class HudDoorMarkers
	{
		private const string PrefKey = "FieldDirectionMarks";

		// 히어로 몸 중심에서 마커까지 거리 (월드 유닛)
		private const float MarkerRadius = 1.5f;

		private sealed class Marker
		{
			public VisualElement root;
			public VisualElement arrow;
			public FieldDoor door;
			public Vector2 lastPos = new Vector2(float.MinValue, float.MinValue);
			public float lastAngle = float.MinValue;
			public bool lastShown;
		}

		private readonly VisualElement _layer;
		private readonly Button _toggle;
		private readonly List<Marker> _active = new List<Marker>(4);
		private readonly Stack<Marker> _idle = new Stack<Marker>(4);

		private bool _on;

		public HudDoorMarkers(VisualElement root)
		{
			_layer = root.Q("door-markers");
			_toggle = root.Q<Button>("field-direction");
			_toggle.clicked += onToggleClicked;

			_on = PlayerPrefs.GetInt(PrefKey, 1) == 1;
			_toggle.EnableInClassList("field-info__toggle--on", _on);

			EventManager.Instance.Subscribe<FieldRoomEnteredEvent>(onRoomEntered);
			EventManager.Instance.Subscribe<FieldProgressChangedEvent>(onProgressChanged);
			EventManager.Instance.Subscribe<FieldEncounterChangedEvent>(onEncounterChanged);
			EventManager.Instance.Subscribe<GameStateChangedEvent>(onGameStateChanged);
			CinemachineCore.CameraUpdatedEvent.AddListener(onCameraUpdated);

			// HUD 가 이미 진행 중인 필드 위에 세워지면 입장 이벤트를 놓친다.
			rebuild();
		}

		public void Dispose()
		{
			_toggle.clicked -= onToggleClicked;
			EventManager.Instance.Unsubscribe<FieldRoomEnteredEvent>(onRoomEntered);
			EventManager.Instance.Unsubscribe<FieldProgressChangedEvent>(onProgressChanged);
			EventManager.Instance.Unsubscribe<FieldEncounterChangedEvent>(onEncounterChanged);
			EventManager.Instance.Unsubscribe<GameStateChangedEvent>(onGameStateChanged);
			CinemachineCore.CameraUpdatedEvent.RemoveListener(onCameraUpdated);
			clear();
		}

		private void onToggleClicked()
		{
			_on = !_on;
			PlayerPrefs.SetInt(PrefKey, _on == true ? 1 : 0);
			_toggle.EnableInClassList("field-info__toggle--on", _on);
			rebuild();
		}

		private void onRoomEntered(FieldRoomEnteredEvent e)
		{
			rebuild();
		}

		// 방 상태가 바뀌면 문 상태(열림·잠김)도 바뀐다 — 처치마다 오지만 문 수(최대 4)만큼 클래스만 다시 쓴다.
		private void onProgressChanged(FieldProgressChangedEvent e)
		{
			refreshStates();
		}

		private void onEncounterChanged(FieldEncounterChangedEvent e)
		{
			refreshStates();
		}

		// 필드 상태 진입은 방 입장 뒤에 올 수 있다 — 필드면 지금 방으로 다시 세우고, 아니면 걷는다.
		private void onGameStateChanged(GameStateChangedEvent e)
		{
			if (HudContexts.FromState(e.StateType) == HudContext.Field)
			{
				rebuild();
				return;
			}

			clear();
		}

		// ── 생성 / 해제 ───────────────────────────────────────────────

		private void rebuild()
		{
			clear();
			if (_on == false || FieldDirector.HasInstance == false || FieldDirector.Instance.CurrentRoom == null)
			{
				return;
			}

			FieldDoor[] doors = FieldDirector.Instance.CurrentRoom.Doors;
			for (int i = 0; i < doors.Length; i++)
			{
				FieldDoor door = doors[i];
				if (door == null)
				{
					continue;
				}

				Marker marker = take();
				marker.door = door;
				marker.lastPos = new Vector2(float.MinValue, float.MinValue);
				marker.lastAngle = float.MinValue;
				marker.lastShown = false;
				marker.root.style.display = DisplayStyle.None;
				_layer.Add(marker.root);
				_active.Add(marker);
			}

			refreshStates();
		}

		private void refreshStates()
		{
			if (_active.Count == 0 || FieldDirector.HasInstance == false)
			{
				return;
			}

			FieldDirector director = FieldDirector.Instance;
			for (int i = 0; i < _active.Count; i++)
			{
				Marker marker = _active[i];
				bool exit = director.IsExitDoor(marker.door);
				marker.root.EnableInClassList("door-marker--exit", exit == true);
				marker.root.EnableInClassList("door-marker--locked", exit == false && marker.door.State == FieldDoorState.Locked);
			}
		}

		private void clear()
		{
			for (int i = 0; i < _active.Count; i++)
			{
				Marker marker = _active[i];
				marker.door = null;
				marker.root.RemoveFromHierarchy();
				_idle.Push(marker);
			}

			_active.Clear();
		}

		private Marker take()
		{
			if (_idle.Count > 0)
			{
				return _idle.Pop();
			}

			Marker marker = new Marker();
			marker.root = addChild(null, "door-marker");
			VisualElement orb = addChild(marker.root, "door-marker__orb");
			addChild(orb, "door-marker__icon");
			marker.arrow = addChild(marker.root, "door-marker__arrow");
			addChild(marker.arrow, "door-marker__arrow-fill");
			addChild(marker.arrow, "door-marker__arrow-outline");
			return marker;
		}

		private static VisualElement addChild(VisualElement parent, string className)
		{
			VisualElement element = new VisualElement();
			element.AddToClassList(className);
			element.pickingMode = PickingMode.Ignore;
			if (parent != null)
			{
				parent.Add(element);
			}

			return element;
		}

		// ── 위치 ───────────────────────────────────────────────────

		private void onCameraUpdated(CinemachineBrain brain)
		{
			if (_active.Count == 0)
			{
				return;
			}

			Camera cam = brain.OutputCamera;
			IPanel panel = _layer.panel;
			Hero hero = FieldDirector.HasInstance == true ? FieldDirector.Instance.Hero : null;
			if (cam == null || panel == null || hero == null)
			{
				return;
			}

			Rect area = _layer.layout;
			Vector2 heroCenter = hero.HitCenter;

			for (int i = 0; i < _active.Count; i++)
			{
				Marker marker = _active[i];
				Vector2 anchor = marker.door.Position;

				// 문이 영역 안에 보이면 숨긴다 — 상단 바·하단 네비 뒤에 깔린 것은 안 보이는 것으로 친다. 숨은 문은 늘 숨긴다.
				Vector2 target = _layer.WorldToLocal(RuntimePanelUtils.CameraTransformWorldToPanel(panel, anchor, cam));
				bool offscreen = target.x < 0f || target.x > area.width || target.y < 0f || target.y > area.height;
				bool shown = offscreen == true && marker.door.State != FieldDoorState.Hidden;
				setShown(marker, shown);
				if (shown == false)
				{
					continue;
				}

				Vector2 dir = anchor - heroCenter;
				if (dir.sqrMagnitude < 0.0001f)
				{
					continue;
				}

				dir.Normalize();
				Vector2 world = heroCenter + dir * MarkerRadius;
				Vector2 pos = _layer.WorldToLocal(RuntimePanelUtils.CameraTransformWorldToPanel(panel, world, cam));

				// 패널 좌표는 y 가 아래로 자란다.
				place(marker, pos, new Vector2(dir.x, -dir.y));
			}
		}

		private static void setShown(Marker marker, bool shown)
		{
			if (shown == marker.lastShown)
			{
				return;
			}

			marker.root.style.display = shown == true ? DisplayStyle.Flex : DisplayStyle.None;
			marker.lastShown = shown;
		}

		private static void place(Marker marker, Vector2 pos, Vector2 dir)
		{
			if (Mathf.Abs(pos.x - marker.lastPos.x) >= 0.5f || Mathf.Abs(pos.y - marker.lastPos.y) >= 0.5f)
			{
				marker.root.style.left = pos.x;
				marker.root.style.top = pos.y;
				marker.lastPos = pos;
			}

			// 패널 좌표는 y 가 아래로 자란다 — 회전도 같은 방향(시계)이라 그대로 쓴다.
			float angle = Mathf.Round(Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg);
			if (angle != marker.lastAngle)
			{
				marker.arrow.style.rotate = new Rotate(new Angle(angle, AngleUnit.Degree));
				marker.lastAngle = angle;
			}
		}
	}
}
