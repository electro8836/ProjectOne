using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using BackendFunction;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LocalServer
{
	// 개발용 로컬 서버 — 게임(DevTester)이 뒤끝 대신 여기로 요청을 보낸다. 이 PC 에서만 접속된다.
	//
	// 실행: LocalServer.exe <포트> <계정 폴더> [부모 프로세스 ID — 에디터가 꺼지면 함께 끝난다]
	//   POST /login   계정을 연다. isNew 면 비우고 다시 만든다. 계정 키 · UUID · 앞서간 시간을 돌려준다
	//   POST /invoke  펑션 호출. 본문은 뒤끝에 보내는 것과 같고 account · clockOffsetMs(앞서간 시간)만 더 있다
	//   POST /write   data 의 테이블들을 덮어쓴다(DevTester 개발 데이터)
	//   POST /skip    다음 로그인 때 시계를 skipMs 만큼 앞으로 돌린다(DevTester 시간 건너뛰기)
	//   POST /stats   action 별 요청 수와 저장소 호출 수
	public static class Program
	{
		private static readonly BFunc _function = new BFunc();
		private static readonly SortedDictionary<string, SortedDictionary<string, int>> _stats = new SortedDictionary<string, SortedDictionary<string, int>>();

		public static int Main(string[] args)
		{
			LocalStore.SetFolder(args[1]);
			if (args.Length > 2)
			{
				Process parent = Process.GetProcessById(int.Parse(args[2]));
				parent.EnableRaisingEvents = true;
				parent.Exited += onParentExited;
			}

			HttpListener listener = new HttpListener();
			listener.Prefixes.Add("http://127.0.0.1:" + args[0] + "/");
			listener.Start();
			Console.WriteLine("LocalServer 시작 — " + args[0] + " " + args[1]);

			while (true)
			{
				HttpListenerContext context = listener.GetContext();
				string result;
				int status = 200;
				try
				{
					result = handle(context.Request);
				}
				catch (Exception e)
				{
					status = 500;
					result = e.ToString();
				}

				respond(context.Response, status, result);
			}
		}

		private static void onParentExited(object sender, EventArgs e)
		{
			Environment.Exit(0);
		}

		private static string handle(HttpListenerRequest request)
		{
			string body = new StreamReader(request.InputStream, Encoding.UTF8).ReadToEnd();
			JObject json = JObject.Parse(body);
			if (request.Url.AbsolutePath == "/stats")
			{
				return JsonConvert.SerializeObject(_stats);
			}

			string account = json.Value<string>("account");
			if (LocalStore.IsValidName(account) == false)
			{
				throw new ArgumentException("쓸 수 없는 계정 이름: " + account);
			}

			if (request.Url.AbsolutePath == "/login")
			{
				return login(account, json.Value<bool>("isNew"));
			}

			if (request.Url.AbsolutePath == "/write")
			{
				return write(account, (JObject)json["data"]);
			}

			if (request.Url.AbsolutePath == "/skip")
			{
				LocalStore.Begin(account, 0);
				LocalStore.AddSkip(json.Value<long>("skipMs"));
				LocalStore.End();
				return "ok";
			}

			if (request.Url.AbsolutePath != "/invoke")
			{
				throw new ArgumentException("없는 주소: " + request.Url.AbsolutePath);
			}

			LocalStore.Begin(account, json.Value<long>("clockOffsetMs"));
			string result = invoke(body);
			LocalStore.End();
			countStats(json.Value<string>("action"));
			return result;
		}

		private static string invoke(string body)
		{
			return RequestOps.ReadAll(_function.Function(new MemoryStream(Encoding.UTF8.GetBytes(body)), null));
		}

		private static string login(string account, bool isNew)
		{
			if (isNew == true)
			{
				LocalStore.Reset(account);
			}

			LocalStore.Begin(account, 0);
			LocalStore.ApplySkip();
			LocalStore.End();

			JObject result = new JObject();
			result["userKey"] = LocalStore.OwnerInDate;
			result["gamerId"] = LocalStore.GamerId;
			result["clockOffsetMs"] = LocalStore.ClockOffsetMs;
			return result.ToString(Formatting.None);
		}

		private static string write(string account, JObject data)
		{
			LocalStore.Begin(account, 0);
			foreach (JProperty table in data.Properties())
			{
				JObject values = new JObject();
				values["Data"] = table.Value;
				if (LocalStore.Update(table.Name, values) == false)
				{
					throw new ArgumentException("없는 테이블: " + table.Name);
				}
			}

			LocalStore.End();
			return "ok";
		}

		private static void countStats(string action)
		{
			if (_stats.TryGetValue(action, out SortedDictionary<string, int> counts) == false)
			{
				counts = new SortedDictionary<string, int>();
				_stats[action] = counts;
			}

			add(counts, "요청", 1);
			foreach (KeyValuePair<string, int> call in LocalStore.Calls)
			{
				add(counts, call.Key, call.Value);
			}
		}

		private static void add(SortedDictionary<string, int> counts, string key, int value)
		{
			counts.TryGetValue(key, out int count);
			counts[key] = count + value;
		}

		private static void respond(HttpListenerResponse response, int status, string text)
		{
			byte[] bytes = Encoding.UTF8.GetBytes(text);
			response.StatusCode = status;
			response.ContentType = "application/json; charset=utf-8";
			response.ContentLength64 = bytes.Length;
			response.OutputStream.Write(bytes, 0, bytes.Length);
			response.Close();
		}
	}
}
