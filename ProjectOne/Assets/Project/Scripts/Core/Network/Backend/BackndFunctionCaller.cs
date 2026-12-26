using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using BackEnd;
using ProjectOne.Shared;
using ProjectOne.UI;

namespace ProjectOne.Network
{
	// 뒤끝 함수 호출 담당 — 요청 직렬화 / 비동기 호출(SendQueue) / 응답 역직렬화 / 콜백 디스패치.
	//
	// 규약(단일 진입점 + action 분기):
	//  - 뒤끝 콘솔엔 단일 펑션(FunctionName.Deployed)만 등록한다. 항상 그 이름으로 InvokeFunction 한다.
	//  - body 의 "action" 에 분기 키(GetUserData 등), "req" 에 요청 DTO(JsonUtility) 를 담는다.
	//    → 서버 진입점이 action 으로 실제 핸들러로 분기하고, 핸들러는 "req" 를 파싱한다.
	//  - 응답: 서버가 TResponse(ServerResponse 파생) 형태 JSON 으로 반환 → JsonUtility 역직렬화.
	//
	// 통신 실패(응답 없음·시간 초과·형식 오류):
	//  - 딤을 띄우는 요청(유저가 직접 누른 요청)은 같은 요청을 스스로 다시 보낸다. 요청마다 번호(rid)를 붙여
	//    서버가 같은 번호를 두 번 반영하지 않게 한다(서버 RequestOps). 콜백은 최종 결과로 한 번만 부른다.
	//  - 딤 없는 요청(백그라운드 저장)은 바로 실패 콜백을 부른다 — 각자 재전송·되돌림을 한다.
	//
	// 과다 호출 차단 — 요청마다 요금이 나가므로, 어디선가 같은 요청이 되풀이되면 여기서 접속을 끊고 타이틀로 보낸다.
	//  - 서버 장애(통신 실패·서버 저장소 오류)가 MaxFaults 번 이어질 때
	//  - 성공하더라도 딤 없는 요청을 SendWindowSeconds 동안 MaxSendsPerWindow 번 넘게 보낼 때.
	//    딤 요청은 유저가 직접 눌러야 나가고 재전송 횟수가 정해져 있어 세지 않는다.
	//
	// 뒤끝 동기 InvokeFunction 은 내부적으로 Unity 메인스레드 API 를 쓰므로 스레드풀로 보낼 수 없다.
	// SendQueue 를 쓰면 네트워크 호출은 워커 스레드에서, 콜백은 SendQueueMgr.Poll() 시점에 메인스레드에서 실행된다.
	public sealed class BackndFunctionCaller
	{
		private const string ActionKey = "action";
		private const string BodyKey = "req";
		private const string RidKey = "rid";		// 요청 번호 — 서버 RequestOps.RidKey 와 같아야 한다
		private const string RetryKey = "retry";	// 재전송 표시 — 서버 RequestOps.RetryKey 와 같아야 한다

		// 이 시간 안에 응답이 없으면 통신 실패로 친다 — 딤과 중복 차단이 영영 남지 않게 한다.
		private const float TimeoutSeconds = 20f;
		private const string TimeoutError = "timeout";

		// 통신 실패 시 다시 보내는 횟수와 간격.
		private const int MaxRetries = 3;
		private const float RetryDelaySeconds = 2f;

		// 서버 장애가 이만큼 이어지면 접속을 끊는다. 앞 장애에서 오래 지났으면 처음부터 다시 센다(방치 모드의 뜸한 정산으로는 끊지 않는다).
		private const int MaxFaults = 5;
		private const float FaultResetSeconds = 300f;

		// 서버가 저장소를 읽거나 쓰지 못한 오류와 처리 중 예외에 들어가는 말 — 재화 부족 같은 정상 거절과 가른다.
		private const string ServerFaultMark = " failed";
		private const string ServerExceptionMark = "Server Error";

		// 이 시간 동안 보낼 수 있는 딤 없는 요청 수 — 3초에 한 번꼴로 계속 보내야 닿는다.
		private const float SendWindowSeconds = 600f;
		private const int MaxSendsPerWindow = 200;

