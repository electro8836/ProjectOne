using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Event;
using ProjectOne.Field;

namespace ProjectOne.UI
{
	// 필드 정보 패널 (월드진행 설계 3.6) — 필드에서 미니맵·맵 이름 판 자리에
	// 필드 이름 · 월드 난이도 · 클리어한 방 수 · 보스 소환 재화 게이지 · 보스 소환 버튼을 보인다.
	// 방 교체 페이드도 맡는다 — 둘 다 필드에만 있고 같은 이벤트 흐름(FieldDirector)을 받는다.
	public sealed class HudFieldInfo
	{
		// 월드 난이도는 아직 없다 — 생기면 FieldDirector 가 입장 난이도를 들고 여기서 읽는다.
		private const string DifficultyText = "난이도 1";

		private const string SummonText = "보스 소환 (1,000)";
		private const string ReservedText = "소환 예약됨";

		private readonly VisualElement _panel;
		private readonly VisualElement _mapInfo;
		private readonly VisualElement _fade;
		private readonly Label _name;
		private readonly Label _difficulty;
		private readonly Label _cleared;
		private readonly VisualElement _summonFill;
		private readonly Label _summonText;
		private readonly Button _summonButton;
		private readonly Label _summonLabel;

		private int _fieldId;

		public HudFieldInfo(VisualElement root)
		{
			_panel = root.Q("field-info");
			_mapInfo = root.Q("map-info");
			_fade = root.Q("field-fade");
			_name = root.Q<Label>("field-name");
			_difficulty = root.Q<Label>("field-difficulty");
			_cleared = root.Q<Label>("field-cleared");
			_summonFill = root.Q("field-summon-fill");
			_summonText = root.Q<Label>("field-summon-text");
			_summonButton = root.Q<Button>("field-summon");
			_summonLabel = root.Q<Label>("field-summon-label");

			_summonButton.clicked += onSummonClicked;

			EventManager.Instance.Subscribe<FieldEnteredEvent>(onFieldEntered);
			EventManager.Instance.Subscribe<FieldRoomClearedEvent>(onRoomCleared);
			EventManager.Instance.Subscribe<FieldSummonChangedEvent>(onSummonChanged);
			EventManager.Instance.Subscribe<FieldFadeEvent>(onFade);
			EventManager.Instance.Subscribe<GameStateChangedEvent>(onGameStateChanged);

			// HUD 가 이미 진행 중인 필드 위에 세워지면 입장 이벤트를 놓친다 — 지금 상태를 직접 읽는다.
			if (FieldDirector.HasInstance == true && FieldDirector.Instance.CurrentFieldId > 0)
			{
				show(FieldDirector.Instance.CurrentFieldId, FieldDirector.Instance.ClearedCount);
			}
		}

		public void Dispose()
		{
			EventManager.Instance.Unsubscribe<FieldEnteredEvent>(onFieldEntered);
			EventManager.Instance.Unsubscribe<FieldRoomClearedEvent>(onRoomCleared);
			EventManager.Instance.Unsubscribe<FieldSummonChangedEvent>(onSummonChanged);
			EventManager.Instance.Unsubscribe<FieldFadeEvent>(onFade);
			EventManager.Instance.Unsubscribe<GameStateChangedEvent>(onGameStateChanged);
		}

		private void onFieldEntered(FieldEnteredEvent e)
		{
			show(e.FieldId, 0);
		}

		private void onRoomCleared(FieldRoomClearedEvent e)
		{
			_cleared.text = e.ClearedCount.ToString();
		}

		private void onSummonChanged(FieldSummonChangedEvent e)
		{
			refreshSummon();
		}

		// 예약 가능 여부는 FieldDirector 가 판정한다 — 버튼은 누르기만 한다.
		private void onSummonClicked()
		{
			if (FieldDirector.HasInstance == false)
			{
				return;
			}

			FieldDirector.Instance.ReserveBoss();
		}

		private void onFade(FieldFadeEvent e)
		{
			_fade.EnableInClassList("field-fade--dark", e.Dark);
		}

		// 필드를 떠나면 숨기고 맵 이름 판을 돌려준다. 페이드가 걸린 채 씬이 바뀌어도 풀어 둔다.
		private void onGameStateChanged(GameStateChangedEvent e)
		{
			if (HudContexts.FromState(e.StateType) == HudContext.Field)
			{
				return;
			}

			_fieldId = 0;
			_panel.EnableInClassList("field-info--shown", false);
			_mapInfo.EnableInClassList("map-info--field", false);
			_fade.EnableInClassList("field-fade--dark", false);
		}

		private void show(int fieldId, int clearedCount)
		{
			Table_Field.Row field = Table_Field.Get(fieldId);
			if (field == null)
			{
				Debug.LogError($"[HudFieldInfo] Table_Field.Get({fieldId}) == null");
				return;
			}

			_fieldId = fieldId;
			_name.text = field.Name + " " + field.WorldID.ToString() + "-" + field.Order.ToString();
			_difficulty.text = DifficultyText;
			_cleared.text = clearedCount.ToString();
			_panel.EnableInClassList("field-info--shown", true);
			_mapInfo.EnableInClassList("map-info--field", true);
			refreshSummon();
		}

		// 버튼 상태: 예약됨 / 소환 가능(1,000 이상) / 재화 부족·보스방 안(비활성).
		private void refreshSummon()
		{
			if (_fieldId <= 0)
			{
				return;
			}

			int amount = FieldSummonWallet.Get(_fieldId);
			_summonFill.style.width = Length.Percent(Mathf.Clamp01((float)amount / FieldSummonWallet.MaxAmount) * 100f);
			_summonText.text = amount.ToString("N0") + " / " + FieldSummonWallet.MaxAmount.ToString("N0");

			bool reserved = FieldDirector.HasInstance == true && FieldDirector.Instance.IsBossReserved == true;
			bool inBossRoom = FieldDirector.HasInstance == true && FieldDirector.Instance.InBossRoom == true;
			bool ready = reserved == false && inBossRoom == false && amount >= FieldSummonWallet.SummonCost;

			_summonLabel.text = (reserved == true) ? ReservedText : SummonText;
			_summonButton.EnableInClassList("field-summon--reserved", reserved);
			_summonButton.EnableInClassList("field-summon--ready", ready);
			// 예약됨은 눌러도 아무 일 없지만 비활성으로 두면 흐려져 상태가 안 읽힌다.
			_summonButton.SetEnabled(ready == true || reserved == true);
		}
	}
}
