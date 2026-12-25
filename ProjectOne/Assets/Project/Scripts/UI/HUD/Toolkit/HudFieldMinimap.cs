using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Unit;

namespace ProjectOne.UI
{
	// 필드 미니맵 (월드진행 설계 8.1) — 오른쪽 위 원형 링 안에 지금 방을 그린다.
	//
	// 방 바닥(크기는 방 크기 비율) · 문(초록 열림 / 빨강 잠김 / 금색 다음 지역 출구) · 나(노란 점) · 몬스터(빨간 점).
	// 던전의 지도 이미지(HudMinimap)와 같은 링을 쓰고, 필드에서는 링에 minimap--field 를 붙여 이쪽 그림만 보인다.
	// 확장 버튼은 HudMinimap 이 받는다 — 필드면 모험 탭의 월드 지도가 열린다(UIManager.OpenMapScreenAsync).
	public sealed class HudFieldMinimap
	{
		// 가장 큰 방(32칸)을 그릴 때의 한 변(px) — 링 안쪽 원(지름 193)에 대각선이 들어가는 크기
		private const float LargestRoomPixels = 132f;
		private const int LargestRoomCells = 32;

		// 몬스터 점은 이 간격(초)으로만 다시 읽는다.
		private const float MonsterInterval = 0.1f;

		// 이 비율(%) 이상 움직여야 위치를 다시 쓴다.
		private const float MoveEpsilon = 0.3f;

		private readonly VisualElement _slot;
		private readonly VisualElement _room;
		private readonly VisualElement _hero;
		private readonly VisualElement[] _doors = new VisualElement[4];
		private readonly List<VisualElement> _dots = new List<VisualElement>(12);
		private readonly List<UnitBase> _monsters = new List<UnitBase>(16);

		private FieldRoom _shownRoom;
		private bool _shown;
		private bool _doorsDirty;
		private float _monsterTimer;
		private Vector2 _heroPercent = new Vector2(float.NaN, float.NaN);

		public HudFieldMinimap(VisualElement root)
		{
			_slot = root.Q("minimap");
			VisualElement view = root.Q("field-room-view");

			_room = new VisualElement();
			_room.AddToClassList("field-room");
			_room.pickingMode = PickingMode.Ignore;
			view.Add(_room);

			for (int i = 0; i < _doors.Length; i++)
			{
				VisualElement door = new VisualElement();
				door.AddToClassList("field-room__door");
				door.pickingMode = PickingMode.Ignore;
				_room.Add(door);
				_doors[i] = door;
			}

			// 히어로 점은 몬스터 점 위에 그려지도록 마지막에 붙인다(몬스터 점은 그 앞에 끼워 넣는다).
			_hero = new VisualElement();
			_hero.AddToClassList("field-room__hero");
			_hero.pickingMode = PickingMode.Ignore;
			_room.Add(_hero);

			EventManager.Instance.Subscribe<FieldRoomEnteredEvent>(onRoomEntered);
			EventManager.Instance.Subscribe<FieldProgressChangedEvent>(onProgressChanged);
			EventManager.Instance.Subscribe<FieldEncounterChangedEvent>(onEncounterChanged);
			EventManager.Instance.Subscribe<GameStateChangedEvent>(onGameStateChanged);
			EventManager.Instance.Subscribe<MapSettingChangedEvent>(onMapSettingChanged);
		}

		public void Dispose()
		{
			EventManager.Instance.Unsubscribe<FieldRoomEnteredEvent>(onRoomEntered);
			EventManager.Instance.Unsubscribe<FieldProgressChangedEvent>(onProgressChanged);
			EventManager.Instance.Unsubscribe<FieldEncounterChangedEvent>(onEncounterChanged);
			EventManager.Instance.Unsubscribe<GameStateChangedEvent>(onGameStateChanged);
			EventManager.Instance.Unsubscribe<MapSettingChangedEvent>(onMapSettingChanged);
		}

		public void Tick(float deltaTime)
		{
			if (FieldDirector.HasInstance == false)
			{
				if (_shown == true)
				{
					setShown(false);
				}

				return;
			}

			FieldDirector director = FieldDirector.Instance;
			if (director.CurrentRoom != _shownRoom)
			{
				rebuild(director.CurrentRoom);
			}

			if (_shown == false || _shownRoom == null)
			{
				return;
			}

			// 문 상태는 FieldDirector 가 이벤트를 받은 뒤에 바꾼다 — 같은 프레임 순서에 기대지 않고 다음 Tick 에 읽는다.
			if (_doorsDirty == true)
			{
				_doorsDirty = false;
				refreshDoors(director);
			}

			if (director.Hero != null)
			{
				Vector2 p = toPercent(director.Hero.CachedPos);
				if (Mathf.Abs(p.x - _heroPercent.x) >= MoveEpsilon || Mathf.Abs(p.y - _heroPercent.y) >= MoveEpsilon || float.IsNaN(_heroPercent.x) == true)
				{
					_heroPercent = p;
					_hero.style.left = Length.Percent(p.x);
					_hero.style.top = Length.Percent(p.y);
				}
			}

			_monsterTimer -= deltaTime;
			if (_monsterTimer <= 0f)
			{
				_monsterTimer = MonsterInterval;
				refreshMonsters();
			}
		}

