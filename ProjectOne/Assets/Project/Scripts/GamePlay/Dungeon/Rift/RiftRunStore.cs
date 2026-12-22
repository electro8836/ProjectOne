using System.IO;
using UnityEngine;
using ProjectOne.Shared;

namespace ProjectOne.Dungeon
{
	// 아직 정산하지 않은 균열 판을 기기에 남긴다 — 판 도중 앱이 꺼지거나 정산이 서버에 닿지 못해도
	// 다음 로그인(DataLoadState) 또는 다음 입장(WorldBossEntry)에서 그 정산 요청을 그대로 보낸다.
	//
	// 내용은 판 정산 요청 그대로다(연 상자 수 · 통로 처치 칸별 수 · 주운 드랍 번호). 서버는 판의 상자 수 · 처치 칸 규칙만 검사한다(균열 설계 9장).
	public static class RiftRunStore
	{
		[System.Serializable]
		private sealed class SaveData
		{
			public string userKey;
			public WorldBossSettleRequest request;
		}

		private static string filePath
		{
			get { return Path.Combine(Application.persistentDataPath, "rift_run.json"); }
		}

		// 쓰는 중인 파일. 바꿔치기하던 순간에 꺼지면 이것만 남는다.
		private static string tempPath
		{
			get { return filePath + ".tmp"; }
		}

		// 임시 파일에 다 쓴 뒤 바꿔치기한다. 첫 줄에 내용의 해시를 적어 덜 써진 파일을 가려낸다.
		public static void Save(string userKey, WorldBossSettleRequest request)
		{
			SaveData data = new SaveData();
			data.userKey = userKey;
			data.request = request;

			string json = JsonUtility.ToJson(data);
			File.WriteAllText(tempPath, Hash128.Compute(json) + "\n" + json);
			File.Delete(filePath);
			File.Move(tempPath, filePath);
		}

		// 그 계정의 기록만 돌려준다. 없으면 false.
		public static bool TryLoad(string userKey, out WorldBossSettleRequest request)
		{
			request = null;

			SaveData data = read(filePath);
			if (data == null)
			{
				data = read(tempPath);
			}

			if (data == null || data.userKey != userKey || data.request == null || data.request.runId <= 0)
			{
				return false;
			}

			request = data.request;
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
				Debug.LogWarning($"[RiftRunStore] 깨진 기록이라 읽지 않는다: {path}");
				return null;
			}

			return JsonUtility.FromJson<SaveData>(json);
		}
	}
}
