using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.U2D.Sprites;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Tilemaps;
using ProjectOne.Field;
using ProjectOne.Map;

namespace ProjectOne.EditorTools
{
	// 필드 방 프리펩 만들기 — Tools/fieldrooms/generate_field_rooms.py 가 낸 그림 · 배치(JSON)로
	// 지역의 타일 에셋과 방 프리펩을 다시 만든다 (맵시스템 설계 6.3).
	//
	// 문 · 포탈 · 셀 캐시 배선은 이미 있는 방 프리펩 하나를 틀로 쓴다.
	// 타일은 이름으로 찾아 그림만 갈아 끼우므로, 다시 만들어도 프리펩의 타일 참조가 유지된다.
	public static class FieldRoomBuilder
	{
		private const string LayoutFolder = "../Tools/fieldrooms";
		private const string ArtFolder = "Assets/Project/Art/Maps/Field/";
		private const string PrefabFolder = "Assets/Project/Prefabs/Maps/Field/";
		private const string TemplatePath = PrefabFolder + "MapPrefab_FieldRoom_10101.prefab";
		private const string PropLayer = "Obstacle";	// 바닥 위 · 유닛 그림자 아래 — 소품이 캐릭터를 가리지 않는다

		private const int DoorCorridorCells = 2;
		private const float CorridorPortalDepth = 1.03f;
		private const float SidePortalDrop = -0.3f;

		// 그림은 타일 32px = 0.32 이고 셀은 0.64 다
		private const float ArtScale = 2f;

		[System.Serializable]
		private class SpriteData
		{
			public string name;
			public int x;
			public int y;
			public int w;
			public int h;
			public bool prop;
		}

		[System.Serializable]
		private class CellData
		{
			public int x;
			public int y;
			public string t;
		}

		[System.Serializable]
		private class LayerData
		{
			public string name;
			public CellData[] cells;
		}

		[System.Serializable]
		private class PropData
		{
			public string t;
			public float x;
			public float y;
			public bool dark;
		}

		[System.Serializable]
		private class PointData
		{
			public float x;
			public float y;
		}

		[System.Serializable]
		private class RoomData
		{
			public int id;
			public int size;
			public int doors;
			public LayerData[] layers;
			public PropData[] props;
			public PointData[] spawns;
		}

		[System.Serializable]
		private class RegionData
		{
			public string name;
			public float[] outerTint;	// 방 바깥 소품에 입히는 어두운 색
			public SpriteData[] sprites;
			public RoomData[] rooms;
		}

		[MenuItem("Tools/Field/방 프리펩 만들기")]
		public static void BuildAll()
		{
			string[] files = Directory.GetFiles(Path.Combine(Application.dataPath, "..", LayoutFolder), "FieldRooms_*.json");
			int built = 0;
			for (int i = 0; i < files.Length; i++)
			{
				RegionData region = JsonUtility.FromJson<RegionData>(File.ReadAllText(files[i]));
				Dictionary<string, Sprite> sprites = importSprites(region);
				Dictionary<string, TileBase> tiles = buildTiles(region, sprites);
				Color outerTint = new Color(region.outerTint[0], region.outerTint[1], region.outerTint[2], 1f);
				for (int k = 0; k < region.rooms.Length; k++)
				{
					buildRoom(region.rooms[k], tiles, sprites, outerTint);
					built++;
				}
			}

			AssetDatabase.SaveAssets();
			Debug.Log($"[FieldRoomBuilder] 방 프리펩 {built}개를 만들었습니다.");
		}

		// ── 그림 · 타일 ─────────────────────────────────────────

