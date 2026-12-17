using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Shared;
using ProjectOne.UserData;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 필드 정보 (월드진행 설계 8장) — 위쪽 가운데에 층 이름 · 방 이름 · 방 게이지를 보인다.
	// 공략 중(클리어 전 방)에는 게이지 자리에 남은 몬스터 수를 보인다 — 막대가 처치할수록 줄어든다(설계 4.2).
	// 층 보스 방에서 공략 처치 수를 채우면 판 아래에 [층 보스 도전] 탭을 매단다.
	// 방 이동 페이드도 맡는다 — 둘 다 필드에만 있고 같은 이벤트 흐름(FieldDirector)을 받는다.
	// 제단 방(설계 10.6)에서는 게이지 자리에 열린 단계를, 판 중에는 단계 · 남은 초 · 목표 진행을 보인다.
	// 받은 의뢰가 걸린 방이면 게이지 아래에 의뢰 진행 줄을 보인다(계급 설계 4.7).
	// 오늘의 변이 방이면 판 아래에 효과 아이콘을 나열한다(월드진행 설계 4.7). 클리어 전 방이면 흐리게 + "클리어 후 적용".
	// 필드에 있는 동안 HUD 루트에 hud--field 를 붙인다 — 미니맵을 숨기고 퀘스트를 판 아래로 내린다(USS).
	public sealed class HudFieldInfo
	{
		private readonly ItemGradeColorTable _gradeColors;
		private readonly ToolkitIconLoader _icons;
		private readonly CancellationToken _ct;
		private readonly VisualElement _mutation;
		private readonly VisualElement _mutationIcons;
		private readonly VisualElement _hud;
		private readonly VisualElement _panel;
		private readonly VisualElement _mapInfo;
		private readonly VisualElement _fade;
		private readonly List<TimeValue> _fadeDuration = new List<TimeValue>(1) { new TimeValue(0f) };
		private readonly Label _floor;
		private readonly Label _room;
		private readonly VisualElement _gaugeFill;
		private readonly Label _gaugeText;
		private readonly Button _gate;
		private readonly VisualElement _contract;
		private readonly Label _contractKind;
		private readonly Label _contractGoal;
		private readonly Label _contractProgress;

		private int _fieldId;

		// 마지막으로 쓴 값 — 같은 값이면 다시 쓰지 않는다.
		private int _shownRoom = -1;
		private int _shownPoints = -1;
		private int _shownMax = -1;
		private FieldRoomState _shownState = FieldRoomState.Locked;

		// 마지막으로 그린 변이 — 같은 변이 · 같은 클리어 상태면 다시 그리지 않는다.
		private RoomMutation _shownMutation;
		private bool _shownMutationPending;

		// 제단 판 진행 — Running 이 false 면 판이 없다.
		private FieldAltarRunEvent _altarRun;

		public HudFieldInfo(VisualElement root, ItemGradeColorTable gradeColors, ToolkitIconLoader icons, CancellationToken ct)
		{
			_gradeColors = gradeColors;
			_icons = icons;
			_ct = ct;
			_mutation = root.Q("field-mutation");
			_mutationIcons = root.Q("field-mutation-icons");
			_hud = root.Q("hud");
			_panel = root.Q("field-info");
			_mapInfo = root.Q("map-info");
			_fade = root.Q("field-fade");
			_floor = root.Q<Label>("field-name");
			_room = root.Q<Label>("field-room");
			_gaugeFill = root.Q("field-gauge-fill");
			_gaugeText = root.Q<Label>("field-gauge-text");
			_gate = root.Q<Button>("field-gate");
			_contract = root.Q("field-contract");
			_contractKind = root.Q<Label>("field-contract-kind");
			_contractGoal = root.Q<Label>("field-contract-goal");
			_contractProgress = root.Q<Label>("field-contract-progress");

			_gate.clicked += onChallengeClicked;

			EventManager.Instance.Subscribe<FieldRoomEnteredEvent>(onRoomEntered);
			EventManager.Instance.Subscribe<FieldProgressChangedEvent>(onProgressChanged);
			EventManager.Instance.Subscribe<FieldEncounterChangedEvent>(onEncounterChanged);
			EventManager.Instance.Subscribe<FieldFadeEvent>(onFade);
			EventManager.Instance.Subscribe<FieldAltarRunEvent>(onAltarRun);
			EventManager.Instance.Subscribe<GameStateChangedEvent>(onGameStateChanged);
			EventManager.Instance.Subscribe<MercenaryChangedEvent>(onMercenaryChanged);

			// HUD 가 이미 진행 중인 필드 위에 세워지면 입장 이벤트를 놓친다 — 지금 상태를 직접 읽는다.
			if (FieldDirector.HasInstance == true && FieldDirector.Instance.CurrentFieldId > 0)
			{
				show(FieldDirector.Instance.CurrentFieldId);
			}
		}

		public void Dispose()
		{
			EventManager.Instance.Unsubscribe<FieldRoomEnteredEvent>(onRoomEntered);
			EventManager.Instance.Unsubscribe<FieldProgressChangedEvent>(onProgressChanged);
			EventManager.Instance.Unsubscribe<FieldEncounterChangedEvent>(onEncounterChanged);
			EventManager.Instance.Unsubscribe<FieldFadeEvent>(onFade);
			EventManager.Instance.Unsubscribe<FieldAltarRunEvent>(onAltarRun);
			EventManager.Instance.Unsubscribe<GameStateChangedEvent>(onGameStateChanged);
			EventManager.Instance.Unsubscribe<MercenaryChangedEvent>(onMercenaryChanged);
		}

		private void onRoomEntered(FieldRoomEnteredEvent e)
		{
			show(e.FieldId);
		}

		private void onProgressChanged(FieldProgressChangedEvent e)
		{
			refresh();
		}

		private void onEncounterChanged(FieldEncounterChangedEvent e)
		{
			refresh();
		}

		private void onMercenaryChanged(MercenaryChangedEvent e)
		{
			refreshContract();
		}

		// 도전 가능 여부는 FieldDirector 가 판정한다 — 버튼은 누르기만 한다.
		private void onChallengeClicked()
		{
			if (FieldDirector.HasInstance == true)
			{
				FieldDirector.Instance.StartChallenge();
			}
		}

		private void onAltarRun(FieldAltarRunEvent e)
		{
			_altarRun = e;
			_shownRoom = -1;
			refresh();
		}

		private void onFade(FieldFadeEvent e)
		{
			_fadeDuration[0] = new TimeValue(e.Seconds);
			_fade.style.transitionDuration = _fadeDuration;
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
			_shownRoom = -1;
			_altarRun = default;
			_panel.EnableInClassList("field-info--shown", false);
			_hud.EnableInClassList("hud--field", false);
			_mapInfo.EnableInClassList("map-info--field", false);
			_fade.EnableInClassList("field-fade--dark", false);
		}

		private void show(int fieldId)
		{
			Table_Field.Row field = Table_Field.Get(fieldId);
			if (field == null)
			{
				Debug.LogError($"[HudFieldInfo] Table_Field.Get({fieldId}) == null");
				return;
			}

			_fieldId = fieldId;
			_floor.text = Loc.Format(Localization.Common_FieldFloor, Loc.Get(field.Name), field.Order);
			_panel.EnableInClassList("field-info--shown", true);
			_hud.EnableInClassList("hud--field", true);
			_mapInfo.EnableInClassList("map-info--field", true);
			refresh();
		}

		private void refresh()
		{
			if (_fieldId <= 0 || FieldDirector.HasInstance == false)
			{
				return;
			}

			FieldDirector director = FieldDirector.Instance;
			FieldRoom room = director.CurrentRoom;
			if (room == null)
			{
				return;
			}

			refreshContract();
			if (director.CurrentAltarId > 0)
			{
				refreshMutation(null, false);
				refreshAltar(director.CurrentAltarId);
				return;
			}

			Table_FieldRoom.Row data = room.Data;
			FieldRoomState state = FieldProgress.GetState(data.ID);
			refreshMutation(FieldProgress.GetMutation(data), state != FieldRoomState.Cleared);
			bool roomChanged = data.ID != _shownRoom || state != _shownState;
			if (roomChanged == true)
			{
				_shownRoom = data.ID;
				_shownState = state;
				_room.text = Loc.Get(data.Name);
			}

			// NPC 방 — 공략 · 게이지가 없다. 게이지 자리에 그 방에 사는 NPC 를 보인다.
			if (data.RoomType == FieldRoomType.Npc)
			{
				if (roomChanged == true)
				{
					setGauge(0f, getNpcLabel(data.ID));
				}

				_gate.EnableInClassList("field-gate--shown", false);
				return;
			}

			if (state != FieldRoomState.Cleared)
			{
				refreshClearing(director, data, roomChanged);
				return;
			}

			// 클리어한 방의 게이지는 한 바퀴마다 바인딩 보상이다.
			int max = data.GaugeMax;
			int points = Mathf.Min(FieldProgress.GetGauge(data.ID), max);
			if (points != _shownPoints || max != _shownMax || roomChanged == true)
			{
				_shownPoints = points;
				_shownMax = max;
				float ratio = (max > 0) ? (float)points / max : 0f;
				_gaugeFill.style.width = Length.Percent(Mathf.Clamp01(ratio) * 100f);
				string percent = Mathf.FloorToInt(ratio * 100f).ToString() + "%";
				_gaugeText.text = Loc.Format(Localization.Hud_RewardGauge, percent);
			}

			_gate.EnableInClassList("field-gate--shown", false);
		}

		// 공략 중 — 남은 몬스터 수. 다 잡으면 수호자 조우 중 / 층 보스 도전 가능을 보인다.
		private void refreshClearing(FieldDirector director, Table_FieldRoom.Row data, bool roomChanged)
		{
			int max = data.ClearKillCount;
			int remaining = Mathf.Max(max - FieldProgress.GetClearKills(data.ID), 0);

			// 수호자는 다 잡으면 바로 나온다 — 조우가 시작되기 전 한 프레임도 조우 중으로 보인다.
			// 조우 중이면 -1 — 남은 수 0 인 층 보스 대기와 구분해 다시 쓴다.
			bool floorBoss = FieldDirector.IsFloorBossRoom(data);
			bool guardian = director.InEncounter == true || (remaining == 0 && floorBoss == false);
			int points = (guardian == true) ? -1 : remaining;
			if (points != _shownPoints || max != _shownMax || roomChanged == true)
			{
				_shownPoints = points;
				_shownMax = max;
				if (guardian == true)
				{
					setGauge(0f, Loc.Get((floorBoss == true) ? Localization.Hud_FloorBossFight : Localization.Hud_GuardianFight));
				}
				else if (remaining == 0)
				{
					setGauge(0f, Loc.Get(Localization.Hud_FloorBossReady));
				}
				else
				{
					setGauge((float)remaining / max, Loc.Format(Localization.Hud_ClearRemain, remaining));
				}
			}

			_gate.EnableInClassList("field-gate--shown", director.CanChallenge == true);
		}

		// 제단 방 — 판 밖: 제단 이름 + 열린 단계 / 최고 단계, 판 중: "N단계 · 남은 S초" + 목표 진행.
		// 판 중 값은 FieldDirector 가 바뀔 때만 이벤트로 보내므로 여기서는 비교 없이 쓴다.
		private void refreshAltar(int altarId)
		{
			_shownPoints = -1;
			_shownMax = -1;
			_gate.EnableInClassList("field-gate--shown", false);

			Table_FieldAltar.Row altar = Table_FieldAltar.Get(altarId);
			if (altar == null)
			{
				return;
			}

			if (_altarRun.Running == false || _altarRun.AltarId != altarId)
			{
				int open = FieldProgress.GetAltarOpenStage(altarId);
				int max = FieldAltarRules.GetMaxStage(altarId);
				_room.text = Loc.Get(altar.Name);
				setGauge((max > 0) ? (float)open / max : 0f, Loc.Format(Localization.Hud_AltarStage, open, max));
				return;
			}

			_room.text = Loc.Format(Localization.Hud_AltarRemain, _altarRun.Stage, _altarRun.RemainSeconds);
			float goal = Mathf.Max(_altarRun.Goal, 1);
			if (altar.AltarType == FieldAltarType.Slaughter)
			{
				setGauge(_altarRun.Progress / goal, Loc.Format(Localization.Hud_AltarKill, _altarRun.Progress, _altarRun.Goal));
			}
			else if (altar.AltarType == FieldAltarType.Elite)
			{
				setGauge(1f - _altarRun.Progress / goal, Loc.Format(Localization.Hud_AltarElite, _altarRun.Progress));
			}
			else
			{
				setGauge(_altarRun.Progress / goal, Loc.Format(Localization.Hud_AltarTargetHp, _altarRun.Progress));
			}
		}

		// 지금 방에 걸린 받은 의뢰 — 종류 칩(등급색 테) · 목표 · 진행. 없으면 줄을 숨긴다.
		// 의뢰 변경(MercenaryChangedEvent)과 방 갱신 때만 불리고, 글자는 같은 값이면 UI Toolkit 이 다시 그리지 않는다.
		private void refreshContract()
		{
			ContractSlotDto slot = null;
			if (_fieldId > 0 && FieldDirector.HasInstance == true && FieldDirector.Instance.CurrentRoom != null && Account.Instance.Mercenary != null)
			{
				ProjectOne.Mercenaries.MercenaryBook book = Account.Instance.Mercenary;
				slot = book.GetSlot(book.FindAcceptedSlot(FieldDirector.Instance.CurrentRoomId));
			}

			Table_Contract.Row row = (slot != null) ? Table_Contract.Get(slot.contractId) : null;
			_contract.EnableInClassList("field-info__contract--shown", row != null);
			if (row == null)
			{
				return;
			}

			_contractKind.text = ContractRowView.FormatKind(row.TargetType);
			ContractRowView.SetBorderColor(_contractKind, ContractRowView.GetGradeColor(_gradeColors, row.Grade));

			// 수배는 목표 문장 둘째 줄(특성)을 빼고 한 줄로 보인다.
			string goal = ContractRowView.FormatGoal(slot);
			int newline = goal.IndexOf('\n');
			_contractGoal.text = (newline >= 0) ? goal.Substring(0, newline) : goal;
			_contractProgress.text = ContractRowView.FormatProgress(slot);
		}

		// 효과 아이콘 줄 — 변이가 없으면 숨긴다.
		private void refreshMutation(RoomMutation mutation, bool pending)
		{
			if (mutation == _shownMutation && pending == _shownMutationPending)
			{
				return;
			}

			_shownMutation = mutation;
			_shownMutationPending = pending;
			_mutation.EnableInClassList("field-mutation--shown", mutation != null);
			_mutation.EnableInClassList("field-mutation--pending", pending);
			_mutationIcons.Clear();
			if (mutation == null)
			{
				return;
			}

			for (int i = 0; i < mutation.effects.Count; i++)
			{
				Table_RoomMutation.Row row = Table_RoomMutation.Get(mutation.effects[i]);
				if (row == null)
				{
					continue;
				}

				VisualElement icon = new VisualElement();
				icon.AddToClassList("field-mutation__icon");
				icon.pickingMode = PickingMode.Ignore;
				_mutationIcons.Add(icon);
				_icons.SetAsync(icon, row.Icon, _ct).Forget();
			}
		}

		// 방에 있는 NPC 의 표시 이름 — NPC 가 없으면 빈 글.
		private static string getNpcLabel(int roomId)
		{
			IReadOnlyList<Table_NpcSpawn.Row> spawns = ProjectOne.Quests.QuestCatalog.GetSpawnsOfRoom(roomId);
			Table_Npc.Row npc = (spawns.Count > 0) ? Table_Npc.Get(spawns[0].NpcID) : null;
			if (npc == null)
			{
				return string.Empty;
			}

			return ProjectOne.Quests.QuestCatalog.GetNpcLabel(npc);
		}

		private void setGauge(float ratio, string text)
		{
			_gaugeFill.style.width = Length.Percent(Mathf.Clamp01(ratio) * 100f);
			_gaugeText.text = text;
		}
	}
}
