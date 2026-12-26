using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using LitJson;
using LocalServer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// 뒤끝 서버 SDK 의 대역 — 펑션 핸들러가 쓰는 만큼만 같은 이름으로 만들고, 저장소는 LocalStore(계정당 JSON 파일 1개)를 쓴다.
// 핸들러가 새 SDK 기능을 쓰면 로컬 서버 컴파일이 실패한다. 그때 여기에 더한다.
namespace BackEnd
{
	public enum PostType
	{
		Admin,
		Rank,
	}

	public sealed class Param
	{
		public readonly JObject Values = new JObject();

		public void Add(string key, object value)
		{
			Values[key] = (value != null) ? JToken.FromObject(value) : JValue.CreateNull();
		}
	}

	public sealed class Where
	{
		public readonly Dictionary<string, string> Conditions = new Dictionary<string, string>();

		public void Equal(string key, object value)
		{
			Conditions[key] = value.ToString();
		}
	}

	public sealed class TransactionValue
	{
		public string Table;
		public JObject Values;
		public bool IsInsert;

		public static TransactionValue SetUpdate(string table, Where where, Param param)
		{
			return create(table, param, false);
		}

		public static TransactionValue SetInsert(string table, Param param)
		{
			return create(table, param, true);
		}

		private static TransactionValue create(string table, Param param, bool isInsert)
		{
			TransactionValue value = new TransactionValue();
			value.Table = table;
			value.Values = param.Values;
			value.IsInsert = isInsert;
			return value;
		}
	}

	public sealed class PlayerDataTransactionRead
	{
		public readonly List<string> Tables = new List<string>();

		public void AddGetOtherLatestData(string table, string ownerInDate)
		{
			Tables.Add(table);
		}
	}

	// 모든 SDK 호출의 결과
	public sealed class BackendReturnObject
	{
		private readonly string _status;
		private readonly string _error;
		private readonly JToken _json;

		public BackendReturnObject(string status, string error, JToken json)
		{
			_status = status;
			_error = error;
			_json = json;
		}

		public static BackendReturnObject Ok(JToken json)
		{
			return new BackendReturnObject("200", string.Empty, json);
		}

		public static BackendReturnObject Fail(string status, string error)
		{
			return new BackendReturnObject(status, error, new JObject());
		}

		public bool IsSuccess()
		{
			return _status == "200";
		}

		public string GetStatusCode()
		{
			return _status;
		}

		public string GetErrorCode()
		{
			return _error;
		}

		public string GetMessage()
		{
			return _error;
		}

		public string GetReturnValue()
		{
			return _json.ToString(Formatting.None);
		}

		public string GetInDate()
		{
			return _json["inDate"].ToString();
		}

		public JsonData FlattenRows()
		{
			return JsonMapper.ToObject(GetReturnValue());
		}

		public JsonData GetFlattenJSON()
		{
			return JsonMapper.ToObject(GetReturnValue());
		}

		public List<Leaderboard.LeaderboardTableItem> GetLeaderboardTableList()
		{
			return _json.ToObject<List<Leaderboard.LeaderboardTableItem>>();
		}

		public List<Leaderboard.UserLeaderboardItem> GetUserLeaderboardList()
		{
			return _json.ToObject<List<Leaderboard.UserLeaderboardItem>>();
		}
	}

	public static class Backend
	{
		public static readonly GameDataApi GameData = new GameDataApi();
		public static readonly PlayerDataApi PlayerData = new PlayerDataApi();
		public static readonly MemberApi BMember = new MemberApi();
		public static readonly PostApi UPost = new PostApi();
		public static readonly Leaderboard.LeaderboardApi Leaderboard = new Leaderboard.LeaderboardApi();

		public static JsonData Content { get; private set; }

		public static void Initialize(ref Stream stream)
		{
			StreamReader reader = new StreamReader(stream, Encoding.UTF8);
			Content = JsonMapper.ToObject(reader.ReadToEnd());
		}

		public static bool HasKey(string key)
		{
			return Content != null && Content.ContainsKey(key);
		}

		public static Stream StringToStream(string text)
		{
			return new MemoryStream(Encoding.UTF8.GetBytes(text));
		}
	}

	public sealed class GameDataApi
	{
		public BackendReturnObject GetMyData(string table, Where where)
		{
			LocalStore.CountCall("조회");
			JArray rows = new JArray();
			JObject row = LocalStore.GetRow(table);
			if (row != null)
			{
				rows.Add(row);
			}

			return BackendReturnObject.Ok(rows);
		}

		// 로컬에는 내 계정 하나뿐이다 — 다른 유저를 찾으면 빈 결과다.
		public BackendReturnObject Get(string table, Where where, int limit)
		{
			string owner;
			if (where.Conditions.TryGetValue("owner_inDate", out owner) == true && owner != LocalStore.OwnerInDate)
			{
				LocalStore.CountCall("조회");
				return BackendReturnObject.Ok(new JArray());
			}

			return GetMyData(table, where);
		}

