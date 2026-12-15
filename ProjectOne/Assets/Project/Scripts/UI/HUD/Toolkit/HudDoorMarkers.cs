using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Localizing;
using ProjectOne.Quests;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.Unit;
using ProjectOne.UserData;

namespace ProjectOne.UI
{
	// 방 이동 화살표 (월드진행 설계 8장).
	//
	// 문이 있는 방향마다 히어로 둘레의 상·하·좌·우 정해진 자리에 하나씩 뜬다.
	// 문이 화면 안에 보여도 계속 띄우고, 수호자 조우·제단 판 중에는 모두 숨긴다.
	//   평소        : 작은 원 안의 화살촉
	//   공략 직후   : 열린 방향만 크게 — 원 안에 목적지(바인딩 보상 아이콘 · 처음 가는 방 "?" · NPC 아이콘 · 출구 별) + 아래에 이름
	//   퀘스트 목표 : 문 바로 너머가 메인 퀘스트 목표 방이면 느낌표를 달고, 크게 뜰 때 금빛 테를 두른다
	//   짧게 누르기 : 그 문까지 걸어가서 넘어간다 (FieldDirector.WalkToDoor). 잠긴 문이면 안내만 띄운다.
	//   누른 채 끌기 : 누르던 포인터를 조이스틱에 넘긴다 (JoystickController.TakeOver).
	// 상태색: 열림 초록 · 잠김 빨강 · 다음 층 출구 금색 (미니맵 문 색과 같다).
	//
	// 위치는 카메라가 이번 프레임 위치로 옮겨진 뒤(CinemachineCore.CameraUpdatedEvent) 잡는다 — Update 에서 잡으면 한 프레임 늦어 떨린다.
	public sealed class HudDoorMarkers
	{
		private const int NoPointer = -1;

		private sealed class Marker
		{
			public VisualElement root;
			public VisualElement hit;
			public VisualElement arrow;
			public VisualElement icon;
			public Label name;
			public FieldDoor door;
			public int roomId;
			public Vector2 lastPos;
		}

		private readonly VisualElement _layer;
		private readonly ToolkitIconLoader _icons;
		private readonly CancellationToken _ct;
		private readonly List<Marker> _active = new List<Marker>(4);
		private readonly Stack<Marker> _idle = new Stack<Marker>(4);
		private readonly List<RewardPreviewItem> _preview = new List<RewardPreviewItem>(4);

		// 문 상태는 FieldDirector 가 같은 이벤트를 받은 뒤에 바꿀 수 있다 — 표시만 해 두고 카메라 갱신 때 읽는다.
		private bool _statesDirty;

		// 공략 직후 크게 — 지금 방이 클리어로 바뀐 순간부터 정해진 시간 동안
		private bool _roomCleared;
		private float _bigUntil;
		private bool _big;

		// 누르고 있는 화살표
		private Marker _pressed;
		private int _pointerId = NoPointer;
		private Vector2 _pressPos;

		public HudDoorMarkers(VisualElement root, ToolkitIconLoader icons, CancellationToken ct)
		{
			_layer = root.Q("door-markers");
			_icons = icons;
			_ct = ct;

			EventManager.Instance.Subscribe<FieldRoomEnteredEvent>(onRoomEntered);
			EventManager.Instance.Subscribe<FieldProgressChangedEvent>(onProgressChanged);
			EventManager.Instance.Subscribe<FieldEncounterChangedEvent>(onEncounterChanged);
			EventManager.Instance.Subscribe<FieldAltarRunEvent>(onAltarRun);
			EventManager.Instance.Subscribe<QuestChangeEvent>(onQuestChanged);
			EventManager.Instance.Subscribe<GameStateChangedEvent>(onGameStateChanged);
			CinemachineCore.CameraUpdatedEvent.AddListener(onCameraUpdated);

			// HUD 가 이미 진행 중인 필드 위에 세워지면 입장 이벤트를 놓친다.
			rebuild();
		}

