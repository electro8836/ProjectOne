using UnityEngine;

namespace ProjectOne.UI
{
	// 안전 영역(노치·둥근 모서리·홈 막대)을 피할 여백 — UI 단위(기준 해상도 1080x1920)로 바꿔 들고 있다.
	// UIManager 가 매 프레임 Refresh 를 부르고, 화면들은 값이 바뀔 때만 Changed 를 받아 다시 맞춘다 (UI구조_설계.md 2.1).
	public static class SafeArea
	{
		private const float ReferenceWidth = 1080f;
		private const float ReferenceHeight = 1920f;

		private static Rect _area;
		private static int _screenWidth;
		private static int _screenHeight;

		public static event System.Action Changed;

		public static float Left { get; private set; }
		public static float Right { get; private set; }
		public static float Top { get; private set; }
		public static float Bottom { get; private set; }

		public static void Refresh()
		{
			Rect area = Screen.safeArea;
			if (area == _area && Screen.width == _screenWidth && Screen.height == _screenHeight)
			{
				return;
			}

			_area = area;
			_screenWidth = Screen.width;
			_screenHeight = Screen.height;

			// PanelSettings 의 Expand 와 같은 배율 — 좁은 쪽에 맞춘다.
			float scale = Mathf.Min(_screenWidth / ReferenceWidth, _screenHeight / ReferenceHeight);
			Left = area.xMin / scale;
			Right = (_screenWidth - area.xMax) / scale;
			Top = (_screenHeight - area.yMax) / scale;
			Bottom = area.yMin / scale;

			if (Changed != null)
			{
				Changed();
			}
		}
	}
}
