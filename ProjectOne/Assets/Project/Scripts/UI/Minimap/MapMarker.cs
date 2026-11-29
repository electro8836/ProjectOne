using UnityEngine;

namespace ProjectOne.UI
{
	public enum MapMarkerKind
	{
		Npc,
		Custom
	}

	// 지도 위 표시 하나 — 미니맵과 지도 화면이 같은 목록을 쓴다.
	public sealed class MapMarker
	{
		public MapMarkerKind Kind;
		public Vector2 Position;
		public string Icon;
		public string Label;
	}
}
