using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;
using ProjectOne.Currency;
using ProjectOne.Dungeon;
using ProjectOne.Network;
using ProjectOne.Shared;
using ProjectOne.UI;
using ProjectOne.Localizing;

namespace ProjectOne.Field
{
	// 월드보스(균열) 입장 (균열 설계 2장 · 월드진행 설계 6.1) — 진입점과 결과창이 같이 쓴다.
	//
	// 켠 옵션과 소환석 사용 여부로 서버에서 판을 받는다. 소환석은 처치한 정산에서 차감된다. 로그인하지 않았으면 로컬 판(runId 0)이다.
	public static class WorldBossEntry
	{
		private const Localization StartFailedMessage = Localization.WorldBoss_EnterFailed;

		private static UniTaskCompletionSource<WorldBossStartResponse> _startTcs;
		private static UniTaskCompletionSource<bool> _leftoverTcs;

		// 균열이 열렸는가 — 첫 월드(왕성)의 마지막 지역 보스를 처치했다 (균열 설계 2.1).
		public static bool IsRiftUnlocked()
		{
			int firstWorld = 0;
			Dictionary<int, Table_World.Row>.Enumerator e = Table_World.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				if (firstWorld == 0 || e.Current.Key < firstWorld)
				{
					firstWorld = e.Current.Key;
				}
			}

			return firstWorld > 0 && FieldProgress.IsWorldCleared(firstWorld) == true;
		}

		// 소환석은 오늘 첫 처치 보상을 받은 뒤, 가진 것이 있을 때만 쓸 수 있다 (균열 설계 7.4).
		public static bool CanUseStone(int bossId)
		{
			return bossId > 0 && FieldProgress.IsWorldBossDailyAvailable(bossId) == false && CurrencyManager.Instance.GetAmount(EDT.Currency.WorldBossStone) >= WorldBossRules.StoneCost;
		}

		// 받은 판. 서버가 거절했으면 null.
		public static async UniTask<WorldBossRunDto> StartAsync(int bossId, int[] options, bool useStone, CancellationToken ct)
		{
			if (_startTcs != null)
			{
				return null;
			}

			if (options == null)
			{
				options = System.Array.Empty<int>();
			}

			if (NetworkManager.Instance.IsLoggedIn == false)
			{
				WorldBossRunDto local = new WorldBossRunDto();
				local.bossId = bossId;
				local.options = options;
				local.useStone = useStone;
				return local;
			}

			// 정산이 서버에 닿지 못한 판이 기기에 남아 있으면 먼저 보낸다 — 새 판이 서버의 판을 덮으면 그 판에서 주운 것을 받지 못한다.
			if (await settleLeftoverAsync(ct) == false)
			{
				UIManager.Instance.ShowAlertMessage(Loc.Get(StartFailedMessage));
				return null;
			}

			_startTcs = new UniTaskCompletionSource<WorldBossStartResponse>();
			NetworkManager.Instance.RequestWorldBossStart(bossId, options, useStone, onStartResponse);
			(bool canceled, WorldBossStartResponse response) = await _startTcs.Task.AttachExternalCancellation(ct).SuppressCancellationThrow();
			_startTcs = null;

			if (canceled == true)
			{
				return null;
			}

			if (response == null || response.run == null)
			{
				UIManager.Instance.ShowAlertMessage(Loc.Get(StartFailedMessage));
				return null;
			}

			FieldProgress.SetWorldBoss(response.boss);
			return response.run;
		}

		// 기기에 남은 판을 정산한다. 남은 판이 없거나 서버에 닿았으면 true — 닿지 못했으면 기록을 두고 false.
		private static async UniTask<bool> settleLeftoverAsync(CancellationToken ct)
		{
			// 버린 판의 정산이 아직 응답 전일 수 있다 — 같은 요청을 겹쳐 보내면 버려지므로 끝나길 기다린다. 닿았으면 기록은 그쪽이 지운다.
			if (await UniTask.WaitWhile(NetworkManager.Instance.IsWorldBossSettling, cancellationToken: ct).SuppressCancellationThrow() == true)
			{
				return false;
			}

			if (RiftRunStore.TryLoad(NetworkManager.Instance.UserKey, out WorldBossSettleRequest request) == false)
			{
				return true;
			}

			_leftoverTcs = new UniTaskCompletionSource<bool>();
			NetworkManager.Instance.RequestWorldBossSettle(request, onLeftoverSettled);
			(bool canceled, bool reached) = await _leftoverTcs.Task.AttachExternalCancellation(ct).SuppressCancellationThrow();
			_leftoverTcs = null;

			if (canceled == true || reached == false)
			{
				return false;
			}

			RiftRunStore.Delete();
			return true;
		}

		private static void onLeftoverSettled(bool success, WorldBossSettleResponse data, string error)
		{
			if (success == false)
			{
				Debug.LogWarning($"[WorldBossEntry] 남은 균열 판 정산 실패: {error}");
			}
			else
			{
				ApplySettled(data);
			}

			if (_leftoverTcs != null)
			{
				_leftoverTcs.TrySetResult(RiftLoot.IsSettleReached(success, data));
			}
		}

		private static void onStartResponse(bool success, WorldBossStartResponse data, string error)
		{
			if (success == false || data == null)
			{
				Debug.LogWarning($"[WorldBossEntry] 월드보스 입장 거절: {error}");
				data = null;
			}

			if (_startTcs != null)
			{
				_startTcs.TrySetResult(data);
			}
		}

		// 판 정산 응답 — 서버의 보스 기록 · 쓴 소환석 · 첫 처치로 열린 방을 로컬에 맞춘다.
		// 보스를 잡았는데 처치가 거절됐으면 보스 기록만 서버 값으로 되돌린다(처치 순간 먼저 바꾼 하루 첫 처치 · 기록).
		// 응답을 기다리지 않는 나가기 정산은 씬이 바뀐 뒤나 종료 중에 올 수 있다.
		public static void ApplySettled(WorldBossSettleResponse data)
		{
			if (data == null)
			{
				return;
			}

			FieldProgress.SetWorldBoss(data.boss);
			if (data.cleared == false)
			{
				if (data.boss != null)
				{
					Debug.LogWarning($"[WorldBossEntry] 월드보스 처치가 인정되지 않았다 — 보스 {data.boss.bossId} 기록을 서버 값으로 되돌린다.");
				}

				return;
			}

			if (CurrencyManager.HasInstance == true)
			{
				ApplySpent(data.spent);
			}

			if (data.rooms != null)
			{
				for (int i = 0; i < data.rooms.Length; i++)
				{
					FieldProgress.SetRoom(data.rooms[i]);
				}
			}
		}

		// 처치 정산에서 서버가 차감한 입장 비용을 로컬에도 반영한다.
		public static void ApplySpent(CurrencyAmountDto[] spent)
		{
			if (spent == null)
			{
				return;
			}

			for (int i = 0; i < spent.Length; i++)
			{
				if (CurrencyManager.Instance.TrySpend((EDT.Currency)spent[i].currencyId, spent[i].amount) == false)
				{
					Debug.LogWarning($"[WorldBossEntry] 서버 차감분이 로컬 보유량보다 큽니다 — currency:{spent[i].currencyId} amount:{spent[i].amount}");
				}
			}
		}
	}
}
