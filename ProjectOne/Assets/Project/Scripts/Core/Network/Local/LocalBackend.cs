using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace ProjectOne.Network
{
	// 뒤끝 대신 내 PC 의 로컬 서버(Server/LocalServer)를 쓰는 개발용 연결 — DevTester 가 켠다. 에디터에서만 동작한다.
	//
	// 로컬 서버는 실제 펑션 코드를 그대로 돌리므로 드랍 · 강화 · 제작 · 퀘스트 · 저장이 정식 서버와 같은 규칙으로 돈다.
	// 켜져 있으면 로그인과 펑션 호출이 모두 여기로 오고 뒤끝에는 아무 요청도 보내지 않는다.
	// 로그인할 때마다 서버를 다시 빌드해 띄운다 — 고친 서버 코드와 테이블이 배포 없이 바로 반영된다.
	public static class LocalBackend
	{
#if UNITY_EDITOR
		private const int Port = 17777;
		private const string ProcessName = "LocalServer";

		[Serializable]
		private class LoginRequest
		{
			public string account;
			public bool isNew;
		}

		[Serializable]
		private class LoginResponse
		{
			public string userKey;
			public string gamerId;
			public long clockOffsetMs;
		}

		private static string _account;
		private static bool _isNew;
		private static HttpClient _http;

		// 요청을 하나씩 순서대로 보낸다 — 뒤끝 SendQueue 와 같은 순서를 지킨다.
		private static SemaphoreSlim _gate;

		// 배속으로 실제 시간보다 앞서간 시간. 마지막으로 잰 게임 시각 · 실제 시각과의 차이를 더해 간다.
		private static double _aheadSeconds;
		private static double _lastGameTime;
		private static double _lastRealTime;

		public static bool IsActive { get; private set; }

		// 계정 키(뒤끝 UserInDate 자리)와 UUID — 로그인해야 채워진다.
		public static string UserKey { get; private set; } = string.Empty;
		public static string GamerId { get; private set; } = string.Empty;

		// 게임의 현재 시각이 실제 시각보다 앞선 만큼
		public static TimeSpan ClockOffset
		{
			get
			{
				if (IsActive == false)
				{
					return TimeSpan.Zero;
				}

				updateClock();
				return TimeSpan.FromSeconds(_aheadSeconds);
			}
		}

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void resetStatics()
		{
			IsActive = false;
			UserKey = string.Empty;
			GamerId = string.Empty;
			_http = null;
			_aheadSeconds = 0.0;
		}

		// isNew: 다음 로그인 때 계정을 비우고 처음부터 시작한다. 플레이 한 번에 한 번만 적용된다.
		public static void Enable(string account, bool isNew)
		{
			IsActive = true;
			_account = account;
			_isNew = isNew;
			Application.quitting -= stopServer;
			Application.quitting += stopServer;
		}

		// 서버를 띄우고 계정을 연다. 실패하면 사유를 돌려준다.
		public static async UniTask<(bool success, string error)> LoginAsync()
		{
			stopServer();
			string folder = getFolder();

			// cmd 를 거친다 — 이 PC 에 dotnet 이 없어도 예외 대신 실패 코드와 사유로 돌아온다.
			(int exitCode, string output) = await runAsync("cmd.exe", "/c \"chcp 65001 >nul & dotnet build -c Release -v q --nologo\"", folder);
			if (exitCode != 0)
			{
				return (false, "로컬 서버 빌드 실패:\n" + output);	// 번역 제외
			}

			ProcessStartInfo info = createStartInfo(getExePath(),
				Port + " \"" + Path.Combine(folder, "Accounts") + "\" " + Process.GetCurrentProcess().Id, folder);
			Process server = Process.Start(info);

			// 준비가 끝나면 한 줄을 쓴다. 그 전에 꺼졌으면 null 이 온다.
			string ready = await server.StandardOutput.ReadLineAsync();
			if (ready == null)
			{
				return (false, "로컬 서버 시작 실패: " + await server.StandardError.ReadToEndAsync());	// 번역 제외
			}

			_http = new HttpClient();
			_http.BaseAddress = new Uri("http://127.0.0.1:" + Port);
			_gate = new SemaphoreSlim(1);

			LoginRequest request = new LoginRequest();
			request.account = _account;
			request.isNew = _isNew;
			(bool success, string text) = await PostAsync("/login", JsonUtility.ToJson(request));
			if (success == false)
			{
				return (false, text);
			}

			_isNew = false;
			LoginResponse response = JsonUtility.FromJson<LoginResponse>(text);
			UserKey = response.userKey;
			GamerId = response.gamerId;
			_aheadSeconds = response.clockOffsetMs / 1000.0;
			_lastGameTime = Time.timeAsDouble;
			_lastRealTime = Time.realtimeSinceStartupAsDouble;
			return (true, null);
		}

		// 펑션 호출 — body 는 뒤끝에 보내는 것과 같은 키의 JSON 이다.
		public static UniTask<(bool success, string text)> InvokeAsync(LitJson.JsonData body)
		{
			body["account"] = _account;
			body["clockOffsetMs"] = (long)ClockOffset.TotalMilliseconds;
			return PostAsync("/invoke", body.ToJson());
		}

		// 서버에 저장된 내 테이블을 덮어쓴다 — data 는 테이블 이름 → 저장할 DTO JSON.
		public static async UniTask WriteAsync(LitJson.JsonData data)
		{
			LitJson.JsonData body = new LitJson.JsonData();
			body["account"] = _account;
			body["data"] = data;
			(bool success, string text) = await PostAsync("/write", body.ToJson());
			if (success == false)
			{
				Debug.LogError("[LocalBackend] 개발 데이터 저장 실패: " + text);
			}
		}

		// 게임과 서버의 시계를 앞으로 돌린다. 계정에 저장해 두고 다음 로그인 때 적용한다.
		public static UniTask<(bool success, string text)> SkipTimeAsync(TimeSpan time)
		{
			LitJson.JsonData body = new LitJson.JsonData();
			body["account"] = _account;
			body["skipMs"] = (long)time.TotalMilliseconds;
			return PostAsync("/skip", body.ToJson());
		}

		public static async UniTask<(bool success, string text)> PostAsync(string path, string json)
		{
			SemaphoreSlim gate = _gate;
			await gate.WaitAsync();

			// 서버가 꺼져 있으면 예외로 끝난다 — WhenAny 는 던지지 않으므로 실패해도 다음 요청의 차례를 풀어 준다.
			Task<HttpResponseMessage> task = _http.PostAsync(path, new StringContent(json, Encoding.UTF8, "application/json"));
			await Task.WhenAny(task);
			gate.Release();
			await UniTask.SwitchToMainThread();
			if (task.Status != TaskStatus.RanToCompletion)
			{
				return (false, "로컬 서버 연결 실패: " + task.Exception?.GetBaseException().Message);	// 번역 제외
			}

			// 본문은 PostAsync 가 이미 다 받아 두었다.
			string text = await task.Result.Content.ReadAsStringAsync();
			await UniTask.SwitchToMainThread();
			return (task.Result.IsSuccessStatusCode, text);
		}

		// 게임 시간이 실제 시간보다 많이 흐른 만큼만 더한다 — 일시정지로 덜 흐른 시간은 빼지 않는다.
		private static void updateClock()
		{
			double game = Time.timeAsDouble;
			double real = Time.realtimeSinceStartupAsDouble;
			_aheadSeconds += Math.Max((game - _lastGameTime) - (real - _lastRealTime), 0.0);
			_lastGameTime = game;
			_lastRealTime = real;
		}

		private static async UniTask<(int exitCode, string output)> runAsync(string file, string arguments, string folder)
		{
			Process process = Process.Start(createStartInfo(file, arguments, folder));

			// 한쪽만 읽으면 다른 쪽 버퍼가 찼을 때 프로그램이 멈춘다.
			Task<string> error = process.StandardError.ReadToEndAsync();
			string output = await process.StandardOutput.ReadToEndAsync();
			output += await error;
			process.WaitForExit();
			return (process.ExitCode, output);
		}

		private static ProcessStartInfo createStartInfo(string file, string arguments, string folder)
		{
			ProcessStartInfo info = new ProcessStartInfo(file, arguments);
			info.WorkingDirectory = folder;
			info.UseShellExecute = false;
			info.CreateNoWindow = true;
			info.RedirectStandardOutput = true;
			info.RedirectStandardError = true;
			info.StandardOutputEncoding = Encoding.UTF8;
			info.StandardErrorEncoding = Encoding.UTF8;
			return info;
		}

		private static string getFolder()
		{
			return Path.GetFullPath(Path.Combine(Application.dataPath, "../../Server/LocalServer"));
		}

		private static string getExePath()
		{
			return Path.GetFullPath(Path.Combine(getFolder(), "bin/Release/net8.0/LocalServer.exe"));
		}

		// 앞서 띄운 이 저장소의 서버를 끈다(이름만 같은 다른 프로그램은 건드리지 않는다). 켜진 채로는 실행 파일이 잠겨 다시 빌드할 수 없다.
		private static void stopServer()
		{
			Process[] servers = Process.GetProcessesByName(ProcessName);
			for (int i = 0; i < servers.Length; i++)
			{
				if (string.Equals(servers[i].MainModule.FileName, getExePath(), StringComparison.OrdinalIgnoreCase) == false)
				{
					continue;
				}

				servers[i].Kill();
				servers[i].WaitForExit();
			}
		}
#else
		public static bool IsActive
		{
			get { return false; }
		}

		public static string UserKey
		{
			get { return string.Empty; }
		}

		public static string GamerId
		{
			get { return string.Empty; }
		}

		public static TimeSpan ClockOffset
		{
			get { return TimeSpan.Zero; }
		}

		public static UniTask<(bool success, string error)> LoginAsync()
		{
			return UniTask.FromResult((false, string.Empty));
		}

		public static UniTask<(bool success, string text)> InvokeAsync(LitJson.JsonData body)
		{
			return UniTask.FromResult((false, string.Empty));
		}
#endif
	}
}