		private static Dictionary<string, Sprite> importSprites(RegionData region)
		{
			string path = ArtFolder + "FieldTiles_" + region.name + ".png";
			AssetDatabase.ImportAsset(path);
			TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
			importer.textureType = TextureImporterType.Sprite;
			importer.spriteImportMode = SpriteImportMode.Multiple;
			importer.spritePixelsPerUnit = 100f;
			importer.filterMode = FilterMode.Point;
			importer.textureCompression = TextureImporterCompression.Uncompressed;
			importer.mipmapEnabled = false;
			importer.wrapMode = TextureWrapMode.Clamp;

			TextureImporterSettings settings = new TextureImporterSettings();
			importer.ReadTextureSettings(settings);
			settings.spriteMeshType = SpriteMeshType.FullRect;
			settings.spriteGenerateFallbackPhysicsShape = false;
			importer.SetTextureSettings(settings);

			SpriteDataProviderFactories factories = new SpriteDataProviderFactories();
			factories.Init();
			ISpriteEditorDataProvider provider = factories.GetSpriteEditorDataProviderFromObject(importer);
			provider.InitSpriteEditorDataProvider();

			// 같은 이름의 조각은 ID 를 이어받아 참조가 끊기지 않게 한다
			Dictionary<string, GUID> ids = new Dictionary<string, GUID>();
			SpriteRect[] old = provider.GetSpriteRects();
			for (int i = 0; i < old.Length; i++)
			{
				ids[old[i].name] = old[i].spriteID;
			}

			SpriteRect[] rects = new SpriteRect[region.sprites.Length];
			List<SpriteNameFileIdPair> names = new List<SpriteNameFileIdPair>();
			for (int i = 0; i < rects.Length; i++)
			{
				SpriteData data = region.sprites[i];
				SpriteRect rect = new SpriteRect();
				rect.name = data.name;
				rect.rect = new Rect(data.x, data.y, data.w, data.h);
				rect.alignment = data.prop == true ? SpriteAlignment.BottomCenter : SpriteAlignment.Center;
				rect.pivot = data.prop == true ? new Vector2(0.5f, 0f) : new Vector2(0.5f, 0.5f);
				rect.spriteID = ids.TryGetValue(data.name, out GUID id) == true ? id : GUID.Generate();
				rects[i] = rect;
				names.Add(new SpriteNameFileIdPair(rect.name, rect.spriteID));
			}

			provider.SetSpriteRects(rects);
			provider.GetDataProvider<ISpriteNameFileIdDataProvider>().SetNameFileIdPairs(names);
			provider.Apply();
			importer.SaveAndReimport();

			Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();
			Object[] assets = AssetDatabase.LoadAllAssetsAtPath(path);
			for (int i = 0; i < assets.Length; i++)
			{
				if (assets[i] is Sprite sprite)
				{
					sprites[sprite.name] = sprite;
				}
			}

			return sprites;
		}

		// 지역의 타일을 에셋 하나에 모은다 — 대표 타일 밑에 나머지를 하위 에셋으로 둔다
		private static Dictionary<string, TileBase> buildTiles(RegionData region, Dictionary<string, Sprite> sprites)
		{
			string path = ArtFolder + "FieldTiles_" + region.name + "_Tiles.asset";
			Dictionary<string, TileBase> tiles = new Dictionary<string, TileBase>();
			Object[] assets = AssetDatabase.LoadAllAssetsAtPath(path);
			for (int i = 0; i < assets.Length; i++)
			{
				if (assets[i] is Tile old)
				{
					tiles[old.name] = old;
				}
			}

			Tile main = AssetDatabase.LoadAssetAtPath<Tile>(path);
			if (main == null)
			{
				// 대표 에셋의 이름은 파일 이름을 따라가므로 배치에는 쓰지 않는다
				main = ScriptableObject.CreateInstance<Tile>();
				AssetDatabase.CreateAsset(main, path);
			}

			for (int i = 0; i < region.sprites.Length; i++)
			{
				SpriteData data = region.sprites[i];
				if (data.prop == true)
				{
					continue;
				}

				if (tiles.TryGetValue(data.name, out TileBase found) == false)
				{
					Tile created = ScriptableObject.CreateInstance<Tile>();
					created.name = data.name;
					AssetDatabase.AddObjectToAsset(created, main);
					tiles[data.name] = created;
					found = created;
				}

				Tile tile = (Tile)found;
				tile.sprite = sprites[data.name];
				tile.colliderType = Tile.ColliderType.None;
				EditorUtility.SetDirty(tile);
			}

			AssetDatabase.SaveAssets();
			return tiles;
		}

