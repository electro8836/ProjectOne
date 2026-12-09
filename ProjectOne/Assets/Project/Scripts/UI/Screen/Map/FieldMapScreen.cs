using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Event;
using ProjectOne.Field;

namespace ProjectOne.UI
{
	// 필드 전체 지도 (UIPrefab_FieldMapScreen, 월드진행 설계 8.2). 레이아웃은 UIToolkit/Screens/FieldMap/FieldMapScreen.uxml.
	//
	// 필드에서 미니맵 확장 버튼·메뉴 지도 버튼이 연다(UIManager.OpenMapScreenAsync 가 필드면 이 화면으로 보낸다).
	// 층 진행도 · 격자는 FieldMapPanel 이 그린다. 방을 누르면 방 정보 시트(RoomInfoSheet)가 뜨고 [이동]으로 순간이동한다.
	// 네비게이션 바까지 덮는 전체 화면이다 — 닫기는 제목 판의 X.
	public sealed class FieldMapScreen : ToolkitScreen
	{
		[SerializeField] private ItemGradeColorTable _gradeColors;	// 등급 색상 SO — 의뢰 등급 색

		private readonly ToolkitIconLoader _icons = new ToolkitIconLoader();
		private Label _title;
		private FieldMapPanel _panel;
		private RoomInfoSheet _sheet;

		public override bool HidesNavigationBar
		{
			get { return true; }
		}

		protected override void OnBind(VisualElement root)
		{
			_title = root.Q<Label>("title");
			_panel = new FieldMapPanel(root);
			_panel.GradeColors = _gradeColors;
			_panel.OnRoomClicked += onRoomClicked;
			_sheet = new RoomInfoSheet(root.Q(className: "field-map__body"), _gradeColors, _icons, this.GetCancellationTokenOnDestroy());
			_sheet.OnMoveClicked += onMoveClicked;
			_sheet.OnClosed += onSheetClosed;

			root.Q<Button>("close").clicked += onCloseClicked;

			EventManager.Instance.Subscribe<FieldProgressChangedEvent>(onProgressChanged);
			EventManager.Instance.Subscribe<MercenaryChangedEvent>(onMercenaryChanged);
		}

		protected override void OnDestroy()
		{
			if (IsBound == true)
			{
				EventManager.Instance.Unsubscribe<FieldProgressChangedEvent>(onProgressChanged);
				EventManager.Instance.Unsubscribe<MercenaryChangedEvent>(onMercenaryChanged);
				_panel.OnRoomClicked -= onRoomClicked;
				_panel.Dispose();
				_sheet.OnMoveClicked -= onMoveClicked;
				_sheet.OnClosed -= onSheetClosed;
				_icons.ReleaseAll();
			}

			base.OnDestroy();
		}

		public override UniTask OnOpenAsync(CancellationToken ct)
		{
			int fieldId = FieldProgress.GetCurrentFieldId();
			Table_Field.Row field = Table_Field.Get(fieldId);
			_title.text = (field != null) ? field.Name + " " + field.Order.ToString() + "층" : "지도";

			_sheet.Close();
			_panel.SetField(fieldId);
			return UniTask.CompletedTask;
		}

		// ── 입력 · 이벤트 ─────────────────────────────────────────────

		// 방 칸 → 방 정보 시트(월드진행 설계 8.4)
		private void onRoomClicked(int roomId)
		{
			_panel.SelectedRoomId = roomId;
			_sheet.Show(roomId);
		}

		private void onSheetClosed()
		{
			_panel.SelectedRoomId = 0;
		}

		// 시트의 [이동] — 지금 층 안의 순간이동. 갈 수 없으면 시트가 버튼을 꺼 둔다.
		private void onMoveClicked(int roomId)
		{
			if (FieldDirector.HasInstance == false)
			{
				return;
			}

			FieldDirector director = FieldDirector.Instance;
			if (director.CanTeleport(roomId) == false)
			{
				return;
			}

			director.TeleportTo(roomId);
			UIManager.Instance.CloseWindowAsync().Forget();
		}

		private void onCloseClicked()
		{
			UIManager.Instance.CloseWindowAsync().Forget();
		}

		private void onProgressChanged(FieldProgressChangedEvent e)
		{
			refresh();
		}

		private void onMercenaryChanged(MercenaryChangedEvent e)
		{
			refresh();
		}

		private void refresh()
		{
			_panel.Refresh();
			if (_sheet.IsOpen == true)
			{
				_sheet.Refresh();
			}
		}
	}
}
