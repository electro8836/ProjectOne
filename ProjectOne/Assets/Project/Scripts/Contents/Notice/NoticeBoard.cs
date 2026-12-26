using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using BackEnd;
using Cysharp.Threading.Tasks;
using LitJson;
using UnityEngine;
using UnityEngine.Networking;
using ProjectOne.Event;
using ProjectOne.Network;
using ProjectOne.Utils;

namespace ProjectOne.Notice
{
	// 공지 · 이벤트 한 건. 공지와 이벤트가 같은 모양을 쓴다.
	public sealed class NoticeEntry
	{
		public string Id;
		public string Title;
		public string Body;
		public string LinkUrl;
		public string LinkButtonName;	// 비어 있으면 [바로가기]
		public string ImageUrl;			// 이벤트 배너 — 공지는 비어 있다
		public DateTime PostedUtc;

		public bool HasLink
		{
			get { return string.IsNullOrEmpty(LinkUrl) == false; }
		}
	}

	// 뒤끝 공지(Notice) · 이벤트(Event)를 클라가 직접 읽는다 (뒤끝서버시스템 설계 7장 "공지 · 이벤트").
	// 보상이 없는 안내라 펑션을 거치지 않는다. 로그인 뒤에만 조회된다.
	//
	// 기기 기록(PlayerPrefs)
	//   본 공지          : 본문을 연 공지 ID 들. 목록을 새로 읽을 때 목록에 없는 ID 는 지운다
	//   오늘 하루 보지 않기 : 갱신일(DailyReset) + 그날 고른 이벤트 ID 들. 날이 바뀌면 통째로 비운다
	public static class NoticeBoard
	{
		private const int ListLimit = 10;
		// 콘솔에 올린 그림은 S3 버킷 upload-console.thebackend.io 에 있다. 문서의 http://upload-console.thebackend.io/{키} 는
		// HTTP 라 막히고(앱은 HTTP 를 허용하지 않는다), 같은 이름의 HTTPS 는 버킷 이름에 점이 있어 인증서가 맞지 않는다 — 경로 방식 주소로 받는다.
		private const string ImageHost = "https://s3.ap-northeast-2.amazonaws.com/upload-console.thebackend.io";

		private const string SeenKey = "NoticeSeen";
		private const string HiddenKey = "EventHidden";
		private const char ListSeparator = '|';
		private const string PublicFlag = "y";

		private static readonly List<NoticeEntry> _notices = new List<NoticeEntry>();
		private static readonly List<NoticeEntry> _events = new List<NoticeEntry>();
		private static readonly List<string> _seen = new List<string>();
		private static readonly List<string> _hidden = new List<string>();
		private static readonly Dictionary<string, Texture2D> _images = new Dictionary<string, Texture2D>();

		// _hidden 을 고른 갱신일
		private static int _hiddenDay;

		private static bool _recordsLoaded;

		// 최신순. 공개 · 기간 안의 것만.
		public static IReadOnlyList<NoticeEntry> Notices
		{
			get { return _notices; }
		}

		public static IReadOnlyList<NoticeEntry> Events
		{
			get { return _events; }
		}

		public static bool HasUnseen
		{
			get
			{
				for (int i = 0; i < _notices.Count; i++)
				{
					if (IsSeen(_notices[i].Id) == false)
					{
						return true;
					}
				}

				return false;
			}
		}

		// 공지 · 이벤트를 다시 읽는다. 둘 중 하나라도 실패하면 false — 실패한 쪽은 이전 목록을 그대로 둔다.
		public static async UniTask<bool> RefreshAsync(CancellationToken ct)
		{
			if (LocalBackend.IsActive == true)
			{
				return true;
			}

			ensureRecordsLoaded();

			BackendReturnObject noticeBro = await BackndQuery.RunAsync<int>(Backend.Notice.NoticeListV2, ListLimit, ct);
			bool noticeOk = noticeBro.IsSuccess() && parseRows(noticeBro, false, _notices);
			if (noticeOk == true)
			{
				pruneSeen();
			}
			else
			{
				Debug.LogWarning($"[NoticeBoard] 공지 조회 실패: {noticeBro.GetStatusCode()} {noticeBro.GetMessage()}");
			}

			BackendReturnObject eventBro = await BackndQuery.RunAsync<int>(Backend.Event.EventListV2, ListLimit, ct);
			bool eventOk = eventBro.IsSuccess() && parseRows(eventBro, true, _events);
			if (eventOk == false)
			{
				Debug.LogWarning($"[NoticeBoard] 이벤트 조회 실패: {eventBro.GetStatusCode()} {eventBro.GetMessage()}");
			}

			EventManager.Instance.Publish(new NoticeChangedEvent(HasUnseen));
			return noticeOk && eventOk;
		}

