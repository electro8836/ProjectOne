using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Currency;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Map;
using ProjectOne.Shared;

namespace ProjectOne.UI
{
	// 월드 탭 (UIPrefab_WorldScreen, 월드진행 설계 8.3). 레이아웃은 UIToolkit/Screens/World/WorldScreen.uxml.
	//
	// 네비게이션 바의 월드 탭이 연다 — 마을 · 필드 어디서나.
	//   위   : 층 선택 칩. 열리지 않은 층(시작 방이 잠긴 층)은 잠김이라 고를 수 없다.
	//   가운데: 고른 층의 지도 판(FieldMapPanel). 들어갈 수 있는 방을 누르면 그 방으로 간다.
	//   아래 : 월드의 제단 목록. 발견한 제단은 [이동] 으로 제단 방에 간다. 발견 전 제단은 "?".
	// 이동: 지금 층의 방이면 순간이동, 다른 층이거나 마을이면 그 층 씬을 다시 로드해 그 방에서 시작한다(설계 7.4).
	// 수호자 조우 · 제단 판 중에는 이동하지 않는다.
	public sealed class WorldScreen : ToolkitScreen
	{
		private sealed class AltarRow
		{
			public Table_FieldAltar.Row altar;
			public VisualElement root;
			public VisualElement icon;
			public Label mark;
			public Label name;
			public Label sub;
			public VisualElement seal;
			public Label sealText;
			public Button move;
		}

		[SerializeField] private EDT.Currency[] _headerCurrencies = { EDT.Currency.Gold, EDT.Currency.Dia };	// 제목 줄 재화 캡슐(최대 3)

		private readonly ToolkitIconLoader _icons = new ToolkitIconLoader();
		private readonly List<Table_Field.Row> _fields = new List<Table_Field.Row>();
		private readonly List<Button> _floorChips = new List<Button>();
		private readonly List<AltarRow> _altarRows = new List<AltarRow>();

		private HeaderCurrencyBar _currencyBar;
		private FieldMapPanel _panel;
		private ScrollView _floors;
		private ScrollView _altars;

		private int _worldId;
		private int _fieldId;

		protected override void OnBind(VisualElement root)
		{
			_floors = root.Q<ScrollView>("floors");
			_floors.AddManipulator(new ScrollDragManipulator(_floors));
			_altars = root.Q<ScrollView>("altars");
			_altars.AddManipulator(new ScrollDragManipulator(_altars));

			_panel = new FieldMapPanel(root);
			_panel.OnRoomClicked += onRoomClicked;

			_currencyBar = new HeaderCurrencyBar(root.Q("header-currencies"), _headerCurrencies, _icons, this.GetCancellationTokenOnDestroy());

			EventManager.Instance.Subscribe<FieldProgressChangedEvent>(onProgressChanged);
			EventManager.Instance.Subscribe<ResourceChangeEvent>(onResourceChanged);
		}

		protected override void OnDestroy()
		{
			if (IsBound == true)
			{
				EventManager.Instance.Unsubscribe<FieldProgressChangedEvent>(onProgressChanged);
				EventManager.Instance.Unsubscribe<ResourceChangeEvent>(onResourceChanged);
				_panel.OnRoomClicked -= onRoomClicked;
				_panel.Dispose();
				_currencyBar.Dispose();
			}

			_icons.ReleaseAll();
			base.OnDestroy();
		}

		public override UniTask OnOpenAsync(CancellationToken ct)
		{
			_worldId = FieldProgress.GetCurrentWorldId();
			buildFloors();
			buildAltars();

			selectField(initialFieldId());
			refreshAltars();
			return UniTask.CompletedTask;
		}

		// 처음 고를 층 — 지금 층, 마을이면 열린 층 중 가장 앞선 층
		private int initialFieldId()
		{
			int current = FieldProgress.GetCurrentFieldId();
			int last = (_fields.Count > 0) ? _fields[0].ID : 0;
			for (int i = 0; i < _fields.Count; i++)
			{
				if (_fields[i].ID == current)
				{
					return current;
				}

				if (FieldProgress.IsOpen(_fields[i]) == true)
				{
					last = _fields[i].ID;
				}
			}

			return last;
		}

