using UnityEngine.UIElements;
using EDT;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 제단 활성화 버튼 (월드진행 설계 10.6) — 제단 방에 들어서면 필드 정보 판 아래에 뜬다.
	public sealed class HudFieldMove
	{
		private readonly Button _button;
		private readonly Label _text;

		public HudFieldMove(VisualElement root)
		{
			_button = root.Q<Button>("field-move");
			_text = root.Q<Label>("field-move-text");
			_button.clicked += onClicked;

			EventManager.Instance.Subscribe<FieldAltarZoneEvent>(onAltarZone);
			EventManager.Instance.Subscribe<GameStateChangedEvent>(onGameStateChanged);
		}

		public void Dispose()
		{
			EventManager.Instance.Unsubscribe<FieldAltarZoneEvent>(onAltarZone);
			EventManager.Instance.Unsubscribe<GameStateChangedEvent>(onGameStateChanged);
		}

		private void onClicked()
		{
			if (FieldDirector.HasInstance == false)
			{
				return;
			}

			FieldDirector.Instance.OpenAltarPopup();
		}

		private void onAltarZone(FieldAltarZoneEvent e)
		{
			if (e.AltarId == 0)
			{
				hide();
				return;
			}

			_text.text = Loc.Get(Localization.Hud_ActivateAltar);
			_button.EnableInClassList("field-move--shown", true);
		}

		private void onGameStateChanged(GameStateChangedEvent e)
		{
			if (HudContexts.FromState(e.StateType) != HudContext.Field)
			{
				hide();
			}
		}

		private void hide()
		{
			_button.EnableInClassList("field-move--shown", false);
		}
	}
}
