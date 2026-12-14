using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 필드 전체 지도 (UIPrefab_FieldMapScreen, 월드진행 설계 8.2). 레이아웃은 UIToolkit/Screens/FieldMap/FieldMapScreen.uxml.
	//
	// 필드에서 미니맵 확장 버튼·메뉴 지도 버튼이 연다(UIManager.OpenMapScreenAsync 가 필드면 이 화면으로 보낸다).
	// 층 진행도 · 격자는 FieldMapPanel 이 그린다. 방을 누르면 방 정보 팝업(RoomInfoPopup)이 뜨고 [이동]으로 순간이동한다.
	// 네비게이션 바까지 덮는 전체 화면이다 — 닫기는 제목 판의 X.
	public sealed class FieldMapScreen : ToolkitScreen
	{
		[SerializeField] private ItemGradeColorTable _gradeColors;	// 등급 색상 SO — 의뢰 등급 색

		private Label _title;
		private FieldMapPanel _panel;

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
			}

			base.OnDestroy();
		}

		public override UniTask OnOpenAsync(CancellationToken ct)
		{
			int fieldId = FieldProgress.GetCurrentFieldId();
			Table_Field.Row field = Table_Field.Get(fieldId);
			_title.text = (field != null) ? Loc.Format(Localization.Common_FieldFloor, Loc.Get(field.Name), field.Order) : Loc.Get(Localization.Common_Map);

			_panel.SetField(fieldId);
			return UniTask.CompletedTask;
		}

		// ── 입력 · 이벤트 ─────────────────────────────────────────────

		// 방 칸 → 방 정보 팝업(월드진행 설계 8.4). 떠 있는 동안 그 칸을 선택 표시한다.
		private void onRoomClicked(int roomId)
		{
			showRoomAsync(roomId).Forget();
		}

		private async UniTask showRoomAsync(int roomId)
		{
			_panel.SelectedRoomId = roomId;
			int target = await UIManager.Instance.ShowPopupAsync<RoomInfoPopup, int, int>(UIPopupId.RoomInfo, roomId, this.GetCancellationTokenOnDestroy());
			if (this == null)
			{
				return;
			}

			_panel.SelectedRoomId = 0;
			if (target != 0)
			{
				onMoveClicked(target);
			}
		}

		// 팝업의 [이동] — 지금 층 안의 순간이동. 갈 수 없으면 팝업이 버튼을 꺼 둔다.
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
		}
	}
}
