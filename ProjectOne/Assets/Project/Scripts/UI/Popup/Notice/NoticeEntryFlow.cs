using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using ProjectOne.Network;
using ProjectOne.Notice;

namespace ProjectOne.UI
{
	// 접속 때 띄우는 이벤트 배너 · 공지 (UI구조 설계 4.5).
	//
	// 앱을 켜고 처음 필드에 들어갈 때 한 번만 — 오프라인 보상이 끝난 뒤 WorldState 가 부른다.
	// 진행 중인 이벤트를 하나씩 띄우고(오늘 하루 보지 않기 · 배너를 받지 못한 것은 건너뜀), 안 본 공지가 있으면 공지창을 연다.
	// 조회에 실패하면 조용히 넘어간다.
	public static class NoticeEntryFlow
	{
		private static readonly List<NoticeEntry> _banners = new List<NoticeEntry>();

		private static bool _shown;

		public static async UniTask TryShowAsync()
		{
			if (_shown == true || NetworkManager.Instance.IsLoggedIn == false)
			{
				return;
			}

			_shown = true;

			CancellationToken ct = CancellationToken.None;
			bool success = await NoticeBoard.RefreshAsync(ct);
			if (success == false)
			{
				Debug.LogWarning("[NoticeEntryFlow] 공지 · 이벤트 조회에 실패해 접속 안내를 건너뛴다.");
			}

			// 팝업을 닫는 동안 목록이 다시 읽혀도(공지창) 띄울 차례가 바뀌지 않게 복사해 둔다.
			_banners.Clear();
			IReadOnlyList<NoticeEntry> events = NoticeBoard.Events;
			for (int i = 0; i < events.Count; i++)
			{
				_banners.Add(events[i]);
			}

			for (int i = 0; i < _banners.Count; i++)
			{
				await showBannerAsync(_banners[i], ct);
			}

			NoticeEntry unseen = findNewestUnseen();
			if (unseen == null)
			{
				return;
			}

			NoticePopupArgs args;
			args.refresh = false;
			args.focusId = unseen.Id;
			await UIManager.Instance.ShowPopupAsync<NoticePopup, NoticePopupArgs, NoResult>(UIPopupId.Notice, args, ct);
		}

		private static async UniTask showBannerAsync(NoticeEntry entry, CancellationToken ct)
		{
			if (NoticeBoard.IsHiddenToday(entry.Id) == true || string.IsNullOrEmpty(entry.ImageUrl) == true)
			{
				return;
			}

			// 배너가 없는 빈 창을 띄우지 않게 그림을 먼저 받는다. 팝업은 받아 둔 그림을 그대로 쓴다.
			Texture2D image = await NoticeBoard.LoadImageAsync(entry.ImageUrl, ct);
			if (image == null)
			{
				return;
			}

			await UIManager.Instance.ShowPopupAsync<EventBannerPopup, NoticeEntry, NoResult>(UIPopupId.EventBanner, entry, ct);
		}

		// 공지는 최신순이다.
		private static NoticeEntry findNewestUnseen()
		{
			IReadOnlyList<NoticeEntry> notices = NoticeBoard.Notices;
			for (int i = 0; i < notices.Count; i++)
			{
				if (NoticeBoard.IsSeen(notices[i].Id) == false)
				{
					return notices[i];
				}
			}

			return null;
		}
	}
}
