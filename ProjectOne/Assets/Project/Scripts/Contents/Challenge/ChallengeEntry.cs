using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;
using ProjectOne.Localizing;
using ProjectOne.Network;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.UI;
using ProjectOne.UserData;
using ProjectOne.Utils;

namespace ProjectOne.Challenges
{
	// 도전 콘텐츠의 서버 요청 — 시작 · 종료 · 소탕 (도전콘텐츠 설계 8장). 콘텐츠 화면과 결과 창이 같이 쓴다.
	// 로그인하지 않았으면 로컬 판(runId 0)이다.
	public static class ChallengeEntry
	{
		private static UniTaskCompletionSource<ChallengeStartResponse> _startTcs;
		private static UniTaskCompletionSource<ChallengeSettleResponse> _settleTcs;
		private static UniTaskCompletionSource<ChallengeSweepResponse> _sweepTcs;

		// 받은 판. 서버가 거절했으면 안내하고 null.
		public static async UniTask<ChallengeRunDto> StartAsync(int challengeId, int stage, CancellationToken ct)
		{
			if (_startTcs != null)
			{
				return null;
			}

			if (NetworkManager.Instance.IsLoggedIn == false)
			{
				ChallengeRunDto local = new ChallengeRunDto();
				local.challengeId = challengeId;
				local.stage = stage;
				local.seed = Random.Range(1, int.MaxValue);
				local.day = DailyReset.GetResetDay();
				local.isBig = Account.Instance.Challenge.IsBigRun(challengeId, stage);
				return local;
			}

			_startTcs = new UniTaskCompletionSource<ChallengeStartResponse>();
			NetworkManager.Instance.RequestChallengeStart(challengeId, stage, onStarted);
			(bool canceled, ChallengeStartResponse response) = await _startTcs.Task.AttachExternalCancellation(ct).SuppressCancellationThrow();
			_startTcs = null;
			if (canceled == true)
			{
				return null;
			}

			if (response == null || response.run == null)
			{
				UIManager.Instance.ShowAlertMessage(Loc.Get(Localization.Challenge_EnterFailed));
				return null;
			}

			return response.run;
		}

		// 클리어를 정산하고 받은 보상을 rewards 에 담아 지급까지 한다. 서버에 닿지 못했으면 false — 다시 불러 재시도한다.
		public static async UniTask<bool> SettleClearAsync(ChallengeRunDto run, int elapsedMs, List<GrantedReward> rewards, CancellationToken ct)
		{
			_newRecord = false;
			rewards.Clear();
			if (run.runId <= 0)
			{
				Account.Instance.Challenge.ApplyLocalClear(run, elapsedMs, out _newRecord);
				ChallengeRun.CollectLocalRewards(rewards);
				applyRewards(rewards);
				return true;
			}

			_settleTcs = new UniTaskCompletionSource<ChallengeSettleResponse>();
			NetworkManager.Instance.RequestChallengeSettle(run.runId, true, elapsedMs, onSettled);
			ChallengeSettleResponse response = await _settleTcs.Task.AttachExternalCancellation(ct);
			_settleTcs = null;
			if (response == null || response.record == null)
			{
				return false;
			}

			_newRecord = response.newRecord;
			Account.Instance.Challenge.ApplyServer(response.record);
			RewardGranter.FromServer(response.rewards, response.equipments, rewards);
			applyRewards(rewards);
			return true;
		}

		private static bool _newRecord;

		// 마지막 클리어 정산이 새 기록이었는가
		public static bool WasNewRecord
		{
			get { return _newRecord; }
		}

		// 실패한 판을 닫는다 — 줄 것이 없어 응답은 기다리지 않는다.
		public static void SettleFailed(ChallengeRunDto run)
		{
			if (run.runId > 0)
			{
				NetworkManager.Instance.RequestChallengeSettle(run.runId, false, 0, null);
			}
		}

		// 깬 최고 단계를 싸우지 않고 처리한다. 받은 보상은 지급까지 하고 rewards 에 담는다. 실패하면 false.
		public static async UniTask<bool> SweepAsync(int challengeId, List<GrantedReward> rewards, CancellationToken ct)
		{
			rewards.Clear();
			if (_sweepTcs != null)
			{
				return false;
			}

			_sweepTcs = new UniTaskCompletionSource<ChallengeSweepResponse>();
			NetworkManager.Instance.RequestChallengeSweep(challengeId, onSwept);

			// 화면을 닫아도 서버가 준 것은 받아야 한다 — 응답은 끝까지 기다리고, 취소는 그 뒤에 본다.
			ChallengeSweepResponse response = await _sweepTcs.Task;
			_sweepTcs = null;
			if (response == null || response.record == null)
			{
				UIManager.Instance.ShowAlertMessage(Loc.Get(Localization.Challenge_SweepFailed));
				return false;
			}

			Account.Instance.Challenge.ApplyServer(response.record);
			RewardGranter.FromServer(response.rewards, response.equipments, rewards);
			applyRewards(rewards);
			return ct.IsCancellationRequested == false;
		}

		private static void applyRewards(List<GrantedReward> rewards)
		{
			// ApplyAll 은 자동 분해된 장비를 목록에서 바꿔 놓는다 — 창에는 실제로 받은 것이 보인다.
			RewardGranter.ApplyAll(rewards, true);
		}

		private static void onStarted(bool success, ChallengeStartResponse data, string error)
		{
			if (success == false || data == null)
			{
				Debug.LogWarning($"[ChallengeEntry] 입장 거절: {error}");
				data = null;
			}

			if (_startTcs != null)
			{
				_startTcs.TrySetResult(data);
			}
		}

		private static void onSettled(bool success, ChallengeSettleResponse data, string error)
		{
			if (success == false || data == null)
			{
				Debug.LogWarning($"[ChallengeEntry] 클리어 정산 실패: {error}");
				data = null;
			}

			if (_settleTcs != null)
			{
				_settleTcs.TrySetResult(data);
			}
		}

		private static void onSwept(bool success, ChallengeSweepResponse data, string error)
		{
			if (success == false || data == null)
			{
				Debug.LogWarning($"[ChallengeEntry] 소탕 실패: {error}");
				data = null;
			}

			if (_sweepTcs != null)
			{
				_sweepTcs.TrySetResult(data);
			}
		}
	}
}