		public void Dispose()
		{
			EventManager.Instance.Unsubscribe<FieldRoomEnteredEvent>(onRoomEntered);
			EventManager.Instance.Unsubscribe<FieldProgressChangedEvent>(onProgressChanged);
			EventManager.Instance.Unsubscribe<FieldEncounterChangedEvent>(onEncounterChanged);
			EventManager.Instance.Unsubscribe<FieldAltarRunEvent>(onAltarRun);
			EventManager.Instance.Unsubscribe<QuestChangeEvent>(onQuestChanged);
			EventManager.Instance.Unsubscribe<GameStateChangedEvent>(onGameStateChanged);
			CinemachineCore.CameraUpdatedEvent.RemoveListener(onCameraUpdated);
			clear();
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

		private void onQuestChanged(QuestChangeEvent e)
		{
			refreshQuest();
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
			if (FieldDirector.HasInstance == false || FieldDirector.Instance.CurrentRoom == null)
			{
				return;
			}

			FieldDirector director = FieldDirector.Instance;
			Table_FieldRoom.Row room = director.CurrentRoom.Data;
			_roomCleared = FieldProgress.GetState(room.ID) == FieldRoomState.Cleared;
			_bigUntil = 0f;
			_big = false;

			FieldDoor[] doors = director.CurrentRoom.Doors;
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

				bindDestination(marker, director, room);
				_layer.Add(marker.root);
				_active.Add(marker);
			}

			refreshQuest();
			_statesDirty = true;
		}

		// 목적지 정보 — 크게 뜰 때만 보인다. 방문 기록은 방에 들어올 때만 바뀌므로 세울 때 한 번 정한다.
		private void bindDestination(Marker marker, FieldDirector director, Table_FieldRoom.Row room)
		{
			marker.roomId = 0;
			marker.root.EnableInClassList("door-marker--unknown", false);
			marker.root.EnableInClassList("door-marker--npc", false);
			marker.root.EnableInClassList("door-marker--chest", false);
			marker.name.text = string.Empty;
			string iconAddress = string.Empty;

			if (director.IsExitDoor(marker.door) == true)
			{
				Table_Field.Row next = FieldRoomRules.FindNextField(Table_Field.Get(room.FieldID));
				if (next != null)
				{
					marker.name.text = Loc.Format(Localization.Common_FieldFloor, Loc.Get(next.Name), next.Order);
				}
			}
			else
			{
				Table_FieldRoom.Row neighbor = FieldRoomRules.GetNeighbor(room, marker.door.Bit);
				if (neighbor != null)
				{
					marker.roomId = neighbor.ID;
					if (isNpcRoom(neighbor) == true)
					{
						// NPC 방은 발견하면 바로 어떤 방인지 보인다 (설계 3.4)
						marker.root.EnableInClassList("door-marker--npc", true);
						marker.name.text = Loc.Get(neighbor.Name);
					}
					else if (FieldProgress.IsVisited(neighbor.ID) == false)
					{
						marker.root.EnableInClassList("door-marker--unknown", true);
					}
					else
					{
						iconAddress = bindVisited(marker, neighbor);
					}
				}
			}

			_icons.SetAsync(marker.icon, iconAddress, _ct).Forget();
		}

		// 방문한 방 — 방 이름 + 바인딩 보상 첫 칸 아이콘. 제단 방은 제단 이름 + 인장 아이콘.
		private string bindVisited(Marker marker, Table_FieldRoom.Row neighbor)
		{
			Table_FieldAltar.Row altar = FieldAltarRules.FindByRoom(neighbor.ID);
			if (altar != null)
			{
				marker.name.text = Loc.Get(altar.Name);
				Table_Currency.Row seal = Table_Currency.Get(altar.ActivateCurrency);
				return (seal != null) ? seal.Icon : string.Empty;
			}

			marker.name.text = Loc.Get(neighbor.Name);
			_preview.Clear();
			RewardPreview.Build(neighbor.BoundRewardGroupID, _preview);
			if (_preview.Count > 0)
			{
				return ContractRowView.GetIconAddress(_preview[0]);
			}

			// 아이템 풀만 있는 그룹은 미리보기가 비어 상자 아이콘으로 보인다 (방 정보 팝업과 같다).
			marker.root.EnableInClassList("door-marker--chest", neighbor.BoundRewardGroupID > 0);
			return string.Empty;
		}

