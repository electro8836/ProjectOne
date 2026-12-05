using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Event;
using ProjectOne.Field;

namespace ProjectOne.UI
{
	// 필드 전체 지도 (UIPrefab_FieldMapScreen, 월드진행 설계 8.2). 레이아웃은 UIToolkit/Screens/FieldMap/FieldMapScreen.uxml.
	//
	// 필드에서 미니맵 확장 버튼·메뉴 지도 버튼이 연다(UIManager.OpenMapScreenAsync 가 필드면 이 화면으로 보낸다).
	// 층 진행도 · 격자는 FieldMapPanel 이 그린다. 가 본 방을 누르면 바로 순간이동한다(조우 중·지금 방은 반응하지 않는다).
	// 네비게이션 바까지 덮는 전체 화면이다 — 닫기는 제목 판의 X.
	public sealed class FieldMapScreen : ToolkitScreen
	{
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
			_panel.OnRoomClicked += onRoomClicked;

			root.Q<Button>("close").clicked += onCloseClicked;

			EventManager.Instance.Subscribe<FieldProgressChangedEvent>(onProgressChanged);
		}

		protected override void OnDestroy()
		{
			if (IsBound == true)
			{
				EventManager.Instance.Unsubscribe<FieldProgressChangedEvent>(onProgressChanged);
				_panel.OnRoomClicked -= onRoomClicked;
				_panel.Dispose();
			}

			base.OnDestroy();
		}

		public override UniTask OnOpenAsync(CancellationToken ct)
		{
			int fieldId = FieldProgress.GetCurrentFieldId();
			Table_Field.Row field = Table_Field.Get(fieldId);
			_title.text = (field != null) ? field.Name + " " + field.Order.ToString() + "층" : "지도";

			_panel.SetField(fieldId);
			return UniTask.CompletedTask;
		}

		// ── 입력 · 이벤트 ─────────────────────────────────────────────

		// 가 본 방이면 바로 순간이동한다. 갈 수 없으면 반응하지 않는다.
		private void onRoomClicked(int roomId)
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
			_panel.Refresh();
		}
	}
}