		// ── 방 ──────────────────────────────────────────────────

		private static void buildRoom(RoomData room, Dictionary<string, TileBase> tiles, Dictionary<string, Sprite> sprites, Color outerTint)
		{
			GameObject root = PrefabUtility.LoadPrefabContents(TemplatePath);
			string prefabName = "MapPrefab_FieldRoom_" + room.id;
			root.name = prefabName;

			Transform grid = root.transform.Find("Grid");
			Tilemap floor = grid.Find("Tilemap_Floor").GetComponent<Tilemap>();
			floor.color = Color.white;
			fill(prepareMap(grid, floor, "Tilemap_Outer", -1), room, "outer", tiles);
			fill(prepareMap(grid, floor, "Tilemap_Floor", 0), room, "floor", tiles);
			fill(prepareMap(grid, floor, "Tilemap_Cliff", 1), room, "cliff", tiles);
			fill(prepareMap(grid, floor, "Tilemap_Top", 2), room, "top", tiles);
			fill(prepareMap(grid, floor, "Tilemap_Path", 3), room, "path", tiles);
			fill(grid.Find("Tilemap_Wall").GetComponent<Tilemap>(), room, "wall", tiles);
			fill(grid.Find("Tilemap_Gate").GetComponent<Tilemap>(), room, "gate", tiles);

			Transform oldProps = grid.Find("Tilemap_Prop");
			if (oldProps != null)
			{
				Object.DestroyImmediate(oldProps.gameObject);
			}

			buildProps(root.transform, room, sprites, outerTint);
			buildDoors(root.GetComponent<FieldRoom>(), room);
			buildSpawns(root, room);

			SerializedObject so = new SerializedObject(root.GetComponent<FieldRoom>());
			so.FindProperty("_sizeCells").intValue = room.size;
			so.ApplyModifiedPropertiesWithoutUndo();

			PrefabUtility.SaveAsPrefabAsset(root, PrefabFolder + prefabName + ".prefab");
			PrefabUtility.UnloadPrefabContents(root);
		}

		private static Tilemap prepareMap(Transform grid, Tilemap source, string mapName, int order)
		{
			Transform found = grid.Find(mapName);
			if (found == null)
			{
				found = Object.Instantiate(source.gameObject, grid).transform;
				found.name = mapName;
			}

			found.GetComponent<TilemapRenderer>().sortingOrder = order;
			return found.GetComponent<Tilemap>();
		}

		private static void fill(Tilemap map, RoomData room, string layerName, Dictionary<string, TileBase> tiles)
		{
			map.ClearAllTiles();
			for (int i = 0; i < room.layers.Length; i++)
			{
				if (room.layers[i].name != layerName)
				{
					continue;
				}

				CellData[] cells = room.layers[i].cells;
				Vector3Int[] positions = new Vector3Int[cells.Length];
				TileBase[] values = new TileBase[cells.Length];
				for (int k = 0; k < cells.Length; k++)
				{
					positions[k] = new Vector3Int(cells[k].x, cells[k].y, 0);
					values[k] = tiles[cells[k].t];
				}

				map.SetTiles(positions, values);
			}

			map.CompressBounds();
		}

		private static void buildProps(Transform root, RoomData room, Dictionary<string, Sprite> sprites, Color outerTint)
		{
			Transform old = root.Find("Props");
			if (old != null)
			{
				Object.DestroyImmediate(old.gameObject);
			}

			Transform parent = new GameObject("Props").transform;
			parent.SetParent(root, false);
			Material material = root.GetComponentInChildren<TilemapRenderer>(true).sharedMaterial;

			// 배치는 뒤(위)에서 앞(아래) 순서로 온다 — 순서가 곧 정렬값이다
			for (int i = 0; i < room.props.Length; i++)
			{
				PropData data = room.props[i];
				GameObject go = new GameObject(data.t);
				go.transform.SetParent(parent, false);
				go.transform.localPosition = new Vector3(data.x * FieldRoom.CellSize, data.y * FieldRoom.CellSize, 0f);
				go.transform.localScale = new Vector3(ArtScale, ArtScale, 1f);
				SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
				renderer.sprite = sprites[data.t];
				renderer.sharedMaterial = material;
				renderer.sortingLayerName = PropLayer;
				renderer.sortingOrder = i;
				renderer.shadowCastingMode = ShadowCastingMode.Off;
				renderer.color = data.dark == true ? outerTint : Color.white;
			}
		}