		// NPC 방 판별 — 아직 방 데이터에 NPC 방 종류가 없다. NPC 방(설계 3.4)을 배치할 때 여기서 판별한다.
		private static bool isNpcRoom(Table_FieldRoom.Row room)
		{
			return false;
		}

		// 메인 퀘스트 목표 방이 문 바로 너머면 강조한다.
		private void refreshQuest()
		{
			int target = findQuestRoomId();
			for (int i = 0; i < _active.Count; i++)
			{
				Marker marker = _active[i];
				marker.root.EnableInClassList("door-marker--quest", target != 0 && marker.roomId == target);
			}
		}

		private static int findQuestRoomId()
		{
			QuestCatalog.BakedQuest baked = Account.Instance.Quests.GetCurrentBaked();
			if (baked == null)
			{
				return 0;
			}

			QuestTarget target = baked.target;
			if (target.type == QuestTargetType.RoomClear)
			{
				return target.roomId;
			}

			if (target.type == QuestTargetType.AltarClear)
			{
				Table_FieldAltar.Row altar = Table_FieldAltar.Get(target.altarId);
				return (altar != null) ? altar.RoomID : 0;
			}

			if (target.type == QuestTargetType.FloorBossKill)
			{
				Table_FieldRoom.Row final = FieldRoomRules.FindFinalRoom(target.fieldId);
				return (final != null) ? final.ID : 0;
			}

			return 0;
		}

		private void refreshStates(FieldDirector director)
		{
			_statesDirty = false;

			// 지금 방이 클리어로 바뀐 순간 — 열린 방향을 잠시 크게 띄운다 (설계 4.2)
			bool cleared = director.CurrentRoom != null && FieldProgress.GetState(director.CurrentRoom.Data.ID) == FieldRoomState.Cleared;
			if (cleared == true && _roomCleared == false)
			{
				_bigUntil = Time.time + director.MoveTuning.ArrowBigSeconds;
				_big = true;
			}

			_roomCleared = cleared;

			bool lockedDown = director.InEncounter == true || director.InAltar == true;
			for (int i = 0; i < _active.Count; i++)
			{
				Marker marker = _active[i];
				bool exit = director.IsExitDoor(marker.door);
				marker.root.EnableInClassList("door-marker--exit", exit == true);
				marker.root.EnableInClassList("door-marker--locked", exit == false && marker.door.State == FieldDoorState.Locked);
				marker.root.EnableInClassList("door-marker--big", _big == true && marker.door.State == FieldDoorState.Open);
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
			addChild(marker.root, "door-marker__halo");
			VisualElement orb = addChild(marker.root, "door-marker__orb");

			// 보상 아이콘은 로더가 인라인으로 입히고, 상자 · NPC · 출구 별은 클래스가 그림을 정한다 — 서로 덮지 않게 요소를 나눈다.
			marker.icon = addChild(orb, "door-marker__icon");
			addChild(orb, "door-marker__symbol");
			addLabel(orb, "door-marker__unknown", "?");
			marker.arrow = addChild(marker.root, "door-marker__arrow");
			addChild(marker.arrow, "door-marker__arrow-fill");
			addChild(marker.arrow, "door-marker__arrow-outline");
			marker.name = addLabel(marker.root, "door-marker__name", string.Empty);
			addLabel(marker.root, "door-marker__quest", "!");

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

		private static Label addLabel(VisualElement parent, string className, string text)
		{
			Label label = new Label(text);
			label.AddToClassList(className);
			label.pickingMode = PickingMode.Ignore;
			parent.Add(label);
			return label;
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
				UIManager.Instance.ShowAlertMessage(Loc.Get(Localization.Hud_ClearRoomFirst));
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

			// 크게 띄우는 시간이 끝나면 작게
			if (_big == true && Time.time >= _bigUntil)
			{
				_big = false;
				_statesDirty = true;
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
