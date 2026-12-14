using UnityEngine;
using UnityEngine.UIElements;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// UI Toolkit 화면의 베이스 (UI구조_설계.md 3.1).
	//
	// UIDocument 를 갖지 않는다. UIManager 가 층(Layer) 루트를 넘겨주면 레이아웃을 생성해 그 아래에 붙인다 —
	// 화면 수만큼 패널이 생기지 않고, 층 정렬·테마·입력이 층 하나로 모인다.
	//
	// 생명주기: Instantiate → Attach(OnBind 1회) → OnOpenAsync → … → OnCloseAsync → Destroy(Detach)
	// 요소 찾기와 Presenter 연결은 Awake 가 아니라 OnBind 에서 한다 — Awake 시점에는 아직 레이아웃이 없다.
	public abstract class ToolkitScreen : UIScreen
	{
		[SerializeField] private VisualTreeAsset _layout;

		// 안전 영역 밖(노치 옆·홈 막대 뒤)까지 채우는 요소 — 바탕 · 팝업 딤.
		private const string SafeBleedClass = "safe-bleed";
		private const string DimClass = "popup__dim";

		private TemplateContainer _root;
		private VisualElement _popupFrame;

		// OnBind 가 끝났는가 — Update·OnDestroy 에서 연결 전 상태를 걸러낸다.
		protected bool IsBound
		{
			get { return _root != null; }
		}

		protected VisualElement Root
		{
			get { return _root; }
		}

		// 층 루트 아래에 붙인다. 처음 붙을 때만 레이아웃을 생성하고 OnBind 를 부른다.
		public void Attach(VisualElement layerRoot)
		{
			if (_layout == null)
			{
				Debug.LogError($"[ToolkitScreen] {name} 의 _layout(UXML)이 비었습니다.");
				return;
			}

			if (_root == null)
			{
				_root = _layout.Instantiate();
				Loc.LocalizeTree(_root);

				// 템플릿 컨테이너는 크기가 없다 — 안전 영역 전체를 덮어야 안쪽의 .screen(absolute 0)이 화면을 채운다.
				_root.style.position = Position.Absolute;
				addScreenBackground();
				applySafeArea();
				SafeArea.Changed += applySafeArea;

				// 컨테이너 자체는 클릭을 받지 않는다 — 빈 영역은 아래 층으로 통과시킨다.
				_root.pickingMode = PickingMode.Ignore;

				OnBind(_root);
			}

			layerRoot.Add(_root);
		}

		// 전체창(.screen)은 안전 영역 안에만 놓인다 — 그 바깥으로 아래 층이 비치지 않게 검은 바탕을 깐다.
		private void addScreenBackground()
		{
			if (_root.Q(className: "screen") == null)
			{
				return;
			}

			VisualElement background = new VisualElement();
			background.AddToClassList(SafeBleedClass);
			background.AddToClassList("screen-back");
			background.pickingMode = PickingMode.Ignore;
			_root.Insert(0, background);
		}

		// 절대 배치한 자식은 부모의 안쪽 여백을 무시한다 — 여백 대신 컨테이너 자체를 안전 영역 크기로 줄이고,
		// 화면 끝까지 채워야 하는 요소만 그만큼 바깥으로 늘린다.
		private void applySafeArea()
		{
			_root.style.left = SafeArea.Left;
			_root.style.right = SafeArea.Right;
			_root.style.top = SafeArea.Top;
			_root.style.bottom = SafeArea.Bottom;

			_root.Query(className: SafeBleedClass).ForEach(stretchToScreen);
			_root.Query(className: DimClass).ForEach(stretchToScreen);
		}

		private static void stretchToScreen(VisualElement element)
		{
			element.style.left = -SafeArea.Left;
			element.style.right = -SafeArea.Right;
			element.style.top = -SafeArea.Top;
			element.style.bottom = -SafeArea.Bottom;
		}

		// 뒤로가기(안드로이드 뒤로 · Esc). 처리했으면 true — false 면 UIManager 가 창을 닫는다.
		// 기본은 닫기 버튼을 누른 것과 같다. 닫기 버튼이 없거나 화면 안에 먼저 닫을 것이 있으면 재정의한다.
		public virtual bool OnBackPressed()
		{
			return PressButton("close");
		}

		// 버튼을 누른 것과 같이 clicked 를 부른다. 그 이름의 버튼이 없으면 false.
		protected bool PressButton(string buttonName)
		{
			Button button = (_root != null) ? _root.Q<Button>(buttonName) : null;
			if (button == null)
			{
				return false;
			}

			using (NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled())
			{
				submit.target = button;
				button.SendEvent(submit);
			}

			return true;
		}

		public void Detach()
		{
			if (_root != null)
			{
				_root.RemoveFromHierarchy();
			}
		}

		// 팝업 등장 — 레이아웃의 .popup(딤 + 창)을 표시하고 한 프레임 뒤에 .popup--open 을 붙여 전환을 건다.
		// display 를 켠 같은 프레임에 붙이면 전환이 생략된다.
		protected void PlayPopupOpen()
		{
			if (_root == null)
			{
				return;
			}

			_popupFrame = _root.Q(className: "popup");
			if (_popupFrame == null)
			{
				return;
			}

			_popupFrame.style.display = DisplayStyle.Flex;
			_popupFrame.schedule.Execute(addPopupOpenClass);
		}

		private void addPopupOpenClass()
		{
			if (_popupFrame != null)
			{
				_popupFrame.AddToClassList("popup--open");
			}
		}

		// 요소 찾기(Q 는 여기서 한 번만) + 입력 연결 + Presenter 연결.
		protected abstract void OnBind(VisualElement root);

		protected virtual void OnDestroy()
		{
			SafeArea.Changed -= applySafeArea;
			Detach();
		}
	}
}
