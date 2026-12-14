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
	// 층 지도 판 — 층 진행도 · 완주 보상 버튼 + 층 격자 (월드진행 설계 8.2). 모양은 UIToolkit/Components/FieldMap.uss.
	// 전체 지도(FieldMapScreen)와 월드 탭(WorldScreen)이 같이 쓴다. 부모에서 progress-fill · progress-text · floor-reward ·
	// floor-reward-text · grid 를 찾는다.
	//
	//   방문한 방 : 이름 · Lv · 보상 아이콘 · 권장 전투력 · (클리어면 체크)
	//   발견한 방 : 방문한 방과 문으로 이어진 방 — "?" + 잠김 표시
	//   그 외     : 빈 칸 (최종 방도 발견 전에는 보이지 않는다)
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
		}

		private readonly List<Cell> _cells = new List<Cell>(25);
		private readonly List<Table_FieldRoom.Row> _rooms = new List<Table_FieldRoom.Row>(16);
		private readonly List<GrantedReward> _granted = new List<GrantedReward>();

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
			_grid = root.Q("grid");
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
			for (int i = 0; i < _cells.Count; i++)
			{
				drawCell(_cells[i], current);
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

		// 층의 방 배치 범위만큼 칸을 만든다. 위가 북쪽(Y 가 큰 줄)이다.
		private void buildGrid()
		{
			_grid.Clear();
			_cells.Clear();
			_rooms.Clear();

			int maxX = 0;
			int maxY = 0;
			Dictionary<int, Table_FieldRoom.Row>.Enumerator e = Table_FieldRoom.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_FieldRoom.Row row = e.Current.Value;
				if (row.FieldID != _fieldId)
				{
					continue;
				}

				_rooms.Add(row);
				maxX = Mathf.Max(maxX, row.X);
				maxY = Mathf.Max(maxY, row.Y);
			}

			for (int y = maxY; y >= 0; y--)
			{
				VisualElement line = new VisualElement();
				line.AddToClassList("field-map__line");
				_grid.Add(line);

				for (int x = 0; x <= maxX; x++)
				{
					Cell cell = new Cell();
					cell.room = FieldRoomRules.FindRoom(_fieldId, x, y);
					cell.root = new VisualElement();
					cell.root.AddToClassList("field-map-cell");
					cell.root.userData = cell;
					if (cell.room != null)
					{
						cell.root.RegisterCallback<ClickEvent>(onCellClicked);
					}

					line.Add(cell.root);
					_cells.Add(cell);
				}
			}
		}

		private void drawCell(Cell cell, int currentRoomId)
		{
			VisualElement root = cell.root;
			root.Clear();
			root.RemoveFromClassList("field-map-cell--visited");
			root.RemoveFromClassList("field-map-cell--side");
			root.RemoveFromClassList("field-map-cell--cleared");
			root.RemoveFromClassList("field-map-cell--found");
			root.RemoveFromClassList("field-map-cell--current");
			root.RemoveFromClassList("field-map-cell--selected");
			root.RemoveFromClassList("sfx-click");

			Table_FieldRoom.Row room = cell.room;
			if (room == null)
			{
				return;
			}

			FieldRoomState state = FieldProgress.GetState(room.ID);
			if (IsEnterable(room) == true)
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

			if (isDiscovered(room) == true)
			{
				root.AddToClassList("field-map-cell--found");
				addLabel(root, "field-map-cell__mark", "?");
				if (state == FieldRoomState.Locked)
				{
					addElement(root, "field-map-cell__lock");
				}
			}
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
