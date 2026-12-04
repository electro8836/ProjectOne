using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Network;
using ProjectOne.Reward;
using ProjectOne.Shared;

namespace ProjectOne.UI
{
	// 필드 전체 지도 (UIPrefab_FieldMapScreen, 월드진행 설계 8.2). 레이아웃은 UIToolkit/Screens/FieldMap/FieldMapScreen.uxml.
	//
	// 필드에서 미니맵 확장 버튼·메뉴 지도 버튼이 연다(UIManager.OpenMapScreenAsync 가 필드면 이 화면으로 보낸다).
	// 목표: 가 본 방에서 이어진 방만 알려 주고, 길과 내용물은 숨긴다.
	//   방문한 방 : 이름 · Lv · 보상 아이콘 · 권장 전투력 · (클리어면 체크)
	//   발견한 방 : 방문한 방과 문으로 이어진 방 — "?" + 잠김 표시
	//   그 외     : 빈 칸 (최종 방도 발견 전에는 보이지 않는다)
	// 가 본 방을 누르면 바로 순간이동한다(조우 중·지금 방은 반응하지 않는다).
	// 위에는 층 진행도(클리어한 방 비율)와 완주 보상 버튼 — 100% 면 층마다 1회 받는다.
	// 네비게이션 바까지 덮는 전체 화면이다 — 닫기는 제목 판의 X.
	public sealed class FieldMapScreen : ToolkitScreen
	{
		private sealed class Cell
		{
			public VisualElement root;
			public Table_FieldRoom.Row room;
		}

		private readonly List<Cell> _cells = new List<Cell>(25);
		private readonly List<Table_FieldRoom.Row> _rooms = new List<Table_FieldRoom.Row>(16);
		private readonly List<GrantedReward> _granted = new List<GrantedReward>();

		private Label _title;
		private VisualElement _grid;
		private VisualElement _progressFill;
		private Label _progressText;
		private Button _floorReward;
		private Label _floorRewardText;

		private int _fieldId;
		private bool _rewardRequesting;

		public override bool HidesNavigationBar
		{
			get { return true; }
		}

		protected override void OnBind(VisualElement root)
		{
			_title = root.Q<Label>("title");
			_grid = root.Q("grid");
			_progressFill = root.Q("progress-fill");
			_progressText = root.Q<Label>("progress-text");
			_floorReward = root.Q<Button>("floor-reward");
			_floorRewardText = root.Q<Label>("floor-reward-text");

			root.Q<Button>("close").clicked += onCloseClicked;
			_floorReward.clicked += onFloorRewardClicked;

			EventManager.Instance.Subscribe<FieldProgressChangedEvent>(onProgressChanged);
		}

		protected override void OnDestroy()
		{
			if (IsBound == true)
			{
				EventManager.Instance.Unsubscribe<FieldProgressChangedEvent>(onProgressChanged);
			}

			base.OnDestroy();
		}

		public override UniTask OnOpenAsync(CancellationToken ct)
		{
			_fieldId = FieldProgress.GetCurrentFieldId();
			Table_Field.Row field = Table_Field.Get(_fieldId);
			_title.text = (field != null) ? field.Name + " " + field.Order.ToString() + "층" : "지도";

			buildGrid();
			refreshAll();
			return UniTask.CompletedTask;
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

		private void refreshAll()
		{
			refreshProgress();

			int current = FieldDirector.HasInstance == true ? FieldDirector.Instance.CurrentRoomId : 0;
			for (int i = 0; i < _cells.Count; i++)
			{
				drawCell(_cells[i], current);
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
			root.RemoveFromClassList("sfx-click");

			Table_FieldRoom.Row room = cell.room;
			if (room == null)
			{
				return;
			}

			FieldRoomState state = FieldProgress.GetState(room.ID);
			if (FieldProgress.IsVisited(room.ID) == true)
			{
				root.AddToClassList("field-map-cell--visited");
				root.EnableInClassList("field-map-cell--side", room.RoomType == FieldRoomType.Side);
				root.EnableInClassList("field-map-cell--cleared", state == FieldRoomState.Cleared);
				root.EnableInClassList("field-map-cell--current", room.ID == currentRoomId);
				root.EnableInClassList("sfx-click", room.ID != currentRoomId);

				addLabel(root, "field-map-cell__name", room.Name);
				addLabel(root, "field-map-cell__level", "Lv." + room.MonsterLevel.ToString());
				addElement(root, "field-map-cell__reward");
				if (state == FieldRoomState.Cleared)
				{
					addElement(root, "field-map-cell__check");
				}

				VisualElement power = addElement(root, "field-map-cell__power");
				addElement(power, "field-map-cell__power-icon");
				addLabel(power, "field-map-cell__power-text", room.RecommendedPower.ToString("N0"));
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
			_floorRewardText.text = (rewarded == true) ? "완료" : (complete == true ? "받기" : "보상");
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
			refreshProgress();
			NetworkManager.Instance.RequestFieldFloorReward(_fieldId, onFloorRewardResponse);
		}

		private void onFloorRewardResponse(bool success, FieldFloorRewardResponse data, string error)
		{
			_rewardRequesting = false;
			if (this == null)
			{
				return;
			}

			if (success == false || data == null)
			{
				Debug.LogWarning($"[FieldMapScreen] 층 완주 보상 거절: {error}");
				refreshProgress();
				return;
			}

			_granted.Clear();
			RewardGranter.FromServer(data.rewards, data.equipments, _granted);
			RewardGranter.ApplyAll(_granted, true);
			FieldProgress.TryClaimFloorReward(_fieldId);
			refreshProgress();
			UIManager.Instance.ShowRewardPopupAsync(_granted, CancellationToken.None).Forget();
		}

		// ── 입력 · 이벤트 ─────────────────────────────────────────────

		// 가 본 방이면 바로 순간이동한다. 갈 수 없는 칸은 반응하지 않는다.
		private void onCellClicked(ClickEvent e)
		{
			VisualElement target = e.currentTarget as VisualElement;
			Cell cell = (target != null) ? target.userData as Cell : null;
			if (cell == null || cell.room == null || FieldDirector.HasInstance == false)
			{
				return;
			}

			FieldDirector director = FieldDirector.Instance;
			if (director.CanTeleport(cell.room.ID) == false)
			{
				return;
			}

			director.TeleportTo(cell.room.ID);
			UIManager.Instance.CloseWindowAsync().Forget();
		}

		private void onCloseClicked()
		{
			UIManager.Instance.CloseWindowAsync().Forget();
		}

		private void onProgressChanged(FieldProgressChangedEvent e)
		{
			refreshAll();
		}
	}
}