		// ── 본 공지 ───────────────────────────────────────────────────

		public static bool IsSeen(string id)
		{
			ensureRecordsLoaded();
			return _seen.Contains(id);
		}

		public static void MarkSeen(string id)
		{
			ensureRecordsLoaded();
			if (_seen.Contains(id) == true)
			{
				return;
			}

			_seen.Add(id);
			saveSeen();
			EventManager.Instance.Publish(new NoticeChangedEvent(HasUnseen));
		}

		// ── 오늘 하루 보지 않기 ───────────────────────────────────────

		public static bool IsHiddenToday(string id)
		{
			ensureRecordsLoaded();
			return _hiddenDay == DailyReset.GetResetDay() && _hidden.Contains(id);
		}

		public static void HideToday(string id)
		{
			ensureRecordsLoaded();
			int today = DailyReset.GetResetDay();
			if (_hiddenDay != today)
			{
				_hidden.Clear();
				_hiddenDay = today;
			}

			if (_hidden.Contains(id) == false)
			{
				_hidden.Add(id);
			}

			PlayerPrefs.SetString(HiddenKey, _hiddenDay.ToString() + ListSeparator + string.Join(ListSeparator, _hidden));
			PlayerPrefs.Save();
		}

		// ── 배너 이미지 ───────────────────────────────────────────────

		// 앱이 켜져 있는 동안 기억한다. 받지 못하면 null.
		public static async UniTask<Texture2D> LoadImageAsync(string url, CancellationToken ct)
		{
			Texture2D cached;
			if (_images.TryGetValue(url, out cached) == true)
			{
				return cached;
			}

			// 응답 오류를 예외로 받지 않으려고 완료를 직접 기다린다 — 실패는 result 로 본다.
			// 읽기용 CPU 사본은 두지 않는다 — 앱이 켜져 있는 동안 캐시하므로 메모리가 두 배로 든다.
			using (UnityWebRequest request = UnityWebRequestTexture.GetTexture(url, true))
			{
				UnityWebRequestAsyncOperation operation = request.SendWebRequest();
				while (operation.isDone == false)
				{
					bool cancelled = await UniTask.Yield(PlayerLoopTiming.Update, ct).SuppressCancellationThrow();
					if (cancelled == true)
					{
						return null;
					}
				}

				if (request.result != UnityWebRequest.Result.Success)
				{
					Debug.LogWarning($"[NoticeBoard] 배너 이미지를 받지 못했다: {url} — {request.error}");
					return null;
				}

				Texture2D texture = DownloadHandlerTexture.GetContent(request);
				_images[url] = texture;
				return texture;
			}
		}

		// ── 응답 읽기 ─────────────────────────────────────────────────

		// rows 를 읽어 공개 · 기간 안의 것만 최신순으로 담는다. 칸은 content 안을 먼저 보고, 없으면 행에서 찾는다.
		// rows 가 없으면 false — 목록을 비우지 않는다(비우면 본 공지 기록까지 지워진다).
		private static bool parseRows(BackendReturnObject bro, bool isEvent, List<NoticeEntry> into)
		{
			JsonData json = bro.GetReturnValuetoJSON();
			if (json == null || json.ContainsKey("rows") == false)
			{
				Debug.LogWarning($"[NoticeBoard] 목록 응답을 읽을 수 없다: {bro.GetReturnValue()}");
				return false;
			}

			into.Clear();

			DateTime nowUtc = DateTime.UtcNow;
			JsonData rows = json["rows"];
			for (int i = 0; i < rows.Count; i++)
			{
				JsonData row = rows[i];
				JsonData content = (row.ContainsKey("content") == true && row["content"].IsObject == true) ? row["content"] : null;

				string isPublic = readString(row, null, "isPublic");
				if (string.IsNullOrEmpty(isPublic) == false && isPublic != PublicFlag)
				{
					continue;
				}

				if (isEvent == true && isInPeriod(row, nowUtc) == false)
				{
					continue;
				}

				NoticeEntry entry = new NoticeEntry();
				entry.Id = readString(row, null, "uuid");
				entry.Title = readString(row, content, "title");
				if (string.IsNullOrEmpty(entry.Title) == true)
				{
					entry.Title = readString(row, null, isEvent ? "eventTitle" : "noticeTitle");
				}

				entry.Body = readString(row, content, "content");
				entry.LinkUrl = readString(row, content, "linkUrl");
				entry.LinkButtonName = readString(row, content, "linkButtonName");
				entry.ImageUrl = isEvent ? toImageUrl(readString(row, content, "popUpImageKey")) : string.Empty;
				entry.PostedUtc = parseUtc(readString(row, null, "inDate"));

				if (string.IsNullOrEmpty(entry.Id) == true)
				{
					continue;
				}

				int insertAt = 0;
				while (insertAt < into.Count && into[insertAt].PostedUtc >= entry.PostedUtc)
				{
					insertAt++;
				}

				into.Insert(insertAt, entry);
			}

			return true;
		}

