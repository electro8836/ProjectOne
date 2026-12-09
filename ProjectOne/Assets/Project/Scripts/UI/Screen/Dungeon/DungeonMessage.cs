using UnityEngine.UIElements;

namespace ProjectOne.UI
{
	// 던전 공용 메시지(UIPrefab_DungeonMessage, UI Toolkit) — 승급 시험의 통과·승급·실패를 화면 위 가운데에 띄운다.
	// 레이아웃은 UIToolkit/HUD/Dungeon/DungeonMessage.uxml.
	//
	// 던전 HUD 와 같은 수명이다 — UIManager.EnsureDungeonHudAsync 가 HUD 와 함께 만들고 ReleaseDungeonHud 가 함께 걷는다.
	// 떠 있는 동안 유지한다 — 디렉터가 서버 응답을 기다리는 동안 떠 있다.
	//
	// 배너는 하나다 — 종류마다 아이콘·장식 색만 바꾸고, 새 메시지가 오면 이전 것을 바로 덮는다.
	public class DungeonMessage : ToolkitScreen
	{
		private const string ShowClass = "dungeon-message--show";
		private const string BadClass = "dungeon-message--bad";

		private VisualElement _banner;
		private VisualElement _icon;
		private Label _text;
		private string _iconClass;

		protected override void OnBind(VisualElement root)
		{
			_banner = root.Q("banner");
			_icon = root.Q("icon");
			_text = root.Q<Label>("text");

			HideAll();
		}

		// ── 표시 ──────────────────────────────────────────────────────

		public void ShowClear(string text)
		{
			show(text, "picto-star", false);
		}

		public void ShowFailed(string text)
		{
			show(text, "picto-kill", true);
		}

		public void HideAll()
		{
			_banner.RemoveFromClassList(ShowClass);
		}

		// ── 내부 ──────────────────────────────────────────────────────

		private void show(string text, string iconClass, bool bad)
		{
			HideAll();

			if (_iconClass != null)
			{
				_icon.RemoveFromClassList(_iconClass);
			}

			_iconClass = iconClass;
			_icon.AddToClassList(iconClass);
			_banner.EnableInClassList(BadClass, bad);
			_text.text = text;
			_banner.AddToClassList(ShowClass);
		}
	}
}
