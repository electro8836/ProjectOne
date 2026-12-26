using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LocalServer
{
	// 계정 하나를 JSON 파일 하나로 저장한다. 요청은 하나씩만 처리하므로 잠금이 없다.
	public static class LocalStore
	{
		private static string _folder;
		private static string _account;
		private static JObject _root;
		private static bool _dirty;

		// 이번 요청이 쓴 저장소 호출 수 — 실제 뒤끝에서 "게임 정보 관리" 요금이 되는 호출이다.
		private static readonly Dictionary<string, int> _calls = new Dictionary<string, int>();

		public static string OwnerInDate
		{
			get { return "local-" + GamerId; }
		}

		public static string GamerId
		{
			get { return _root["gamerId"].ToString(); }
		}

		public static string Nickname
		{
			get { return _root["nickname"].ToString(); }
			set
			{
				_root["nickname"] = value;
				_dirty = true;
			}
		}

		// 실제 시각 + 배속 · 건너뛰기로 앞서간 시간
		public static DateTime UtcNow
		{
			get { return DateTime.UtcNow.AddMilliseconds(ClockOffsetMs); }
		}

		public static long ClockOffsetMs
		{
			get { return _root["clockOffsetMs"].Value<long>(); }
		}

		public static void SetFolder(string folder)
		{
			_folder = folder;
			Directory.CreateDirectory(folder);
		}

		// 계정 이름은 파일 이름이 된다 — 쓸 수 없는 글자가 있으면 거절한다.
		public static bool IsValidName(string account)
		{
			return string.IsNullOrEmpty(account) == false && account.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
		}

		// clockOffsetMs: 게임이 알려 주는 앞서간 시간. 시간이 뒤로 가지 않게 큰 쪽을 남긴다.
		public static void Begin(string account, long clockOffsetMs)
		{
			_calls.Clear();
			if (_root == null || _account != account)
			{
				_account = account;
				_root = File.Exists(getPath()) == true ? parse(File.ReadAllText(getPath())) : createRoot();
			}

			if (clockOffsetMs > ClockOffsetMs)
			{
				_root["clockOffsetMs"] = clockOffsetMs;
				_dirty = true;
			}
		}

		// 다음 로그인 때 시계를 앞으로 돌린다 — 지금 돌리면 접속 중인 정산이 앞선 시각을 마지막 접속으로 적어 방치 시간이 남지 않는다.
		public static void AddSkip(long skipMs)
		{
			_root["pendingSkipMs"] = getPendingSkip() + skipMs;
			_dirty = true;
		}

		public static void ApplySkip()
		{
			long skipMs = getPendingSkip();
			if (skipMs == 0)
			{
				return;
			}

			_root["clockOffsetMs"] = ClockOffsetMs + skipMs;
			_root["pendingSkipMs"] = 0;
			_dirty = true;
		}

		private static long getPendingSkip()
		{
			return _root["pendingSkipMs"]?.Value<long>() ?? 0;
		}

		// 바뀐 것이 있으면 파일에 쓴다. 쓰다가 꺼져도 앞 파일이 남도록 새 파일을 만든 뒤 바꿔치운다.
		public static void End()
		{
			if (_dirty == false)
			{
				return;
			}

			_dirty = false;
			string temp = getPath() + ".tmp";
			File.WriteAllText(temp, _root.ToString(Formatting.None));
			File.Move(temp, getPath(), true);
		}

		public static void Reset(string account)
		{
			_account = account;
			_root = createRoot();
			_dirty = true;
		}

		public static JObject GetRow(string table)
		{
			return tables()[table] as JObject;
		}

		public static void Insert(string table, JObject values)
		{
			JObject row = (JObject)values.DeepClone();
			row["owner_inDate"] = OwnerInDate;
			row["inDate"] = table;
			tables()[table] = row;
			_dirty = true;
		}

		public static bool Update(string table, JObject values)
		{
			JObject row = GetRow(table);
			if (row == null)
			{
				return false;
			}

			foreach (JProperty property in values.Properties())
			{
				row[property.Name] = property.Value.DeepClone();
			}

			_dirty = true;
			return true;
		}

		public static void CountCall(string kind)
		{
			_calls.TryGetValue(kind, out int count);
			_calls[kind] = count + 1;
		}

		public static Dictionary<string, int> Calls
		{
			get { return _calls; }
		}

		private static JObject tables()
		{
			return (JObject)_root["tables"];
		}

		private static JObject createRoot()
		{
			JObject root = new JObject();
			root["gamerId"] = Guid.NewGuid().ToString();
			root["nickname"] = string.Empty;
			root["clockOffsetMs"] = 0;
			root["tables"] = new JObject();
			return root;
		}

		private static JObject parse(string text)
		{
			JsonSerializerSettings settings = new JsonSerializerSettings();
			settings.DateParseHandling = DateParseHandling.None;
			return JsonConvert.DeserializeObject<JObject>(text, settings);
		}

		private static string getPath()
		{
			return Path.Combine(_folder, _account + ".json");
		}
	}
}