		// 기간 칸이 없거나 읽을 수 없으면 기간 안으로 본다 — 콘솔이 내린 글은 목록에 오지 않는다.
		private static bool isInPeriod(JsonData row, DateTime nowUtc)
		{
			string start = readString(row, null, "startDate");
			string end = readString(row, null, "endDate");
			if (string.IsNullOrEmpty(start) == false && parseUtc(start) > nowUtc)
			{
				return false;
			}

			if (string.IsNullOrEmpty(end) == false && parseUtc(end) < nowUtc)
			{
				return false;
			}

			return true;
		}

		private static string readString(JsonData row, JsonData content, string key)
		{
			if (content != null && content.ContainsKey(key) == true && content[key] != null)
			{
				return content[key].ToString();
			}

			if (row.ContainsKey(key) == true && row[key] != null)
			{
				return row[key].ToString();
			}

			return string.Empty;
		}

		private static DateTime parseUtc(string text)
		{
			DateTime value;
			if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out value) == true)
			{
				return value;
			}

			return DateTime.MinValue;
		}

		private static string toImageUrl(string key)
		{
			if (string.IsNullOrEmpty(key) == true)
			{
				return string.Empty;
			}

			if (key.StartsWith("http") == true)
			{
				return key;
			}

			return key.StartsWith("/") ? ImageHost + key : ImageHost + "/" + key;
		}

		// ── 기기 기록 ─────────────────────────────────────────────────

		private static void ensureRecordsLoaded()
		{
			if (_recordsLoaded == true)
			{
				return;
			}

			_recordsLoaded = true;

			string[] seen = PlayerPrefs.GetString(SeenKey, string.Empty).Split(ListSeparator, StringSplitOptions.RemoveEmptyEntries);
			for (int i = 0; i < seen.Length; i++)
			{
				_seen.Add(seen[i]);
			}

			// 첫 칸이 갱신일, 나머지가 이벤트 ID
			string[] hidden = PlayerPrefs.GetString(HiddenKey, string.Empty).Split(ListSeparator, StringSplitOptions.RemoveEmptyEntries);
			if (hidden.Length > 0 && int.TryParse(hidden[0], out _hiddenDay) == true)
			{
				for (int i = 1; i < hidden.Length; i++)
				{
					_hidden.Add(hidden[i]);
				}
			}
		}

		// 콘솔에서 내린 공지의 기록은 지운다 — 기록이 끝없이 늘지 않게.
		private static void pruneSeen()
		{
			bool removed = false;
			for (int i = _seen.Count - 1; i >= 0; i--)
			{
				if (containsId(_notices, _seen[i]) == false)
				{
					_seen.RemoveAt(i);
					removed = true;
				}
			}

			if (removed == true)
			{
				saveSeen();
			}
		}

		private static bool containsId(List<NoticeEntry> list, string id)
		{
			for (int i = 0; i < list.Count; i++)
			{
				if (list[i].Id == id)
				{
					return true;
				}
			}

			return false;
		}

		private static void saveSeen()
		{
			PlayerPrefs.SetString(SeenKey, string.Join(ListSeparator, _seen));
			PlayerPrefs.Save();
		}
	}
}