		// ── 층 선택 ───────────────────────────────────────────────────

		private void buildFloors()
		{
			_floors.Clear();
			_floorChips.Clear();
			FieldProgress.CollectFields(_worldId, _fields);
			for (int i = 0; i < _fields.Count; i++)
			{
				Button chip = new Button();
				chip.AddToClassList("world-floor");
				chip.userData = i;
				chip.RegisterCallback<ClickEvent>(onFloorClicked);
				_floors.Add(chip);
				_floorChips.Add(chip);
			}
		}

		private void refreshFloors()
		{
			for (int i = 0; i < _fields.Count; i++)
			{
				Table_Field.Row field = _fields[i];
				Button chip = _floorChips[i];
				bool open = FieldProgress.IsOpen(field);
				string order = field.Order.ToString() + "층";
				chip.text = (open == true) ? field.Name + " " + order : order;
				chip.SetEnabled(open);
				chip.EnableInClassList("world-floor--selected", field.ID == _fieldId);
			}
		}

		private void selectField(int fieldId)
		{
			_fieldId = fieldId;
			_panel.SetField(fieldId);
			refreshFloors();
		}

		private void onFloorClicked(ClickEvent e)
		{
			VisualElement target = e.currentTarget as VisualElement;
			int index = (int)target.userData;
			Table_Field.Row field = _fields[index];
			if (field.ID == _fieldId || FieldProgress.IsOpen(field) == false)
			{
				return;
			}

			selectField(field.ID);
		}

		// ── 제단 목록 ─────────────────────────────────────────────────

		// 이 월드의 제단을 ID 순으로 — 종류마다 1개씩이다(설계 10.1).
		private void buildAltars()
		{
			_altars.Clear();
			_altarRows.Clear();

			Dictionary<int, Table_FieldAltar.Row>.Enumerator e = Table_FieldAltar.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_FieldAltar.Row altar = e.Current.Value;
				Table_FieldRoom.Row room = Table_FieldRoom.Get(altar.RoomID);
				Table_Field.Row field = (room != null) ? Table_Field.Get(room.FieldID) : null;
				if (field == null || field.WorldID != _worldId)
				{
					continue;
				}

				AltarRow row = new AltarRow();
				row.altar = altar;
				_altarRows.Add(row);
			}

			_altarRows.Sort(compareAltar);

			CancellationToken ct = this.GetCancellationTokenOnDestroy();
			for (int i = 0; i < _altarRows.Count; i++)
			{
				AltarRow row = _altarRows[i];
				row.root = addElement(_altars, "world-altar");

				VisualElement iconBox = addElement(row.root, "world-altar__icon-box");
				row.icon = addElement(iconBox, "world-altar__icon");
				row.mark = addLabel(iconBox, "world-altar__mark", "?");

				VisualElement info = addElement(row.root, "world-altar__info");
				row.name = addLabel(info, "world-altar__name", string.Empty);
				row.sub = addLabel(info, "world-altar__sub", string.Empty);

				row.seal = addElement(row.root, "world-altar__seal");
				VisualElement sealIcon = addElement(row.seal, "world-altar__seal-icon");
				row.sealText = addLabel(row.seal, "world-altar__seal-text", string.Empty);

				row.move = new Button();
				row.move.text = "이동";
				row.move.AddToClassList("btn");
				row.move.AddToClassList("btn--on");
				row.move.AddToClassList("world-altar__move");
				row.move.userData = row;
				row.move.RegisterCallback<ClickEvent>(onMoveClicked);
				row.root.Add(row.move);

				Table_Currency.Row seal = Table_Currency.Get(row.altar.ActivateCurrency);
				string address = (seal != null) ? seal.Icon : string.Empty;
				_icons.SetAsync(row.icon, address, ct).Forget();
				_icons.SetAsync(sealIcon, address, ct).Forget();
			}
		}

