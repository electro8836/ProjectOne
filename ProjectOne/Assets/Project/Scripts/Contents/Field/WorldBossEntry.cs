using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;
using ProjectOne.Currency;
using ProjectOne.Network;
using ProjectOne.Shared;
using ProjectOne.UI;
using ProjectOne.Localizing;

namespace ProjectOne.Field
{
	// 월드보스 입장 · 재소환 (월드진행 설계 6.1 · 6.3) — 모험 탭 [도전] 과 아레나 결과창 [재소환] 이 같이 쓴다.
	//
	// 배수 선택 창을 띄우고, 고르면 서버에서 판을 받는다. 무료 입장 · 소환석은 처치한 정산에서 차감된다. 로그인하지 않았으면 로컬 판(runId 0)이다.
	public static class WorldBossEntry
	{
		private const Localization StartFailedMessage = Localization.WorldBoss_EnterFailed;

		private static UniTaskCompletionSource<WorldBossStartResponse> _startTcs;

		// 고른 배수로 받은 판. 창을 닫았거나 서버가 거절했으면 null.
		public static async UniTask<WorldBossRunDto> ChooseAndStartAsync(int bossId, CancellationToken ct)
		{
			if (_startTcs != null)
			{
				return null;
			}

			int multiplier = await UIManager.Instance.ShowWorldBossChallengePopupAsync(bossId, ct);
			if (multiplier <= 0)
			{
				return null;
			}

			if (NetworkManager.Instance.IsLoggedIn == false)
			{
				WorldBossRunDto local = new WorldBossRunDto();
				local.bossId = bossId;
				local.multiplier = multiplier;
				return local;
			}

			_startTcs = new UniTaskCompletionSource<WorldBossStartResponse>();
			NetworkManager.Instance.RequestWorldBossStart(bossId, multiplier, onStartResponse);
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