		private void onRoomEntered(FieldRoomEnteredEvent e)
		{
			_doorsDirty = true;
		}

		private void onProgressChanged(FieldProgressChangedEvent e)
		{
			_doorsDirty = true;
		}

		private void onEncounterChanged(FieldEncounterChangedEvent e)
		{
			_doorsDirty = true;
		}

		private void onGameStateChanged(GameStateChangedEvent e)
		{
			if (HudContexts.FromState(e.StateType) != HudContext.Field)
			{
				_shownRoom = null;
				setShown(false);
			}
		}

		private void onMapSettingChanged(MapSettingChangedEvent e)
		{
			setShown(_shownRoom != null);
		}

		// 방이 바뀌면 바닥 크기를 방 크기 비율로 맞춘다.
		private void rebuild(FieldRoom room)
		{
			_shownRoom = room;
			_heroPercent = new Vector2(float.NaN, float.NaN);
			setShown(room != null);
			if (room == null)
			{
				return;
			}

			float side = LargestRoomPixels * room.SizeCells / LargestRoomCells;
			_room.style.width = side;
			_room.style.height = side;
			_doorsDirty = true;
			_monsterTimer = 0f;
		}

		// 지도 설정에서 미니맵을 끄면 필드에서도 숨긴다.
		private void setShown(bool shown)
		{
			shown = shown == true && MapSettings.Get(MapSetting.MinimapEnabled) == true;
			_shown = shown;
			_slot.EnableInClassList("minimap--field", shown);
		}

		private void refreshDoors(FieldDirector director)
		{
			FieldDoor[] doors = _shownRoom.Doors;
			for (int i = 0; i < _doors.Length; i++)
			{
				VisualElement mark = _doors[i];
				FieldDoor door = (i < doors.Length) ? doors[i] : null;
				if (door == null || door.State == FieldDoorState.Hidden)
				{
					mark.style.display = DisplayStyle.None;
					continue;
				}

				mark.style.display = DisplayStyle.Flex;
				bool exit = director.IsExitDoor(door);
				mark.EnableInClassList("field-room__door--exit", exit == true && door.State == FieldDoorState.Open);
				mark.EnableInClassList("field-room__door--locked", door.State == FieldDoorState.Locked);
				placeDoor(mark, door.Side);
			}
		}

		// 문 표시 — 변 가운데, 벽 테두리 위에 걸친 막대
		private static void placeDoor(VisualElement mark, FieldDoorSide side)
		{
			bool horizontal = side == FieldDoorSide.North || side == FieldDoorSide.South;
			mark.style.width = horizontal == true ? Length.Percent(30f) : 9f;
			mark.style.height = horizontal == true ? 9f : Length.Percent(30f);
			mark.style.left = horizontal == true ? Length.Percent(35f) : StyleKeyword.Auto;
			mark.style.top = horizontal == true ? StyleKeyword.Auto : Length.Percent(35f);
			mark.style.right = side == FieldDoorSide.East ? -7f : StyleKeyword.Auto;
			mark.style.bottom = side == FieldDoorSide.South ? -7f : StyleKeyword.Auto;
			if (side == FieldDoorSide.North)
			{
				mark.style.top = -7f;
			}
			else if (side == FieldDoorSide.West)
			{
				mark.style.left = -7f;
			}
		}

		// 지금 방 안의 몬스터만 점으로 — 점은 모자랄 때만 만들고 남으면 숨긴다.
		private void refreshMonsters()
		{
			_monsters.Clear();
			if (UnitManager.HasInstance == true)
			{
				IReadOnlyList<UnitBase> all = UnitManager.Instance.GetByType(UnitType.Monster);
				for (int i = 0; i < all.Count; i++)
				{
					if (all[i] != null && all[i].IsDead == false && _shownRoom.Contains(all[i].CachedPos) == true)
					{
						_monsters.Add(all[i]);
					}
				}
			}

			while (_dots.Count < _monsters.Count)
			{
				VisualElement dot = new VisualElement();
				dot.AddToClassList("field-room__dot");
				dot.pickingMode = PickingMode.Ignore;
				_room.Insert(_room.IndexOf(_hero), dot);
				_dots.Add(dot);
			}

			for (int i = 0; i < _dots.Count; i++)
			{
				VisualElement dot = _dots[i];
				if (i >= _monsters.Count)
				{
					dot.style.display = DisplayStyle.None;
					continue;
				}

				Vector2 p = toPercent(_monsters[i].CachedPos);
				dot.style.display = DisplayStyle.Flex;
				dot.style.left = Length.Percent(p.x);
				dot.style.top = Length.Percent(p.y);
			}
		}

		// 월드 좌표 → 방 바닥 위 비율(%). UI 는 y 가 아래로 자란다.
		private Vector2 toPercent(Vector2 world)
		{
			Vector2 min = _shownRoom.WorldMin;
			float size = _shownRoom.WorldSize;
			float x = Mathf.Clamp01((world.x - min.x) / size) * 100f;
			float y = (1f - Mathf.Clamp01((world.y - min.y) / size)) * 100f;
			return new Vector2(x, y);
		}
	}
}
