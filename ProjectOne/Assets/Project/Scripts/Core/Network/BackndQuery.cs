using System.Collections.Generic;
using System.Threading;
using BackEnd;
using Cysharp.Threading.Tasks;

namespace ProjectOne.Network
{
	// 펑션을 거치지 않는 뒤끝 조회(서버 상태 · 버전 · 공지 · 이벤트)를 SendQueue 로 보내고 응답을 기다린다.
	// 네트워크는 워커 스레드, 콜백은 메인 스레드라 응답을 기다리는 동안 화면이 멈추지 않는다.
	public static class BackndQuery
	{
		// 응답을 기다리는 조회 — SendQueue 가 보낸 순서대로 응답하므로 같은 순서로 꺼낸다.
		// 취소된 조회도 자리를 지켜야 늦게 온 응답이 다음 조회의 결과로 쓰이지 않는다.
		private static readonly Queue<UniTaskCompletionSource<BackendReturnObject>> _pending = new Queue<UniTaskCompletionSource<BackendReturnObject>>();

		public static UniTask<BackendReturnObject> RunAsync(SendQueue.SendQueueDelegate query, CancellationToken ct)
		{
			UniTaskCompletionSource<BackendReturnObject> pending = new UniTaskCompletionSource<BackendReturnObject>();
			_pending.Enqueue(pending);
			SendQueue.Enqueue(query, onDone);
			return pending.Task.AttachExternalCancellation(ct);
		}

		public static UniTask<BackendReturnObject> RunAsync<T1>(SendQueue.SendQueueDelegate1<T1> query, T1 arg1, CancellationToken ct)
		{
			UniTaskCompletionSource<BackendReturnObject> pending = new UniTaskCompletionSource<BackendReturnObject>();
			_pending.Enqueue(pending);
			SendQueue.Enqueue(query, arg1, onDone);
			return pending.Task.AttachExternalCancellation(ct);
		}

		private static void onDone(BackendReturnObject bro)
		{
			if (_pending.Count > 0)
			{
				_pending.Dequeue().TrySetResult(bro);
			}
		}
	}
}
