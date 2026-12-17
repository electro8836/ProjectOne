using System.Collections.Generic;
using UnityEngine;
using EDT;
using ProjectOne.Map;
using ProjectOne.Npcs;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 지금 맵의 지도 표시 목록을 맵 프리팹 데이터에서 모은다. 몬스터는 표시하지 않는다.
	//
	// - NPC: 지금 켜진 방에 서 있는 NPC (NpcUnit.Active).
	// - 그 밖의 오브젝트: MinimapMarker 를 붙인 것.
	public static class MapMarkerCollector
	{
		private const string NpcIcon = "btn_icon_talk_1";

		// 지금 맵의 지도 이미지. 맵이 없거나 아직 굽지 않은 맵이면 null.
		public static MinimapImage FindCurrentImage()
		{
			if (MapManager.HasInstance == false)
			{
				return null;
			}

			TilemapGrid grid = MapManager.Instance.Current;
			if (grid == null)
			{
				return null;
			}

			return grid.GetComponent<MinimapImage>();
		}

		public static void Collect(MinimapImage image, List<MapMarker> buffer)
		{
			buffer.Clear();
			if (image == null)
			{
				return;
			}

			collectNpcs(buffer);
			collectCustom(image, buffer);
		}

		// ── 수집 ──────────────────────────────────────────────────────

		// 꺼진 방의 NPC 는 목록에서 빠져 있다 — 지금 방과 이어진 방까지만 켜 둔다.
		private static void collectNpcs(List<MapMarker> buffer)
		{
			IReadOnlyList<NpcUnit> npcs = NpcUnit.Active;
			for (int i = 0; i < npcs.Count; i++)
			{
				Table_Npc.Row npc = npcs[i].Row;
				if (npc == null)
				{
					continue;
				}

				MapMarker marker = new MapMarker();
				marker.Kind = MapMarkerKind.Npc;
				marker.Position = npcs[i].transform.position;
				marker.Icon = npcIcon(npc.NpcType);
				marker.Label = npc.Title != Localization.None ? Loc.Get(npc.Title) : Loc.Get(npc.Name);
				buffer.Add(marker);
			}
		}

		private static string npcIcon(NpcType type)
		{
			switch (type)
			{
				case NpcType.Shop:
					return "btn_icon_store_1";
				case NpcType.Blacksmith:
				case NpcType.Artisan:
					return "btn_icon_anvil";
				default:
					return NpcIcon;
			}
		}

		private static void collectCustom(MinimapImage image, List<MapMarker> buffer)
		{
			MinimapMarker[] customs = image.GetComponentsInChildren<MinimapMarker>(false);
			for (int i = 0; i < customs.Length; i++)
			{
				MapMarker marker = new MapMarker();
				marker.Kind = MapMarkerKind.Custom;
				marker.Position = customs[i].Position;
				marker.Icon = customs[i].Icon;
				marker.Label = customs[i].Label;
				buffer.Add(marker);
			}
		}
	}
}
