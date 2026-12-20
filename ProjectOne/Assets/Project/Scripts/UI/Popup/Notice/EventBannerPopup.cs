using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Localizing;
using ProjectOne.Notice;

namespace ProjectOne.UI
{
	// 이벤트 배너 팝업 (UIPrefab_EventBannerPopup, UI구조 설계 4.5). 레이아웃은 UIToolkit/Popups/Notice/EventBannerPopup.uxml.
	// 접속 때 NoticeEntryFlow 가 이벤트마다 하나씩 띄우고, 공지창 이벤트 탭에서도 연다.
	// "오늘 하루 보지 않기" 는 기록하고 바로 닫는다.
	public sealed class EventBannerPopup : UIPopup<NoticeEntry, NoResult>
	{
		// 배너 폭 — 창 폭 960 에서 본문 좌우 여백 40 씩을 뺀 값(Theme.uss .popup__window · Popups.uss .popup__body).
		// 열리는 순간에는 배치가 끝나지 않아 실제 폭을 읽을 수 없다.
		private const float ImageWidth = 880f;

		// 세로로 긴 그림이 화면을 넘지 않게 — 넘으면 이 높이 안에 비율대로 줄여 넣는다(scale-to-fit).
		private const float MaxImageHeight = 1100f;

		private VisualElement _image;
		private Label _title;
		private Button _link;
		private NoticeEntry _entry;

		protected override void OnBind(VisualElement root)
		{
			_image = root.Q("image");
			_title = root.Q<Label>("title");
			_title.enableRichText = false;
			_link = root.Q<Button>("link");

			_link.clicked += onLinkClicked;
			root.Q<Button>("hide-today").clicked += onHideTodayClicked;
			root.Q<Button>("close").clicked += onCloseClicked;
			root.Q("dim").RegisterCallback<ClickEvent>(onDimClicked);
		}

		protected override void OnShow(NoticeEntry entry)
		{
			_entry = entry;
			_title.text = entry.Title;
			_link.style.display = entry.HasLink ? DisplayStyle.Flex : DisplayStyle.None;
			_link.text = string.IsNullOrEmpty(entry.LinkButtonName) ? Loc.Get(Localization.Notice_Link) : entry.LinkButtonName;
			_image.style.backgroundImage = StyleKeyword.None;

			if (string.IsNullOrEmpty(entry.ImageUrl) == false)
			{
				loadImageAsync(entry.ImageUrl, destroyCancellationToken).Forget();
			}
		}

		// 높이를 그림 비율로 정한다(최대 MaxImageHeight).
		private async UniTaskVoid loadImageAsync(string url, CancellationToken ct)
		{
			Texture2D texture = await NoticeBoard.LoadImageAsync(url, ct);
			if (texture == null || ct.IsCancellationRequested == true)
			{
				return;
			}

			_image.style.backgroundImage = new StyleBackground(texture);
			_image.style.height = Mathf.Min(ImageWidth * texture.height / texture.width, MaxImageHeight);
		}

		private void onLinkClicked()
		{
			if (_entry != null && _entry.HasLink == true)
			{
				Application.OpenURL(_entry.LinkUrl);
			}
		}

		private void onHideTodayClicked()
		{
			if (_entry != null)
			{
				NoticeBoard.HideToday(_entry.Id);
			}

			Close(default);
		}

		private void onCloseClicked()
		{
			Close(default);
		}

		private void onDimClicked(ClickEvent evt)
		{
			Close(default);
		}
	}
}