		// 재전송 대기 중 — 어떤 시도의 응답도 기다리지 않는 상태.
		private const int NoAttempt = 0;

		// 진행 중 요청(action → 지금 기다리는 시도 번호) — 응답 전 같은 요청 재전송을 막는다(중복 전송 방지).
		// 시도 번호는 시간 초과로 넘긴 시도의 뒤늦은 응답을 가려내는 데 쓴다.
		private readonly Dictionary<string, int> _inFlight = new Dictionary<string, int>();
		private int _lastAttemptId;

		private int _faultCount;
		private float _lastFaultAt;
		private float _sendWindowStart;
		private int _sendWindowCount;

		// 호출할 펑션 이름 — 항상 단일 진입점이다.
		private string _functionName = FunctionName.Deployed;

		// 처치 배치 정산을 실은 요청이 끝나면 정산 결과를 넘길 곳(NetworkManager).
		private FieldSettleCallback _fieldSettleHandler;

		// 요청 1건의 진행 상태. 재전송이 같은 내용으로 다시 나가도록 들고 있는다.
		private sealed class Pending<TResponse> where TResponse : ServerResponse
		{
			public string action;
			public string reqJson;
			public string rid;			// 딤 요청만 — 없으면 null
			public ResponseCallback<TResponse> callback;
			public bool showOverlay;
			public bool notifyRejected;
			public int sendCount;		// 지금까지 보낸 횟수(첫 전송 포함)
			public bool retrying;		// 재연결 표시를 켜 둔 상태인가
			public string fieldSettle;	// 함께 실은 처치 배치 정산(FieldSettleRequest JSON) — 없으면 null
			public FieldSettleResult settleResult;	// 응답에 붙어 온 정산 결과 — 통신 실패면 null
		}

		// 정산 결과를 받을 곳을 정한다 — 정산을 실은 요청이 끝날 때마다 콜백보다 먼저 한 번 부른다.
		public void SetFieldSettleHandler(FieldSettleCallback handler)
		{
			_fieldSettleHandler = handler;
		}

		// 그 action 의 요청이 응답 전인가 — 진행 중에 같은 action 을 다시 보내면 콜백 없이 버려진다(Invoke).
		public bool IsInFlight(string action)
		{
			return _inFlight.ContainsKey(action);
		}

		// 함수 호출 진입점 — 콜백 API. SendQueue 에 적재하고 결과를 콜백으로 돌려준다.
		// showOverlay: 응답 대기 동안 네트워크 딤(UIManager)을 띄울지. 백그라운드 flush 등은 false.
		//              딤을 띄우는 요청(유저가 직접 누른 요청)만 통신 실패 시 다시 보내고 실패를 화면에 안내한다.
		// notifyRejected: 서버 거절 안내를 공통 처리에 맡길지. 호출부가 직접 안내하면 false.
		// fieldSettle: 함께 실을 처치 배치 정산(FieldSettleRequest JSON). 서버가 이 요청보다 먼저 정산한다. 없으면 null.
		public void Invoke<TRequest, TResponse>(string action, TRequest request, ResponseCallback<TResponse> callback, bool showOverlay = true, bool notifyRejected = true, string fieldSettle = null)
			where TRequest : class
			where TResponse : ServerResponse
		{
			// 같은 요청이 아직 진행 중이면 무시한다(drop) — 응답 전 중복 전송 차단.
			if (_inFlight.ContainsKey(action) == true)
			{
				Debug.LogWarning($"[NetworkManager] 요청 진행 중 — 중복 호출 무시({action})");

				// 실으려던 정산은 보내지 않았다 — 원장이 전송 중 표시를 들고 멈추지 않게 실패로 돌려준다.
				if (fieldSettle != null && _fieldSettleHandler != null)
				{
					_fieldSettleHandler(null);
				}

				return;
			}

			// 접속을 끊는 중이다 — 보내지 않고 실패로 돌려준다.
			if (NetworkFailureHandler.IsDisconnecting == true)
			{
				Debug.LogWarning($"[NetworkManager] 접속을 끊는 중 — 요청을 보내지 않는다({action})");
				if (fieldSettle != null && _fieldSettleHandler != null)
				{
					_fieldSettleHandler(null);
				}

				callback?.Invoke(false, null, "disconnecting");
				return;
			}

			Pending<TResponse> pending = new Pending<TResponse>();
			pending.action = action;
			pending.reqJson = (request != null) ? JsonUtility.ToJson(request) : "{}";
			pending.rid = (showOverlay == true) ? Guid.NewGuid().ToString("N") : null;
			pending.callback = callback;
			pending.showOverlay = showOverlay;
			pending.notifyRejected = notifyRejected;
			pending.fieldSettle = fieldSettle;

			_inFlight.Add(action, NoAttempt);

			if (showOverlay == true && UIManager.HasInstance == true)
			{
				UIManager.Instance.ShowNetworkBlocker();
			}

			send(pending);
		}

