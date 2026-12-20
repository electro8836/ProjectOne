using System.Threading;
using Cysharp.Threading.Tasks;
using ProjectOne.Dungeon;
using ProjectOne.Field;
using ProjectOne.Shared;
using UnityEngine;

namespace ProjectOne.Network
{
	// 로딩(맵 이동) 시점의 필드 세션 교체 — 남은 처치를 정산하고 새 시드를 받는다(FieldSessionRotate).
	//
	// 시드는 클라가 알아야 드랍을 바로 보여줄 수 있어 숨길 수 없다. 대신 맵마다 바꿔 예측할 수 있는 범위를 줄인다.
	// 로딩 중에는 처치를 기록하지 않고(IsWaiting) 바닥 드랍도 모두 정리하므로, 여기서 끊으면 옛 시드와 새 시드가 섞이지 않는다.
	//
	// 로딩은 응답(콜백)이 올 때까지 기다린다. 중간에 옛 시드로 진행하면 그사이 잡은 처치가 늦은 응답의 세션 교체로 버려진다.
	// 무한 대기는 없다 — 딤 없는 요청이라 호출기(BackndFunctionCaller)가 시간 초과 시 실패 콜백을 부르고 늦은 응답은 버린다.
	public static class FieldSessionRotation
	{
		private static UniTaskCompletionSource _pending;

		// 교체 요청에 실은 마지막 방문 번호 — 성공하면 거기까지 보낸 것으로 친다.
		private static int _visitSeq;

		// 로딩 화면 뒤에서 응답을 기다리는 중인가. 이때 잡은 처치는 옛 세션에도 새 세션에도 실을 수 없어 보상을 주지 않는다(MonsterKillReward).
		public static bool IsWaiting
		{
			get { return _pending != null; }
		}

		// 로딩을 띄운 직후, 씬·맵을 바꾸기 전에 호출한다.
		public static async UniTask RotateAsync(CancellationToken ct)
		{
			if (NetworkManager.Instance.IsLoggedIn == false || _pending != null)
			{
				return;
			}

			FieldKillLedger ledger = FieldKillLedger.Instance;

			// 이번 세션에 처치가 없었으면 시드가 쓰인 적이 없다 — 바꿀 이유가 없다(로그인 직후 첫 필드 진입 등).
			if (ledger.IsActive == false || ledger.NextKillIndex == 0)
			{
				return;
			}

			UniTask task = send(ledger);
			await task.AttachExternalCancellation(ct);
		}

		// 서버 세션과 시드가 어긋났을 때(늦은 응답으로 교체가 서버에서만 끝난 경우 등) 맵 이동 없이 서버 세션을 다시 받는다.
		// 교체는 시드가 달라도 새 세션을 내준다. 이미 교체 중이면 그 응답을 기다린다.
		// 새 세션은 처치 번호를 0 부터 센다 — 옛 시드의 바닥 드랍이 남으면 새 처치 번호와 겹쳐 보상이 어긋나므로 먼저 거둔다.
		public static async UniTask ResyncAsync(CancellationToken ct)
		{
			UniTask task;
			if (_pending != null)
			{
				task = _pending.Task;
			}
			else
			{
				FieldKillLedger ledger = FieldKillLedger.Instance;
				if (NetworkManager.Instance.IsLoggedIn == false || ledger.IsActive == false)
				{
					return;
				}

				if (DropManager.HasInstance == true)
				{
					DropManager.Instance.DiscardRewardDrops();
				}

				task = send(ledger);
			}

			await task.AttachExternalCancellation(ct);
		}

		// 바닥 드랍은 더는 주울 수 없다 — 미획득으로 확정하고 남은 처치를 전부 보낸다. 방문 · 사냥 중 사망도 함께 싣는다.
		private static UniTask send(FieldKillLedger ledger)
		{
			ledger.ResolveAll();
			FieldKillBatchDto kills = ledger.TakeRemaining();
			int[] visits = FieldProgress.PeekVisits(out _visitSeq);
			FieldDeathDto[] deaths = ledger.PeekDeaths();

			_pending = new UniTaskCompletionSource();
			UniTask task = _pending.Task;
			NetworkManager.Instance.RequestFieldRotate(ledger.Seed, kills, visits, deaths, onRotated);
			return task;
		}

		// 성공하면 새 세션으로 원장을 다시 시작한다(보낸 처치는 서버에 반영됐거나 폐기됐다).
		// 실패하면 옛 세션을 유지하고 처치를 다시 대기열에 둔다 — 다음 주기 배치나 다음 로딩에서 재전송된다.
		private static void onRotated(bool success, FieldRotateResponse data, string error)
		{
			FieldKillLedger ledger = FieldKillLedger.Instance;
			if (success == true && data != null && data.field != null && data.field.seed != 0)
			{
				if (string.IsNullOrEmpty(data.error) == false)
				{
					Debug.LogError($"[FieldSessionRotation] 남은 처치 정산이 거절됐다 — 세션은 교체: {data.error}");
				}

				ledger.Begin(data.field, NetworkManager.Instance.UserKey);

				// 남은 처치 · 방문 · 사망까지 반영된 서버 진행으로 맞춘다.
				FieldProgress.OnVisitsSynced(_visitSeq);
				FieldProgress.Load(data.field);
			}
			else
			{
				Debug.LogWarning($"[FieldSessionRotation] 세션 교체 실패 — 옛 시드로 계속: {error}");
				ledger.OnSendFailed();
			}

			UniTaskCompletionSource pending = _pending;
			_pending = null;
			pending?.TrySetResult();
		}
	}
}
