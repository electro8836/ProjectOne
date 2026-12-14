using UnityEngine;
using UnityEngine.UIElements;

namespace ProjectOne.UI
{
	// 오픈소스 고지 팝업(UIPrefab_OpenSourcePopup, UI Toolkit). 레이아웃은 UIToolkit/Popups/Settings/OpenSourcePopup.uxml.
	// 고지 파일(OpenSourceNotices.txt)은 빈 줄로 문단을 나누고, "# " 으로 시작하는 문단이 제목이다.
	// 글자 요소 하나에 담을 수 있는 글자 수가 정해져 있어 문단마다 요소를 하나씩 만든다.
	public sealed class OpenSourcePopup : UIPopup<NoResult, NoResult>
	{
		private const string TitlePrefix = "# ";

		[SerializeField] private TextAsset _notices;

		protected override void OnBind(VisualElement root)
		{
			ScrollView scroll = root.Q<ScrollView>("scroll");
			scroll.AddManipulator(new ScrollDragManipulator(scroll));

			VisualElement list = root.Q("notices");
			string[] paragraphs = _notices.text.Replace("\r", string.Empty).Split("\n\n");
			for (int i = 0; i < paragraphs.Length; i++)
			{
				addParagraph(list, paragraphs[i]);
			}

			root.Q<Button>("close").clicked += onCloseClicked;
			root.Q("dim").RegisterCallback<ClickEvent>(onDimClicked);
		}

		protected override void OnShow(NoResult args)
		{
		}

		private static void addParagraph(VisualElement list, string text)
		{
			bool isTitle = text.StartsWith(TitlePrefix);

			Label label = new Label(isTitle ? text.Substring(TitlePrefix.Length) : text);
			label.enableRichText = false;
			label.AddToClassList("notices__text");
			label.EnableInClassList("notices__title", isTitle);
			list.Add(label);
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