		private void refreshAltars()
		{
			int currentRoom = FieldDirector.HasInstance == true ? FieldDirector.Instance.CurrentRoomId : 0;
			for (int i = 0; i < _altarRows.Count; i++)
			{
				AltarRow row = _altarRows[i];
				Table_FieldAltar.Row altar = row.altar;
				bool found = FieldProgress.IsAltarDiscovered(altar.ID);

				row.root.EnableInClassList("world-altar--hidden", found == false);
				setVisible(row.icon, found);
				setVisible(row.mark, found == false);
				setVisible(row.sub, found);
				setVisible(row.seal, found);
				setVisible(row.move, found);
				if (found == false)
				{
					row.name.text = "발견하지 못한 제단";
					continue;
				}

				row.name.text = altar.Name;
				row.sub.text = floorName(altar.RoomID) + " · " + FieldProgress.GetAltarOpenStage(altar.ID).ToString() + " / " + FieldAltarRules.GetMaxStage(altar.ID).ToString() + "단계";
				row.sealText.text = "x" + CurrencyManager.Instance.GetAmount(altar.ActivateCurrency).ToString("N0");
				row.move.SetEnabled(altar.RoomID != currentRoom);
			}
		}

		private static string floorName(int roomId)
		{
			Table_FieldRoom.Row room = Table_FieldRoom.Get(roomId);
			Table_Field.Row field = (room != null) ? Table_Field.Get(room.FieldID) : null;
			return (field != null) ? field.Name + " " + field.Order.ToString() + "층" : string.Empty;
		}

		private static int compareAltar(AltarRow a, AltarRow b)
		{
			return a.altar.ID.CompareTo(b.altar.ID);
		}

		private void onMoveClicked(ClickEvent e)
		{
			VisualElement target = e.currentTarget as VisualElement;
			AltarRow row = (target != null) ? target.userData as AltarRow : null;
			if (row == null || FieldProgress.IsAltarDiscovered(row.altar.ID) == false)
			{
				return;
			}

			moveTo(row.altar.RoomID);
		}

		// ── 이동 ──────────────────────────────────────────────────────

		private void onRoomClicked(int roomId)
		{
			moveTo(roomId);
		}

		// 지금 층이면 순간이동, 아니면 그 층 씬을 다시 띄워 그 방에서 시작한다. 갈 수 없으면 반응하지 않는다.
		private void moveTo(int roomId)
		{
			Table_FieldRoom.Row room = Table_FieldRoom.Get(roomId);
			if (FieldMapPanel.IsEnterable(room) == false)
			{
				return;
			}

			if (FieldDirector.HasInstance == true)
			{
				FieldDirector director = FieldDirector.Instance;
				if (director.CurrentFieldId == room.FieldID)
				{
					if (director.CanTeleport(roomId) == false)
					{
						return;
					}

					director.TeleportTo(roomId);
					UIManager.Instance.CloseWindowAsync().Forget();
					return;
				}

				if (director.CanLeave == false)
				{
					return;
				}
			}

			MapNavigator.EnterField(room.FieldID, roomId);
			UIManager.Instance.CloseWindowAsync().Forget();
		}

		// ── 이벤트 · 도우미 ───────────────────────────────────────────

		private void onProgressChanged(FieldProgressChangedEvent e)
		{
			_panel.Refresh();
			refreshFloors();
			refreshAltars();
		}

		private void onResourceChanged(ResourceChangeEvent e)
		{
			for (int i = 0; i < _altarRows.Count; i++)
			{
				if (_altarRows[i].altar.ActivateCurrency == e.CurrencyType)
				{
					refreshAltars();
					return;
				}
			}
		}

		private static void setVisible(VisualElement element, bool visible)
		{
			element.style.display = (visible == true) ? DisplayStyle.Flex : DisplayStyle.None;
		}

		private static VisualElement addElement(VisualElement parent, string className)
		{
			VisualElement element = new VisualElement();
			element.AddToClassList(className);
			element.pickingMode = PickingMode.Ignore;
			parent.Add(element);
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
	}
}
