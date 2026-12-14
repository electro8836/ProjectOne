using UnityEngine.UIElements;
using EDT;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 방 이동 버튼 (월드진행 설계 7.1) — 히어로가 문 구역에 서면 조이스틱 위에 뜬다.
	// 방 이동은 유저만 한다 — 자동전투는 문으로 걸어가지 않는다.
	//   열린 문   : "<방 이름>으로 이동" (안 가 본 방은 이름을 숨긴다), 출구면 "다음 층으로 이동"
	//   잠긴 문   : 회색 "잠긴 방" — 누를 수 없다
	// 제단 앞에 서면 같은 버튼이 "제단 활성화" 로 바뀐다 (월드진행 설계 10.6) — 문 구역과 제단 구역은 겹치지 않는다.
	public sealed class HudFieldMove
	{
		private readonly Button _button;
		private readonly Label _text;

		// 지금 버튼이 가리키는 제단. 0 이면 문 이동 버튼이다.
		private int _altarId;

		public HudFieldMove(VisualElement root)
		{
			_button = root.Q<Button>("field-move");
			_text = root.Q<Label>("field-move-text");
			_button.clicked += onClicked;

			EventManager.Instance.Subscribe<FieldDoorZoneEvent>(onDoorZone);
			EventManager.Instance.Subscribe<FieldAltarZoneEvent>(onAltarZone);
			EventManager.Instance.Subscribe<GameStateChangedEvent>(onGameStateChanged);
		}

		public void Dispose()
		{
			EventManager.Instance.Unsubscribe<FieldDoorZoneEvent>(onDoorZone);
			EventManager.Instance.Unsubscribe<FieldAltarZoneEvent>(onAltarZone);
			EventManager.Instance.Unsubscribe<GameStateChangedEvent>(onGameStateChanged);
		}

		private void onClicked()
		{
			if (FieldDirector.HasInstance == false)
			{
				return;
			}

			if (_altarId > 0)
			{
				// 제단은 메인 퀘스트로 열린다 — 잠겼으면 안내만 (퀘스트 설계 2.4).
				if (ContentLock.CheckOrNotify(UnlockContent.Altar) == true)
				{
					FieldDirector.Instance.OpenAltarPopup();
				}

				return;
			}

			FieldDirector.Instance.MoveThroughDoor();
		}

		private void onDoorZone(FieldDoorZoneEvent e)
		{
			if (e.TargetRoomId == 0)
			{
				if (_altarId == 0)
				{
					hide();
				}

				return;
			}

			_altarId = 0;
			bool locked = e.Locked;
			_button.SetEnabled(locked == false);
			_button.EnableInClassList("btn--purple", locked == false);
			_button.EnableInClassList("btn--gray", locked == true);
			_text.text = (locked == true) ? Loc.Get(Localization.Hud_LockedRoom) : moveText(e.TargetRoomId);
			_button.EnableInClassList("field-move--shown", true);
		}

		private void onAltarZone(FieldAltarZoneEvent e)
		{
			_altarId = e.AltarId;
			if (_altarId == 0)
			{
				hide();
				return;
			}

			_button.SetEnabled(true);
			_button.EnableInClassList("btn--purple", true);
			_button.EnableInClassList("btn--gray", false);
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
			_altarId = 0;
			_button.EnableInClassList("field-move--shown", false);
		}

		private static string moveText(int targetRoomId)
		{
			if (targetRoomId < 0)
			{
				return Loc.Get(Localization.Hud_MoveNextFloor);
			}

			Table_FieldRoom.Row room = Table_FieldRoom.Get(targetRoomId);
			if (room == null || FieldProgress.IsVisited(targetRoomId) == false)
			{
				return Loc.Get(Localization.Hud_MoveNewRoom);
			}

			return Loc.Format(Localization.Hud_MoveRoom, Loc.Get(room.Name) + directionParticle(Loc.Get(room.Name)));
		}

		// 받침이 있으면 "으로", 없거나 ㄹ 받침이면 "로"
		private static string directionParticle(string word)
		{
			// 조사는 한국어에만 있다.
			if (Loc.Language != GameLanguage.Korean)
			{
				return string.Empty;
			}

			if (string.IsNullOrEmpty(word) == true)
			{
				return "로";	// 번역 제외
			}

			char last = word[word.Length - 1];
			if (last < '가' || last > '힣')	// 번역 제외
			{
				return "로";	// 번역 제외
			}

			int jong = (last - '가') % 28;	// 번역 제외
			return (jong == 0 || jong == 8) ? "로" : "으로";	// 번역 제외
		}
	}
}
