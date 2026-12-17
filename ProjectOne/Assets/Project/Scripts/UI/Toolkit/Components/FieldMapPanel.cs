using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Field;
using ProjectOne.Network;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.UserData;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 층 지도 판 — 층 진행도 · 완주 보상 버튼 + 층 지도 (월드진행 설계 8.2). 모양은 UIToolkit/Components/FieldMap.uss.
	// 전체 지도(FieldMapScreen)와 월드 탭(WorldScreen)이 같이 쓴다. 부모에서 progress-fill · progress-text · floor-reward ·
	// floor-reward-text · grid-area · grid 를 찾는다.
	//
	// 층의 방 배치와 연결(문으로 이어진 두 방 사이 선)은 처음부터 모두 그린다. 방이 없는 자리는 비워 둔다(격자를 그리지 않는다).
	//   방문한 방 : 이름 · Lv · 보상 아이콘 · 권장 전투력 · (클리어면 체크)
	//   발견한 방 : 방문한 방과 문으로 이어진 방 — "?" + 잠김 표시. NPC 방은 NPC 아이콘 + 방 이름
	//   그 외     : 윤곽만 — 어떤 방인지는 숨긴다
	// 메인 퀘스트가 가리키는 방은 방문했거나 발견했으면 금빛 테로 강조한다.
	// 지도 전체는 grid-area 가운데에 꼭 맞게 배율을 건다 — 층마다 방 수 · 배치(음수 좌표 포함)가 달라도 같은 자리에 들어간다.
	// 열린 층의 시작 방은 가 보지 않았어도 방문한 방처럼 보인다 — 그 층의 입구다.
	// 오늘의 변이 방은 "변이" + 위험도 점(클리어 전이면 흐리게).
	// 정예 방은 "정예" 표시, 받은 의뢰가 걸린 방은 등급 색 의뢰 표시(종류 첫 글자)를 그린다(계급 설계 5장).
	// 들어갈 수 있는 칸(IsEnterable)을 누르면 OnRoomClicked(방 ID) — 소유 화면이 방 정보 시트를 띄운다.
	public sealed class FieldMapPanel
	{
		private sealed class Cell
		{
			public VisualElement root;
			public Table_FieldRoom.Row room;
			public Table_FieldRoom.Row east;		// 동쪽 문으로 이어진 방 — 선을 이 칸이 그린다
			public Table_FieldRoom.Row south;		// 남쪽 문으로 이어진 방
		}

		private readonly List<Cell> _cells = new List<Cell>(25);
		private readonly List<Table_FieldRoom.Row> _rooms = new List<Table_FieldRoom.Row>(16);
		private readonly List<GrantedReward> _granted = new List<GrantedReward>();

		private readonly VisualElement _gridArea;
		private readonly VisualElement _grid;
		private readonly VisualElement _progressFill;
		private readonly Label _progressText;
		private readonly Button _floorReward;
		private readonly Label _floorRewardText;

		private int _fieldId;
		private int _rewardFieldId;
		private bool _rewardRequesting;
		private bool _disposed;

		private int _selectedRoomId;

		private Vector2 _fitArea;		// 마지막으로 배율을 건 (남은 자리 폭, 높이) — 바뀔 때만 다시 건다
		private Vector2 _fitGrid;

		public event Action<int> OnRoomClicked;

		// 의뢰 표시 색 — 소유 화면이 넘긴다. 없으면 흰색.
		public ItemGradeColorTable GradeColors { get; set; }

		// 방 정보 시트가 보여 주는 방 — 칸에 선택 표시를 한다. 0 이면 없음.
		public int SelectedRoomId
		{
			get { return _selectedRoomId; }
			set
			{
				if (_selectedRoomId == value)
				{
					return;
				}

				_selectedRoomId = value;
				Refresh();
			}
		}

		public FieldMapPanel(VisualElement root)
		{
			_gridArea = root.Q("grid-area");
			_grid = root.Q("grid");
			_gridArea.RegisterCallback<GeometryChangedEvent>(onGridGeometryChanged);
			_grid.RegisterCallback<GeometryChangedEvent>(onGridGeometryChanged);
			_progressFill = root.Q("progress-fill");
			_progressText = root.Q<Label>("progress-text");
			_floorReward = root.Q<Button>("floor-reward");
			_floorRewardText = root.Q<Label>("floor-reward-text");
			_floorReward.clicked += onFloorRewardClicked;
		}

		public void Dispose()
		{
			_disposed = true;
			_floorReward.clicked -= onFloorRewardClicked;
			_gridArea.UnregisterCallback<GeometryChangedEvent>(onGridGeometryChanged);
			_grid.UnregisterCallback<GeometryChangedEvent>(onGridGeometryChanged);
		}

		// 보여 줄 층을 바꾼다 — 격자를 다시 만든다.
		public void SetField(int fieldId)
		{
			_fieldId = fieldId;
			buildGrid();
			Refresh();
		}

		public void Refresh()
		{
			refreshProgress();

			int current = FieldDirector.HasInstance == true ? FieldDirector.Instance.CurrentRoomId : 0;
			int questRoom = Account.Instance.Quests.GetTargetRoomId();
			for (int i = 0; i < _cells.Count; i++)
			{
				drawCell(_cells[i], current, questRoom);
			}
		}

		// 지도에서 눌러 들어갈 수 있는 방 — 방문한 방, 또는 열린 층의 시작 방
		public static bool IsEnterable(Table_FieldRoom.Row room)
		{
			if (room == null)
			{
				return false;
			}

			if (FieldProgress.IsVisited(room.ID) == true)
			{
				return true;
			}

			return room.RoomType == FieldRoomType.Start && FieldProgress.GetState(room.ID) != FieldRoomState.Locked;
		}

		// ── 격자 ──────────────────────────────────────────────────────

		// 층의 방 배치 범위(최소~최대 좌표)만큼 칸을 만든다. 위가 북쪽(Y 가 큰 줄)이다. 방이 없는 자리는 빈 칸이다.
		private void buildGrid()
		{
			_grid.Clear();
			_cells.Clear();
			_rooms.Clear();

			int minX = int.MaxValue;
			int minY = int.MaxValue;
			int maxX = int.MinValue;
			int maxY = int.MinValue;
			Dictionary<int, Table_FieldRoom.Row>.Enumerator e = Table_FieldRoom.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_FieldRoom.Row row = e.Current.Value;
				if (row.FieldID != _fieldId)
				{
					continue;
				}

				_rooms.Add(row);
				minX = Mathf.Min(minX, row.X);
				minY = Mathf.Min(minY, row.Y);
				maxX = Mathf.Max(maxX, row.X);
				maxY = Mathf.Max(maxY, row.Y);
			}

			if (_rooms.Count == 0)
			{
				return;
			}

			for (int y = maxY; y >= minY; y--)
			{
				VisualElement line = new VisualElement();
				line.AddToClassList("field-map__line");
				line.pickingMode = PickingMode.Ignore;
				_grid.Add(line);

				for (int x = minX; x <= maxX; x++)
				{
					Cell cell = new Cell();
					cell.room = FieldRoomRules.FindRoom(_fieldId, x, y);
					cell.root = new VisualElement();
					cell.root.AddToClassList("field-map-cell");
					cell.root.userData = cell;
					if (cell.room != null)
					{
						cell.east = FieldRoomRules.GetNeighbor(cell.room, FieldRoomRules.DoorEast);
						cell.south = FieldRoomRules.GetNeighbor(cell.room, FieldRoomRules.DoorSouth);
						cell.root.RegisterCallback<ClickEvent>(onCellClicked);
					}
					else
					{
						cell.root.AddToClassList("field-map-cell--empty");
						cell.root.pickingMode = PickingMode.Ignore;
					}

					line.Add(cell.root);
					_cells.Add(cell);
				}
			}
		}

		private void drawCell(Cell cell, int currentRoomId, int questRoomId)
		{
			VisualElement root = cell.root;
			root.Clear();
			root.RemoveFromClassList("field-map-cell--visited");
			root.RemoveFromClassList("field-map-cell--side");
			root.RemoveFromClassList("field-map-cell--cleared");
			root.RemoveFromClassList("field-map-cell--found");
			root.RemoveFromClassList("field-map-cell--npc");
			root.RemoveFromClassList("field-map-cell--quest");
			root.RemoveFromClassList("field-map-cell--current");
			root.RemoveFromClassList("field-map-cell--selected");
			root.RemoveFromClassList("sfx-click");

			Table_FieldRoom.Row room = cell.room;
			if (room == null)
			{
				return;
			}

			drawLinks(cell);

			FieldRoomState state = FieldProgress.GetState(room.ID);
			bool enterable = IsEnterable(room);
			bool discovered = enterable == false && isDiscovered(room) == true;
			root.EnableInClassList("field-map-cell--quest", room.ID == questRoomId && (enterable == true || discovered == true));

			// NPC 방은 발견하면 바로 어떤 방인지 보인다 — NPC 아이콘 + 방 이름 (설계 3.4)
			if (room.RoomType == FieldRoomType.Npc && (enterable == true || discovered == true))
			{
				root.AddToClassList(enterable == true ? "field-map-cell--visited" : "field-map-cell--found");
				root.AddToClassList("field-map-cell--npc");
				root.EnableInClassList("field-map-cell--current", room.ID == currentRoomId);
				root.EnableInClassList("sfx-click", enterable == true && room.ID != currentRoomId);
				root.EnableInClassList("field-map-cell--selected", room.ID == _selectedRoomId);
				addElement(root, "field-map-cell__npc-icon");
				addLabel(root, "field-map-cell__npc-name", Loc.Get(room.Name));
				if (state == FieldRoomState.Locked)
				{
					addElement(root, "field-map-cell__lock");
				}

				return;
			}

			if (enterable == true)
			{
				root.AddToClassList("field-map-cell--visited");
				root.EnableInClassList("field-map-cell--side", room.RoomType == FieldRoomType.Side);
				root.EnableInClassList("field-map-cell--cleared", state == FieldRoomState.Cleared);
				root.EnableInClassList("field-map-cell--current", room.ID == currentRoomId);
				root.EnableInClassList("sfx-click", room.ID != currentRoomId);
				root.EnableInClassList("field-map-cell--selected", room.ID == _selectedRoomId);

				addLabel(root, "field-map-cell__name", Loc.Get(room.Name));
				addLabel(root, "field-map-cell__level", "Lv." + room.MonsterLevel.ToString());
				addElement(root, "field-map-cell__reward");
				if (state == FieldRoomState.Cleared)
				{
					addElement(root, "field-map-cell__check");
				}

				VisualElement power = addElement(root, "field-map-cell__power");
				addElement(power, "field-map-cell__power-icon");
				addLabel(power, "field-map-cell__power-text", room.RecommendedPower.ToString("N0"));
				drawMarks(root, room);
				return;
			}

			if (discovered == true)
			{
				root.AddToClassList("field-map-cell--found");
				addLabel(root, "field-map-cell__mark", "?");
				if (state == FieldRoomState.Locked)
				{
					addElement(root, "field-map-cell__lock");
				}
			}
		}

		// 동 · 남 이웃과의 연결선 — 이어진 두 방을 모두 방문했으면 밝게. 선은 이웃 칸 아래로 들어가 칸 사이만 보인다.
		private void drawLinks(Cell cell)
		{
			if (cell.east != null)
			{
				VisualElement link = addElement(cell.root, "field-map-cell__link");
				link.AddToClassList("field-map-cell__link--east");
				link.EnableInClassList("field-map-cell__link--known", isLinkKnown(cell.room, cell.east));
			}

			if (cell.south != null)
			{
				VisualElement link = addElement(cell.root, "field-map-cell__link");
				link.AddToClassList("field-map-cell__link--south");
				link.EnableInClassList("field-map-cell__link--known", isLinkKnown(cell.room, cell.south));
			}
		}

		private static bool isLinkKnown(Table_FieldRoom.Row a, Table_FieldRoom.Row b)
		{
			return IsEnterable(a) == true && IsEnterable(b) == true;
		}

		// 지도는 칸 크기 그대로 만들고, 남은 자리 가운데에 꼭 맞게 배율을 건다.
		private void onGridGeometryChanged(GeometryChangedEvent e)
		{
			Rect area = _gridArea.contentRect;
			Rect grid = _grid.layout;
			Vector2 areaSize = new Vector2(area.width, area.height);
			Vector2 gridSize = new Vector2(grid.width, grid.height);
			if (gridSize.x <= 0f || gridSize.y <= 0f || areaSize.x <= 0f || areaSize.y <= 0f)
			{
				return;
			}

			if ((areaSize - _fitArea).sqrMagnitude < 0.25f && (gridSize - _fitGrid).sqrMagnitude < 0.25f)
			{
				return;
			}

			_fitArea = areaSize;
			_fitGrid = gridSize;
			float scale = Mathf.Min(areaSize.x / gridSize.x, areaSize.y / gridSize.y);
			_grid.style.left = (areaSize.x - gridSize.x) * 0.5f;
			_grid.style.top = (areaSize.y - gridSize.y) * 0.5f;
			_grid.style.scale = new Scale(new Vector3(scale, scale, 1f));
		}

		// 정예 방 표시 · 받은 의뢰 표시 (계급 설계 5장)
		private void drawMarks(VisualElement root, Table_FieldRoom.Row room)
		{
			if (ContractRules.IsEliteRoom(room) == true)
			{
				addLabel(root, "field-map-cell__elite", Loc.Get(Localization.Common_Elite));
			}

			// 오늘의 변이 + 위험도 점. 클리어 전 방은 흐리게(클리어 후 적용, 설계 4.7)
			RoomMutation mutation = FieldProgress.GetMutation(room);
			if (mutation != null)
			{
				VisualElement badge = addElement(root, "field-map-cell__mutation");
				badge.EnableInClassList("field-map-cell__mutation--pending", FieldProgress.GetState(room.ID) != FieldRoomState.Cleared);
				addLabel(badge, "field-map-cell__mutation-text", Loc.Get(Localization.Room_Mutation));
				RoomMutationView.BuildPips(addElement(badge, "field-map-cell__mutation-pips"), mutation.risk);
			}

			int slot = Account.Instance.Mercenary.FindAcceptedSlot(room.ID);
			ContractSlotDto contract = Account.Instance.Mercenary.GetSlot(slot);
			Table_Contract.Row row = (contract != null) ? Table_Contract.Get(contract.contractId) : null;
			if (row == null)
			{
				return;
			}

			string kind = ContractRowView.FormatKind(row.TargetType);
			Label mark = new Label(kind.Length > 0 ? kind.Substring(0, 1) : string.Empty);
			mark.AddToClassList("field-map-cell__contract");
			mark.EnableInClassList("field-map-cell__contract--done", ContractRules.IsComplete(contract));
			mark.pickingMode = PickingMode.Ignore;
			ContractRowView.SetBorderColor(mark, ContractRowView.GetGradeColor(GradeColors, row.Grade));
			root.Add(mark);
		}

		// 방문한 방과 문으로 이어진 안 가 본 방
		private bool isDiscovered(Table_FieldRoom.Row room)
		{
			for (int i = 0; i < _rooms.Count; i++)
			{
				Table_FieldRoom.Row other = _rooms[i];
				if (FieldProgress.IsVisited(other.ID) == true && FieldRoomRules.IsConnected(room, other) == true)
				{
					return true;
				}
			}

			return false;
		}

		private static VisualElement addElement(VisualElement parent, string className)
		{
			VisualElement element = new VisualElement();
			element.AddToClassList(className);
			element.pickingMode = PickingMode.Ignore;
			parent.Add(element);
			return element;
		}

		private static void addLabel(VisualElement parent, string className, string text)
		{
			Label label = new Label(text);
			label.AddToClassList(className);
			label.pickingMode = PickingMode.Ignore;
			parent.Add(label);
		}

		private void onCellClicked(ClickEvent e)
		{
			VisualElement target = e.currentTarget as VisualElement;
			Cell cell = (target != null) ? target.userData as Cell : null;
			if (cell == null || IsEnterable(cell.room) == false)
			{
				return;
			}

			if (OnRoomClicked != null)
			{
				OnRoomClicked(cell.room.ID);
			}
		}

		// ── 층 진행도 · 완주 보상 ──────────────────────────────────────

		private void refreshProgress()
		{
			FieldProgress.GetFloorProgress(_fieldId, out int cleared, out int total);
			float ratio = (total > 0) ? (float)cleared / total : 0f;
			_progressFill.style.width = Length.Percent(ratio * 100f);
			_progressText.text = Mathf.FloorToInt(ratio * 100f).ToString() + "%";

			bool complete = total > 0 && cleared >= total;
			bool rewarded = FieldProgress.IsFloorRewarded(_fieldId);
			bool claimable = complete == true && rewarded == false && _rewardRequesting == false;
			_floorReward.SetEnabled(claimable);
			_floorReward.EnableInClassList("btn--on", claimable);
			_floorRewardText.text = (rewarded == true) ? Loc.Get(Localization.Common_Done) : (complete == true ? Loc.Get(Localization.Common_Claim) : Loc.Get(Localization.Common_Reward));
		}

		private void onFloorRewardClicked()
		{
			Table_Field.Row field = Table_Field.Get(_fieldId);
			if (field == null || _rewardRequesting == true)
			{
				return;
			}

			if (NetworkManager.Instance.IsLoggedIn == false)
			{
				if (FieldProgress.TryClaimFloorReward(_fieldId) == false)
				{
					return;
				}

				_granted.Clear();
				RewardGranter.Grant(field.CompleteRewardGroupID, RewardContext.None, _granted);
				UIManager.Instance.ShowRewardPopupAsync(_granted, CancellationToken.None).Forget();
				return;
			}

			_rewardRequesting = true;
			_rewardFieldId = _fieldId;
			refreshProgress();
			NetworkManager.Instance.RequestFieldFloorReward(_fieldId, onFloorRewardResponse);
		}

		// 응답을 기다리는 사이 월드 탭에서 다른 층으로 바꿨을 수 있다 — 완주 표시는 요청한 층에 남긴다.
		private void onFloorRewardResponse(bool success, FieldFloorRewardResponse data, string error)
		{
			_rewardRequesting = false;
			if (_disposed == true)
			{
				return;
			}

			if (success == false || data == null)
			{
				Debug.LogWarning($"[FieldMapPanel] 층 완주 보상 거절: {error}");
				refreshProgress();
				return;
			}

			_granted.Clear();
			RewardGranter.FromServer(data.rewards, data.equipments, _granted);
			RewardGranter.ApplyAll(_granted, true);
			FieldProgress.TryClaimFloorReward(_rewardFieldId);
			refreshProgress();
			UIManager.Instance.ShowRewardPopupAsync(_granted, CancellationToken.None).Forget();
		}
	}
}