		// 요청을 한 번 보낸다. 재전송도 같은 번호(rid)로 여기를 다시 탄다.
		private void send<TResponse>(Pending<TResponse> pending) where TResponse : ServerResponse
		{
			pending.sendCount++;
			if (pending.showOverlay == false && LocalBackend.IsActive == false)
			{
				countSend(pending.action);
			}

			int attemptId = ++_lastAttemptId;
			_inFlight[pending.action] = attemptId;

			if (LocalBackend.IsActive == true)
			{
				sendLocalAsync(pending, attemptId).Forget();
				watchTimeoutAsync(pending, attemptId).Forget();
				return;
			}

			Param body = new Param();
			body.Add(ActionKey, pending.action);
			body.Add(BodyKey, pending.reqJson);
			if (pending.fieldSettle != null)
			{
				body.Add(FunctionName.FieldSettleKey, pending.fieldSettle);
			}

			if (pending.rid != null)
			{
				body.Add(RidKey, pending.rid);
				if (pending.sendCount > 1)
				{
					body.Add(RetryKey, 1);
				}
			}

			// 네트워크는 워커 스레드, 콜백은 SendQueueMgr.Poll() 시 메인스레드 실행.
			// SendQueue 콜백은 Action<BackendReturnObject> 라 제네릭 컨텍스트 전달을 위해
			// 어댑터 람다 1줄만 사용(람다 금지 규칙의 예외 케이스).
			// funcName 은 항상 단일 진입점(ProjectOneFunction). 분기는 body 의 action 으로.
			SendQueue.Enqueue(Backend.BFunc.InvokeFunction, _functionName, body,
				bro => handleResponse(pending, attemptId, bro));

			watchTimeoutAsync(pending, attemptId).Forget();
		}

		// 개발용 로컬 서버로 보낸다 — 본문은 뒤끝으로 보내는 것과 같다.
		private async UniTaskVoid sendLocalAsync<TResponse>(Pending<TResponse> pending, int attemptId) where TResponse : ServerResponse
		{
			LitJson.JsonData body = new LitJson.JsonData();
			body[ActionKey] = pending.action;
			body[BodyKey] = pending.reqJson;
			if (pending.fieldSettle != null)
			{
				body[FunctionName.FieldSettleKey] = pending.fieldSettle;
			}

			if (pending.rid != null)
			{
				body[RidKey] = pending.rid;
				if (pending.sendCount > 1)
				{
					body[RetryKey] = 1;
				}
			}

			(bool success, string text) = await LocalBackend.InvokeAsync(body);
			handleResult(pending, attemptId, success, success == true ? text : null, text);
		}

		// 뒤끝 함수 반환은 {"result":"<직렬화된 TResponse>"} 형태로 감싸여 온다. result 를 꺼내 넘긴다.
		private void handleResponse<TResponse>(Pending<TResponse> pending, int attemptId, BackendReturnObject bro)
			where TResponse : ServerResponse
		{
			bool success = bro.IsSuccess();
			string respJson = (success == true) ? bro.GetReturnValuetoJSON()["result"].ToString() : null;
			handleResult(pending, attemptId, success, respJson, bro.GetMessage());
		}

