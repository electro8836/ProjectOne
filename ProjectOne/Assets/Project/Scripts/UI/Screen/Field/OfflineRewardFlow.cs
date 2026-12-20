using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using ProjectOne.Field;
using ProjectOne.Network;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.UserData;

namespace ProjectOne.UI
{
	// 오프라인 보상 흐름 (오프라인보상 설계 3장).
	//
	// 필드에 들어갈 때마다 받지 않은 오프라인 보상이 있으면 팝업을 띄운다. [받기] 면 OfflineClaim 을 보내 받은 만큼 반영하고,
	// 닫으면 이번 접속에서는 다시 띄우지 않는다 — 받지 않은 시간은 서버에 남아 다음 접속에 새 시간과 합쳐 다시 뜬다.
	public static class OfflineRewardFlow
	{
		private static readonly List<GrantedReward> _granted = new List<GrantedReward>();

		// 이번 접속에서 닫았다 — 로그인마다 지운다.
		private static bool _dismissed;

		// 팝업이 떠 있거나 수령 응답을 기다리는 중
		private static bool _busy;

		// 수령 응답 — 받은 보상 팝업까지 닫혀야 다음 접속 팝업(이벤트 · 공지)으로 넘어간다
		private static UniTaskCompletionSource _claimTcs;

		// 로그인 직후 — 새로 쌓인 오프라인 시간은 다시 보여 준다. 지난 접속에서 끝나지 못한 팝업 상태도 푼다.
		public static void ResetForLogin()
		{
			_dismissed = false;
			_busy = false;
		}

		// 필드 진입(로딩이 걷힌 뒤)에 부른다. 팝업 · 수령 · 받은 보상 팝업이 모두 끝나면 돌아온다.
		public static async UniTask TryShowAsync()
		{
			if (_busy == true || _dismissed == true || NetworkManager.Instance.IsLoggedIn == false)
			{
				return;
			}

			if (FieldProgress.TryGetOfflineReward(out OfflineReward reward) == false)
			{
				return;
			}

			_busy = true;
			bool claim = await UIManager.Instance.ShowPopupAsync<OfflineRewardPopup, OfflineReward, bool>(UIPopupId.OfflineReward, reward, CancellationToken.None);
			if (claim == false)
			{
				_dismissed = true;
				_busy = false;
				return;
			}

			_granted.Clear();
			_claimTcs = new UniTaskCompletionSource();
			NetworkManager.Instance.RequestOfflineClaim(onClaimed);
			await _claimTcs.Task;

			if (_granted.Count > 0 && UIManager.HasInstance == true)
			{
				// 팝업이 떠 있는 동안 버퍼가 다시 쓰여도 보여 주는 목록이 바뀌지 않게 복사해 넘긴다.
				await UIManager.Instance.ShowRewardPopupAsync(new List<GrantedReward>(_granted), CancellationToken.None);
			}
		}

		private static void onClaimed(bool success, OfflineClaimResponse data, string error)
		{
			_busy = false;

			// 거절 · 통신 실패 — 이번 접속에서는 다시 띄우지 않는다. 받지 않은 시간은 서버에 남는다.
			if (success == false || data == null)
			{
				Debug.LogWarning($"[OfflineRewardFlow] 오프라인 보상 수령 실패: {error}");
				_dismissed = true;
				_claimTcs.TrySetResult();
				return;
			}

			Account.Instance.AddExp(data.exp);
			FieldProgress.ApplyOfflineClaim(data.roomId, data.kills);

			RewardGranter.FromServer(data.rewards, data.equipments, _granted);
			RewardGranter.ApplyAll(_granted, true);
			_claimTcs.TrySetResult();
		}
	}
}
