using System.Collections.Generic;
using UnityEngine;
using EDT;
using ProjectOne.Map;
using ProjectOne.Quests;
using ProjectOne.UserData;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 지금 맵의 지도 표시 목록을 맵 프리팹 데이터에서 모은다. 몬스터는 표시하지 않는다.
	//
	// - NPC: NpcSpawn 테이블이 지목한 NpcSpawnPoint. 퀘스트 등장 조건에 맞는 것만.
	// - 그 밖의 오브젝트: MinimapMarker 를 붙인 것.
	public static class MapMarkerCollector
	{
		private const string NpcIcon = "btn_icon_talk_1";

		private static readonly List<int> _mapIds = new List<int>();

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

		private static void collectNpcs(List<MapMarker> buffer)
		{
			if (Account.Instance.Quests == null)
			{
				return;
			}

			int cleared = Account.Instance.Quests.ClearedQuestId;
			MapManager.Instance.CollectLoadedMapIds(_mapIds);
			for (int m = 0; m < _mapIds.Count; m++)
			{
				collectNpcsOfMap(_mapIds[m], MapManager.Instance.GetNpcSpawnPoints(_mapIds[m]), cleared, buffer);
			}
		}

		// 맵 하나의 NPC — 퀘스트 등장 조건에 맞는 것만.
		private static void collectNpcsOfMap(int mapId, IReadOnlyList<NpcSpawnPoint> points, int cleared, List<MapMarker> buffer)
		{
			IReadOnlyList<Table_NpcSpawn.Row> spawns = QuestCatalog.GetSpawnsOfMap(mapId);
			for (int i = 0; i < spawns.Count; i++)
			{
				Table_NpcSpawn.Row row = spawns[i];
				if (QuestCatalog.IsSpawnActive(row, cleared) == false)
				{
					continue;
				}

				NpcSpawnPoint point = findNpcPoint(points, row.SpawnPointID);
				Table_Npc.Row npc = Table_Npc.Get(row.NpcID);
				if (point == null || npc == null)
				{
					continue;
				}

				MapMarker marker = new MapMarker();
				marker.Kind = MapMarkerKind.Npc;
				marker.Position = point.Position;
				marker.Icon = npcIcon(npc.NpcType);
				marker.Label = npc.Title != Localization.None ? Loc.Get(npc.Title) : Loc.Get(npc.Name);
				buffer.Add(marker);
			}
		}

		private static NpcSpawnPoint findNpcPoint(IReadOnlyList<NpcSpawnPoint> points, int spawnPointId)
		{
			for (int i = 0; i < points.Count; i++)
			{
				if (points[i] != null && points[i].SpawnPointId == spawnPointId)
				{
					return points[i];
				}
			}

			return null;
		}

		private static string npcIcon(NpcType type)
		{
			switch (type)
			{
				case NpcType.Shop:
					return "btn_icon_store_1";
				case NpcType.Blacksmith:
					return "btn_icon_anvil";
				case NpcType.Storage:
					return "btn_icon_chest_1";
				case NpcType.Portal:
					return "btn_icon_cyclone";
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