		public BackendReturnObject Insert(string table, Param param)
		{
			LocalStore.CountCall("삽입");
			LocalStore.Insert(table, param.Values);
			return BackendReturnObject.Ok(LocalStore.GetRow(table));
		}

		public BackendReturnObject Update(string table, Where where, Param param)
		{
			LocalStore.CountCall("수정");
			return LocalStore.Update(table, param.Values) == true
				? BackendReturnObject.Ok(new JObject())
				: BackendReturnObject.Fail("404", "NotFoundException");
		}

		// 하나라도 실패하면 아무것도 반영하지 않는다.
		public BackendReturnObject TransactionWriteV2(List<TransactionValue> values)
		{
			LocalStore.CountCall("트랜잭션");
			for (int i = 0; i < values.Count; i++)
			{
				if (values[i].IsInsert == false && LocalStore.GetRow(values[i].Table) == null)
				{
					return BackendReturnObject.Fail("404", "NotFoundException");
				}
			}

			for (int i = 0; i < values.Count; i++)
			{
				if (values[i].IsInsert == true)
				{
					LocalStore.Insert(values[i].Table, values[i].Values);
				}
				else
				{
					LocalStore.Update(values[i].Table, values[i].Values);
				}
			}

			return BackendReturnObject.Ok(new JObject());
		}
	}

	public sealed class PlayerDataApi
	{
		public BackendReturnObject TransactionRead(PlayerDataTransactionRead read)
		{
			LocalStore.CountCall("트랜잭션");
			JArray rows = new JArray();
			for (int i = 0; i < read.Tables.Count; i++)
			{
				JObject row = LocalStore.GetRow(read.Tables[i]);
				if (row == null)
				{
					return BackendReturnObject.Fail("404", "NotFoundException");
				}

				rows.Add(row);
			}

			JObject json = new JObject();
			json["Responses"] = rows;
			return BackendReturnObject.Ok(json);
		}
	}

	public sealed class MemberApi
	{
		public BackendReturnObject GetUserInfoV2()
		{
			JObject row = new JObject();
			row["gamerId"] = LocalStore.GamerId;
			row["nickname"] = LocalStore.Nickname;
			JObject json = new JObject();
			json["row"] = row;
			return BackendReturnObject.Ok(json);
		}

		public BackendReturnObject CreateNickname(string nickname)
		{
			LocalStore.Nickname = nickname;
			return BackendReturnObject.Ok(new JObject());
		}

		public BackendReturnObject UpdateNickname(string nickname)
		{
			return CreateNickname(nickname);
		}
	}

	// 우편은 비어 있다.
	public sealed class PostApi
	{
		public BackendReturnObject GetPostList(PostType type, int limit)
		{
			JObject json = new JObject();
			json["postList"] = new JArray();
			return BackendReturnObject.Ok(json);
		}

		public BackendReturnObject ReceivePostItemAll(PostType type)
		{
			return BackendReturnObject.Fail("404", "NotFoundException");
		}

		public BackendReturnObject ReceivePostItem(PostType type, string inDate)
		{
			return BackendReturnObject.Fail("404", "NotFoundException");
		}
	}
}

namespace BackEnd.Leaderboard
{
	public sealed class LeaderboardTableItem
	{
		public string title;
		public string uuid;
	}

	public sealed class UserLeaderboardItem
	{
		public string gamerInDate;
		public string nickname;
		public string rank;
		public string score;
	}

	public sealed class LeaderboardApi
	{
		public readonly UserApi User = new UserApi();
	}

	// 점수는 저장만 하고 순위표는 비워 둔다.
	public sealed class UserApi
	{
		public BackendReturnObject GetLeaderboards()
		{
			JArray list = new JArray();
			JObject item = new JObject();
			item["title"] = BackendFunction.RankOps.BattlePowerBoard;
			item["uuid"] = "local";
			list.Add(item);
			return BackendReturnObject.Ok(list);
		}

		public BackendReturnObject UpdateMyDataAndRefreshLeaderboard(string uuid, string table, string rowInDate, Param param)
		{
			return Backend.GameData.Update(table, new Where(), param);
		}

		public BackendReturnObject GetLeaderboard(string uuid, int limit, int offset)
		{
			return BackendReturnObject.Ok(new JArray());
		}

		public BackendReturnObject GetMyLeaderboard(string uuid, int gap)
		{
			return BackendReturnObject.Ok(new JArray());
		}
	}
}

// 핸들러가 쓰는 현재 시각을 로컬 서버의 시계로 바꾼다 — 같은 네임스페이스의 이름이 using System 보다 먼저 잡힌다.
// 배속 플레이와 방치 시간 건너뛰기에서 서버 시간도 게임만큼 흐르게 한다.
namespace BackendFunction
{
	internal static class DateTime
	{
		public static System.DateTime UtcNow
		{
			get { return LocalStore.UtcNow; }
		}
	}

	internal static class DateTimeOffset
	{
		public static System.DateTimeOffset UtcNow
		{
			get { return new System.DateTimeOffset(LocalStore.UtcNow, TimeSpan.Zero); }
		}
	}
}
