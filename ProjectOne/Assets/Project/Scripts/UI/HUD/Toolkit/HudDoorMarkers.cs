using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Localizing;
using ProjectOne.Unit;

namespace ProjectOne.UI
{
	// 방 이동 화살표 (월드진행 설계 8장).
	//
	// 필드 정보 판의 토글을 켜면 문이 있는 방향마다 히어로 둘레의 상·하·좌·우 정해진 자리에 하나씩 뜬다.
	// 문이 화면 안에 보여도 계속 띄우고, 수호자 조우·제단 판 중에는 모두 숨긴다.
	//   짧게 누르기 : 그 문까지 걸어가서 넘어간다 (FieldDirector.WalkToDoor). 잠긴 문이면 안내만 띄운다.
	//   누른 채 끌기 : 누르던 포인터를 조이스틱에 넘긴다 (JoystickController.TakeOver).
	// 상태색: 열림 초록 · 잠김 빨강 · 다음 층 출구 금색 (미니맵 문 색과 같다). 켬/끔은 기기에 저장한다.
	//
	// 위치는 카메라가 이번 프레임 위치로 옮겨진 뒤(CinemachineCore.CameraUpdatedEvent) 잡는다 — Update 에서 잡으면 한 프레임 늦어 떨린다.
	public sealed class HudDoorMarkers
	{
		private const string PrefKey = "FieldDirectionMarks";

		private const int NoPointer = -1;

		private sealed class Marker
		{
			public VisualElement root;
			public VisualElement hit;
			public VisualElement arrow;
			public FieldDoor door;
			public Vector2 lastPos;
		}

		private readonly VisualElement _layer;
		private readonly Button _toggle;
		private readonly List<Marker> _active = new List<Marker>(4);
		private readonly Stack<Marker> _idle = new Stack<Marker>(4);

		private bool _on;

		// 문 상태는 FieldDirector 가 같은 이벤트를 받은 뒤에 바꿀 수 있다 — 표시만 해 두고 카메라 갱신 때 읽는다.
		private bool _statesDirty;

		// 누르고 있는 화살표
		private Marker _pressed;
		private int _pointerId = NoPointer;
		private Vector2 _pressPos;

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
			EventManager.Instance.Subscribe<FieldAltarRunEvent>(onAltarRun);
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
			EventManager.Instance.Unsubscribe<FieldAltarRunEvent>(onAltarRun);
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
			_statesDirty = true;
		}

		private void onEncounterChanged(FieldEncounterChangedEvent e)
		{
			_statesDirty = true;
		}

		private void onAltarRun(FieldAltarRunEvent e)
		{
			_statesDirty = true;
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
				marker.root.style.display = DisplayStyle.None;

				// 패널 좌표는 y 가 아래로 자란다 — 회전도 같은 방향(시계)이라 부호만 뒤집는다.
				Vector2 dir = -door.Inward;
				marker.arrow.style.rotate = new Rotate(new Angle(Mathf.Atan2(-dir.y, dir.x) * Mathf.Rad2Deg, AngleUnit.Degree));
				_layer.Add(marker.root);
				_active.Add(marker);
			}

			_statesDirty = true;
		}

		private void refreshStates(FieldDirector director)
		{
			_statesDirty = false;
			bool lockedDown = director.InEncounter == true || director.InAltar == true;
			for (int i = 0; i < _active.Count; i++)
			{
				Marker marker = _active[i];
				bool exit = director.IsExitDoor(marker.door);
				marker.root.EnableInClassList("door-marker--exit", exit == true);
				marker.root.EnableInClassList("door-marker--locked", exit == false && marker.door.State == FieldDoorState.Locked);
				marker.root.style.display = (lockedDown == false && marker.door.State != FieldDoorState.Hidden) ? DisplayStyle.Flex : DisplayStyle.None;
			}
		}

		private void clear()
		{
			_pressed = null;
			_pointerId = NoPointer;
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

			// 그림보다 넓은 터치 자리
			marker.hit = addChild(marker.root, "door-marker__hit");
			marker.hit.pickingMode = PickingMode.Position;
			marker.hit.userData = marker;
			marker.hit.RegisterCallback<PointerDownEvent>(onPointerDown);
			marker.hit.RegisterCallback<PointerMoveEvent>(onPointerMove);
			marker.hit.RegisterCallback<PointerUpEvent>(onPointerUp);
			marker.hit.RegisterCallback<PointerCaptureOutEvent>(onPointerCaptureOut);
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

		// ── 누르기 / 끌기 ─────────────────────────────────────────────

		private void onPointerDown(PointerDownEvent evt)
		{
			if (_pointerId != NoPointer)
			{
				return;
			}

			VisualElement hit = (VisualElement)evt.currentTarget;
			_pressed = (Marker)hit.userData;
			_pointerId = evt.pointerId;
			_pressPos = evt.position;
			hit.CapturePointer(_pointerId);
		}

		private void onPointerMove(PointerMoveEvent evt)
		{
			if (_pressed == null || evt.pointerId != _pointerId || FieldDirector.HasInstance == false)
			{
				return;
			}

			float drag = FieldDirector.Instance.MoveTuning.ArrowDragPixels;
			if (((Vector2)evt.position - _pressPos).sqrMagnitude < drag * drag)
			{
				return;
			}

			// 조이스틱이 포인터를 잡으면 이 화살표는 onPointerCaptureOut 으로 정리된다. 조이스틱이 없으면 놓기만 한다.
			JoystickController joystick = UIManager.Instance.Joystick;
			if (joystick == null || joystick.TakeOver(_pointerId, _pressPos) == false)
			{
				_pressed.hit.ReleasePointer(_pointerId);
			}
		}

		private void onPointerUp(PointerUpEvent evt)
		{
			if (_pressed == null || evt.pointerId != _pointerId)
			{
				return;
			}

			Marker marker = _pressed;
			marker.hit.ReleasePointer(_pointerId);
			if (FieldDirector.HasInstance == false || marker.door == null)
			{
				return;
			}

			if (marker.door.State == FieldDoorState.Locked)
			{
				UIManager.Instance.ShowAlertMessage(Loc.Get(Localization.Hud_LockedRoom));
				return;
			}

			FieldDirector.Instance.WalkToDoor(marker.door);
		}

		private void onPointerCaptureOut(PointerCaptureOutEvent evt)
		{
			_pressed = null;
			_pointerId = NoPointer;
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

			if (_statesDirty == true)
			{
				refreshStates(FieldDirector.Instance);
			}

			Vector2 heroCenter = hero.HitCenter;
			float distance = FieldDirector.Instance.MoveTuning.ArrowDistance;
			for (int i = 0; i < _active.Count; i++)
			{
				Marker marker = _active[i];
				Vector2 world = heroCenter - marker.door.Inward * distance;
				Vector2 pos = _layer.WorldToLocal(RuntimePanelUtils.CameraTransformWorldToPanel(panel, world, cam));
				if (Mathf.Abs(pos.x - marker.lastPos.x) >= 0.5f || Mathf.Abs(pos.y - marker.lastPos.y) >= 0.5f)
				{
					marker.root.style.left = pos.x;
					marker.root.style.top = pos.y;
					marker.lastPos = pos;
				}
			}
		}
	}
}