		// 문은 네 변 모두 둔다. 방이 쓰는 문에만 통로 · 포탈이 있고, 나머지는 상태가 숨김이라 보이지 않는다.
		private static void buildDoors(FieldRoom room, RoomData data)
		{
			FieldDoor[] doors = room.Doors;
			Transform portal = null;
			for (int i = 0; i < doors.Length && portal == null; i++)
			{
				portal = doors[i].transform.Find("Portal");
			}

			portal = Object.Instantiate(portal.gameObject).transform;
			portal.gameObject.SetActive(true);
			float mid = data.size * 0.5f * FieldRoom.CellSize;
			float far = (data.size - 1) * FieldRoom.CellSize;
			for (int i = 0; i < doors.Length; i++)
			{
				FieldDoor door = doors[i];
				Vector2 outward = -door.Inward;
				Vector2 pos = new Vector2(mid, mid);
				if (outward.x != 0f)
				{
					pos.x = outward.x > 0f ? far : FieldRoom.CellSize;
				}
				else
				{
					pos.y = outward.y > 0f ? far : FieldRoom.CellSize;
				}

				door.transform.localPosition = pos;
				for (int c = door.transform.childCount - 1; c >= 0; c--)
				{
					Object.DestroyImmediate(door.transform.GetChild(c).gameObject);
				}

				bool used = (data.doors & door.Bit) != 0;
				ParticleSystem sheet = null;
				if (used == true)
				{
					Transform copy = Object.Instantiate(portal.gameObject, door.transform).transform;
					copy.name = "Portal";
					copy.localPosition = new Vector3(outward.x * CorridorPortalDepth, outward.y * CorridorPortalDepth + (outward.y > 0f ? 0f : SidePortalDrop), 0f);
					sheet = copy.GetComponentInChildren<ParticleSystem>(true);
				}

				SerializedObject so = new SerializedObject(door);
				so.FindProperty("_corridorCells").intValue = used == true ? DoorCorridorCells : 0;
				so.FindProperty("_width").floatValue = FieldRoom.CellSize * 2f;
				so.FindProperty("_openVisual").objectReferenceValue = null;
				so.FindProperty("_lockedVisual").objectReferenceValue = null;
				so.FindProperty("_portal").objectReferenceValue = sheet;
				so.ApplyModifiedPropertiesWithoutUndo();
			}

			Object.DestroyImmediate(portal.gameObject);
		}

		private static void buildSpawns(GameObject root, RoomData data)
		{
			Transform parent = root.transform.Find("SpawnPoints");
			for (int i = parent.childCount - 1; i >= 0; i--)
			{
				Object.DestroyImmediate(parent.GetChild(i).gameObject);
			}

			SerializedObject so = new SerializedObject(root.GetComponent<FieldRoom>());
			SerializedProperty list = so.FindProperty("_spawnPoints");
			list.arraySize = data.spawns.Length;
			for (int i = 0; i < data.spawns.Length; i++)
			{
				Transform point = new GameObject("Spawn_" + (i + 1)).transform;
				point.SetParent(parent, false);
				point.localPosition = new Vector3(data.spawns[i].x * FieldRoom.CellSize, data.spawns[i].y * FieldRoom.CellSize, 0f);
				list.GetArrayElementAtIndex(i).objectReferenceValue = point;
			}

			so.ApplyModifiedPropertiesWithoutUndo();
		}
	}
}