		// 응답 처리 — 성공/실패 분기 후 역직렬화하여 콜백 호출. (메인스레드에서 호출됨)
		private void handleResult<TResponse>(Pending<TResponse> pending, int attemptId, bool success, string respJson, string error)
			where TResponse : ServerResponse
		{
			// 시간 초과로 이미 넘긴 시도의 뒤늦은 응답 — 다음 시도가 같은 번호(rid)로 결과를 받는다.
			if (isWaiting(pending.action, attemptId) == false)
			{
				Debug.LogWarning($"[NetworkManager] 시간 초과 뒤에 도착한 응답 무시({pending.action})");
				return;
			}

			if (success == false)
			{
				Debug.LogError($"[NetworkManager] 함수 실패({pending.action}): {error}");
				onTransportFailed(pending, null, error);
				return;
			}

			TResponse resp = JsonUtility.FromJson<TResponse>(respJson);
			if (resp == null)
			{
				onTransportFailed(pending, null, "응답 역직렬화 실패");	// 번역 제외
				return;
			}

			// 실패인데 사유가 비어 있으면 핸들러가 만든 본문이 아니다(펑션 시간 초과 등 런타임 오류 봉투).
			// 원문을 그대로 남겨 원인을 볼 수 있게 한다. 서버가 처리했는지 알 수 없으므로 통신 실패로 다룬다.
			if (resp.success == false && string.IsNullOrEmpty(resp.error) == true)
			{
				Debug.LogError($"[NetworkManager] 함수 응답 형식 오류({pending.action}): {respJson}");
				onTransportFailed(pending, resp, respJson);
				return;
			}

			if (pending.fieldSettle != null)
			{
				FieldSettleEnvelope envelope = JsonUtility.FromJson<FieldSettleEnvelope>(respJson);
				pending.settleResult = (envelope != null) ? envelope.fieldSettle : null;
			}

			// 함께 실은 정산은 요청이 성공해도 따로 실패할 수 있다 — 그 장애도 센다.
			FieldSettleResult settle = pending.settleResult;
			bool isFault = (resp.success == false && isServerFault(resp.error) == true)
				|| (settle != null && settle.success == false && isServerFault(settle.error) == true);
			complete(pending, resp.success, resp, resp.error, isFault);

			// 서버가 사유를 달아 거절했다 — 서버 상태는 바뀌지 않았으므로 안내만 한다.
			if (resp.success == false && pending.showOverlay == true && pending.notifyRejected == true)
			{
				NetworkFailureHandler.OnRejected(pending.action, resp.error);
			}
		}

		// 응답이 끝내 오지 않는 시도를 통신 실패로 넘긴다. 실제 시간으로 센다(일시정지 중에도 흐른다).
		private async UniTaskVoid watchTimeoutAsync<TResponse>(Pending<TResponse> pending, int attemptId)
			where TResponse : ServerResponse
		{
			await UniTask.Delay(TimeSpan.FromSeconds(TimeoutSeconds), DelayType.Realtime);

			if (isWaiting(pending.action, attemptId) == false)
			{
				return;	// 그 사이 응답이 와서 처리됐다
			}

			Debug.LogError($"[NetworkManager] 함수 응답 시간 초과({pending.action})");
			onTransportFailed(pending, null, TimeoutError);
		}

		// 통신 실패 — 딤 요청은 같은 요청을 다시 보내고, 다 써 버리면 실패로 끝낸 뒤 타이틀로 돌려보낸다.
		private void onTransportFailed<TResponse>(Pending<TResponse> pending, TResponse data, string error)
			where TResponse : ServerResponse
		{
			if (pending.showOverlay == false)
			{
				complete(pending, false, data, error, true);
				return;
			}

			// 첫 전송 1회 + 재전송 MaxRetries 회.
			if (pending.sendCount > MaxRetries)
			{
				complete(pending, false, data, error, true);
				NetworkFailureHandler.OnRetryExhausted();
				return;
			}

			// 다음 전송까지 어떤 응답도 기다리지 않는다(이 시도의 뒤늦은 응답은 버린다).
			_inFlight[pending.action] = NoAttempt;

			if (pending.retrying == false)
			{
				pending.retrying = true;
				NetworkFailureHandler.BeginRetry();
			}

			Debug.LogWarning($"[NetworkManager] 다시 보낸다 {pending.sendCount}/{MaxRetries}({pending.action}): {error}");
			resendAfterDelayAsync(pending).Forget();
		}

