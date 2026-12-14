using System.IO;
using UnityEngine;
using ProjectOne.Shared;

namespace ProjectOne.Field
{
	// 아직 서버에 정산되지 않은 처치를 기기에 남긴다 — 앱이 튕겨도 다음 로그인에서 이어 정산한다(DataLoadState).
	//
	// 내용을 고쳐도 얻을 것이 없다. 보상은 서버가 세션 시드로 다시 굴려 정하고, 처치 수도 서버가 경과 시간으로 막는다.
	public static class FieldKillStore
	{
		[System.Serializable]
		private sealed class SaveData
		{
			public string userKey;
			public long sessionSeed;
			public FieldKillBatchDto kills;
		}

		private static string filePath
		{
			get { return Path.Combine(Application.persistentDataPath, "field_kills.json"); }
		}

		// 쓰는 중인 파일. 바꿔치기하던 순간에 꺼지면 이것만 남는다.
		private static string tempPath
		{
			get { return filePath + ".tmp"; }
		}

		// 임시 파일에 다 쓴 뒤 바꿔치기한다 — 쓰는 도중에 꺼져도 이전 기록이 깨지지 않는다.
		// 첫 줄에 내용의 해시를 적어, 덜 써진 파일을 읽을 때 가려낸다.
		public static void Save(string userKey, long sessionSeed, FieldKillBatchDto kills)
		{
			SaveData data = new SaveData();
			data.userKey = userKey;
			data.sessionSeed = sessionSeed;
			data.kills = kills;

			string json = JsonUtility.ToJson(data);
			File.WriteAllText(tempPath, Hash128.Compute(json) + "\n" + json);
			File.Delete(filePath);
			File.Move(tempPath, filePath);
		}

		// 그 계정의 기록만 돌려준다. 없으면 false.
		public static bool TryLoad(string userKey, out long sessionSeed, out FieldKillBatchDto kills)
		{
			sessionSeed = 0;
			kills = null;

			SaveData data = read(filePath);
			if (data == null)
			{
				data = read(tempPath);
			}

			if (data == null || data.userKey != userKey || data.kills == null || data.kills.groupIndexes == null || data.kills.groupIndexes.Length == 0)
			{
				return false;
			}

			sessionSeed = data.sessionSeed;
			kills = data.kills;
			return true;
		}

		public static void Delete()
		{
			File.Delete(filePath);
			File.Delete(tempPath);
		}

		// 파일이 없거나 내용이 깨졌으면 null.
		private static SaveData read(string path)
		{
			if (File.Exists(path) == false)
			{
				return null;
			}

			string text = File.ReadAllText(path);
			int split = text.IndexOf('\n');
			string json = (split >= 0) ? text.Substring(split + 1) : string.Empty;
			if (split < 0 || text.Substring(0, split) != Hash128.Compute(json).ToString())
			{
				Debug.LogWarning($"[FieldKillStore] 깨진 기록이라 읽지 않는다: {path}");
				return null;
			}

			return JsonUtility.FromJson<SaveData>(json);
		}
	}
}