		private async UniTaskVoid resendAfterDelayAsync<TResponse>(Pending<TResponse> pending) where TResponse : ServerResponse
		{
			await UniTask.Delay(TimeSpan.FromSeconds(RetryDelaySeconds), DelayType.Realtime);

			// 기다리는 사이 접속을 끊었다 — 더 보내지 않고 실패로 끝낸다.
			if (NetworkFailureHandler.IsDisconnecting == true || NetworkManager.Instance.IsLoggedIn == false)
			{
				complete(pending, false, null, "disconnecting", false);
				return;
			}

			send(pending);
		}

		// 요청을 끝낸다 — 진행 중 목록에서 내리고 딤·재연결 표시를 걷은 뒤 콜백을 한 번 부른다.
		// 콜백 내 재요청(재시도)을 막지 않도록 정리를 콜백보다 먼저 한다.
		// isFault: 서버 장애로 끝났는가(정상 거절은 false).
		private void complete<TResponse>(Pending<TResponse> pending, bool success, TResponse data, string error, bool isFault)
			where TResponse : ServerResponse
		{
			_inFlight.Remove(pending.action);

			if (pending.showOverlay == true && UIManager.HasInstance == true)
			{
				UIManager.Instance.HideNetworkBlocker();
			}

			if (pending.retrying == true)
			{
				pending.retrying = false;
				NetworkFailureHandler.EndRetry();
			}

			// 접속을 끊으면 게임 속도를 되돌리므로 재연결 표시를 걷은 뒤에 센다.
			countFault(pending.action, isFault, (success == true && pending.settleResult != null) ? pending.settleResult.error : error);

			// 정산 결과를 먼저 넘긴다 — 콜백이 원장 상태를 보고 다음 요청을 보낼 수 있다.
			if (pending.fieldSettle != null && _fieldSettleHandler != null)
			{
				_fieldSettleHandler(pending.settleResult);
			}

			pending.callback?.Invoke(success, data, error);
		}

		// 딤 없이 보낸 횟수를 센다 — 정해진 시간 안에 너무 많이 보내면 접속을 끊는다.
		private void countSend(string action)
		{
			float now = Time.realtimeSinceStartup;
			if (now - _sendWindowStart >= SendWindowSeconds)
			{
				_sendWindowStart = now;
				_sendWindowCount = 0;
			}

			_sendWindowCount++;
			if (_sendWindowCount <= MaxSendsPerWindow)
			{
				return;
			}

			_sendWindowCount = 0;
			_sendWindowStart = now;
			Debug.LogError($"[NetworkManager] {SendWindowSeconds}초 안에 요청 {MaxSendsPerWindow}번 초과 — 접속을 끊는다(마지막 {action})");
			NetworkFailureHandler.OnRetryExhausted();
		}

		// 이어진 서버 장애를 센다 — 성공이나 정상 거절이 오면 서버가 살아 있는 것이므로 다시 0 부터다.
		private void countFault(string action, bool isFault, string error)
		{
			float now = Time.realtimeSinceStartup;
			if (isFault == false || now - _lastFaultAt >= FaultResetSeconds)
			{
				_faultCount = 0;
			}

			if (isFault == false)
			{
				return;
			}

			_lastFaultAt = now;
			_faultCount++;
			if (_faultCount < MaxFaults)
			{
				return;
			}

			_faultCount = 0;
			Debug.LogError($"[NetworkManager] 서버 장애 {MaxFaults}번 연속 — 접속을 끊는다(마지막 {action}): {error}");
			NetworkFailureHandler.OnRetryExhausted();
		}

		private static bool isServerFault(string error)
		{
			if (error == null)
			{
				return false;
			}

			return error.IndexOf(ServerFaultMark, StringComparison.OrdinalIgnoreCase) >= 0
				|| error.StartsWith(ServerExceptionMark, StringComparison.Ordinal) == true;
		}

		// 이 시도의 응답을 아직 기다리는 중인가.
		private bool isWaiting(string action, int attemptId)
		{
			int current;
			return _inFlight.TryGetValue(action, out current) == true && current == attemptId;
		}
	}
}
