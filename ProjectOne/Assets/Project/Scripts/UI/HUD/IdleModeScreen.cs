using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Localizing;
using ProjectOne.Settings;
using ProjectOne.Shared;
using ProjectOne.UserData;

namespace ProjectOne.UI
{
	// 방치 모드 화면(UIPrefab_IdleMode, UI Toolkit). 레이아웃은 UIToolkit/HUD/IdleMode/IdleMode.uxml.
	//
	// 필드 사냥은 그대로 돌고 화면만 검게 덮는다. 게임 화면은 카메라 cullingMask 를 비워 그리지 않고,
	// 프레임도 낮춘다. 다른 층을 숨기고 되돌리는 일은 UIManager 가 한다.
	// 얻은 것은 방치를 시작한 뒤의 몫만 센다. 글자는 1초에 한 번, 바뀐 것만 다시 쓴다.
	public sealed class IdleModeScreen : ToolkitScreen
	{
		private const int IdleFrameRate = 30;
		private const int IdleRenderInterval = 3;		// 화면은 3프레임에 한 번만 그린다
		private const float ReleaseRatio = 0.9f;		// 손잡이를 이만큼 밀면 풀린다
		private const int NoPointer = -1;
		private const int MaxJackpotLines = 3;

		// 공략 상태 표시 값 — 0 이상은 남은 몬스터 수
		private const int NoStatus = int.MinValue;
		private const int StatusHunting = -1;
		private const int StatusFight = -2;

		public event System.Action OnReleased;

		private Label _clock;
		private Label _elapsed;
		private Label _room;
		private VisualElement _gaugeFill;
		private Label _gaugeText;
		private Label _goldText;
		private Label _expText;
		private Label _killText;
		private Label _equipmentText;
		private Label _bag;
		private Label _jackpot;
		private VisualElement _slide;
		private VisualElement _knob;

		private float _startedAt;
		private int _startExp;
		private long _gold;
		private int _exp;
		private int _kill;
		private int _equipment;
		private readonly List<string> _jackpots = new List<string>(MaxJackpotLines);	// 최근 대박 보상, 새것이 위

		// 마지막으로 쓴 값 — 같은 값이면 다시 쓰지 않는다.
		private int _shownClock = -1;
		private int _shownElapsed = -1;
		private int _shownRoom = -1;
		private int _shownGauge = -1;
		private int _shownStatus = NoStatus;
		private long _shownGold = -1;
		private int _shownExp = -1;
		private int _shownKill = -1;
		private int _shownEquipment = -1;
		private int _shownBag = -1;

		private int _pointerId = NoPointer;
		private float _dragStartX;

		private Camera _camera;
		private int _cullingMask;

		protected override void OnBind(VisualElement root)
		{
			_clock = root.Q<Label>("clock");
			_elapsed = root.Q<Label>("elapsed");
			_room = root.Q<Label>("room");
			_gaugeFill = root.Q("gauge-fill");
			_gaugeText = root.Q<Label>("gauge-text");
			_goldText = root.Q<Label>("gold");
			_expText = root.Q<Label>("exp");
			_killText = root.Q<Label>("kill");
			_equipmentText = root.Q<Label>("equipment");
			_bag = root.Q<Label>("bag");
			_jackpot = root.Q<Label>("jackpot");
			_slide = root.Q("slide");
			_knob = root.Q("knob");

			_slide.RegisterCallback<PointerDownEvent>(onSlideDown);
			_slide.RegisterCallback<PointerMoveEvent>(onSlideMove);
			_slide.RegisterCallback<PointerUpEvent>(onSlideUp);
			_slide.RegisterCallback<PointerCaptureOutEvent>(onSlideCaptureOut);

			_startedAt = Time.realtimeSinceStartup;
			_startExp = Account.Instance.Character.TotalExp;

			EventManager.Instance.Subscribe<RewardAcquiredEvent>(onRewardAcquired);
			EventManager.Instance.Subscribe<EquipmentAutoDecomposedEvent>(onEquipmentAutoDecomposed);
			EventManager.Instance.Subscribe<MonsterKillEvent>(onMonsterKill);
			EventManager.Instance.Subscribe<JackpotDropEvent>(onJackpotDrop);

			stopRendering();
			refresh();
			root.schedule.Execute(refresh).Every(1000);
		}

		protected override void OnDestroy()
		{
			if (IsBound == true)
			{
				EventManager.Instance.Unsubscribe<RewardAcquiredEvent>(onRewardAcquired);
				EventManager.Instance.Unsubscribe<EquipmentAutoDecomposedEvent>(onEquipmentAutoDecomposed);
				EventManager.Instance.Unsubscribe<MonsterKillEvent>(onMonsterKill);
				EventManager.Instance.Unsubscribe<JackpotDropEvent>(onJackpotDrop);
				resumeRendering();
			}

			base.OnDestroy();
		}

		// ── 그리기 줄이기 ─────────────────────────────────────────────

		// 카메라를 끄지 않고 그릴 대상만 비운다 — 끄면 Camera.main 을 찾는 코드가 카메라를 잃는다.
		private void stopRendering()
		{
			_camera = Camera.main;
			if (_camera != null)
			{
				_cullingMask = _camera.cullingMask;
				_camera.cullingMask = 0;
			}

			Application.targetFrameRate = IdleFrameRate;
			OnDemandRendering.renderFrameInterval = IdleRenderInterval;
		}

		private void resumeRendering()
		{
			// 끌던 중에 닫히면 화면이 떨어지면서 이 콜백이 그리기 간격을 다시 늘린다.
			_slide.UnregisterCallback<PointerCaptureOutEvent>(onSlideCaptureOut);
			OnDemandRendering.renderFrameInterval = 1;

			// 씬이 바뀌어 닫히는 경우 카메라는 이미 없다.
			if (_camera != null)
			{
				_camera.cullingMask = _cullingMask;
			}

			SettingsManager.Instance.ApplyFrameRate();
		}

		// ── 집계 ──────────────────────────────────────────────────────

		private void onRewardAcquired(RewardAcquiredEvent e)
		{
			if (e.IsEquipment == true)
			{
				_equipment += e.Count;
			}
			else if (e.Currency == EDT.Currency.Gold)
			{
				_gold += e.Count;
			}
		}

		private void onEquipmentAutoDecomposed(EquipmentAutoDecomposedEvent e)
		{
			_equipment++;
		}

		private void onMonsterKill(MonsterKillEvent e)
		{
			_kill++;
		}

		private void onJackpotDrop(JackpotDropEvent e)
		{
			if (_jackpots.Count >= MaxJackpotLines)
			{
				_jackpots.RemoveAt(_jackpots.Count - 1);
			}

			_jackpots.Insert(0, JackpotText.Format(e.Reward));
			_jackpot.text = string.Join("\n", _jackpots);
		}

		// ── 표시 ──────────────────────────────────────────────────────

		private void refresh()
		{
			System.DateTime now = System.DateTime.Now;
			int clock = now.Hour * 60 + now.Minute;
			if (clock != _shownClock)
			{
				_shownClock = clock;
				_clock.text = now.ToString("HH:mm", CultureInfo.InvariantCulture);
			}

			int elapsed = Mathf.FloorToInt((Time.realtimeSinceStartup - _startedAt) / 60f);
			if (elapsed != _shownElapsed)
			{
				_shownElapsed = elapsed;
				string time = (elapsed >= 60) ? Loc.Format(Localization.Time_HourMinute, elapsed / 60, elapsed % 60) : Loc.Format(Localization.Time_Minute, elapsed);
				_elapsed.text = Loc.Format(Localization.Idle_Elapsed, time);
			}

			refreshRoom();
			refreshGains();
		}

		private void refreshRoom()
		{
			if (FieldDirector.HasInstance == false || FieldDirector.Instance.CurrentRoom == null)
			{
				return;
			}

			FieldDirector director = FieldDirector.Instance;
			Table_FieldRoom.Row data = director.CurrentRoom.Data;
			if (data.ID != _shownRoom)
			{
				_shownRoom = data.ID;
				Table_Field.Row field = Table_Field.Get(director.CurrentFieldId);
				_room.text = Loc.Format(Localization.Common_FieldFloor, Loc.Get(field.Name), field.Order) + " · " + Loc.Get(data.Name);
				_shownStatus = NoStatus;
			}

			// 공략 중이면 HUD 와 같이 남은 몬스터 수(수호자 · 층 보스 단계)를, 클리어한 방이면 보상 게이지를 보인다.
			int status = StatusHunting;
			bool floorBoss = false;
			int gauge;
			if (director.CurrentAltarId == 0 && FieldProgress.GetState(data.ID) != FieldRoomState.Cleared)
			{
				int max = data.ClearKillCount;
				int remaining = Mathf.Max(max - FieldProgress.GetClearKills(data.ID), 0);
				floorBoss = FieldDirector.IsFloorBossRoom(data);
				bool fight = director.InEncounter == true || (remaining == 0 && floorBoss == false);
				status = (fight == true) ? StatusFight : remaining;
				gauge = (fight == true || max <= 0) ? 0 : Mathf.Clamp(Mathf.FloorToInt(100f * remaining / max), 0, 100);
			}
			else
			{
				gauge = (data.GaugeMax > 0) ? Mathf.Clamp(Mathf.FloorToInt(100f * FieldProgress.GetGauge(data.ID) / data.GaugeMax), 0, 100) : 0;
			}

			if (gauge != _shownGauge)
			{
				_shownGauge = gauge;
				_gaugeFill.style.width = Length.Percent(gauge);
			}

			if (status != _shownStatus)
			{
				_shownStatus = status;
				refreshStatus(status, floorBoss);
			}
		}

		private void refreshStatus(int status, bool floorBoss)
		{
			_gaugeText.style.display = (status == StatusHunting) ? DisplayStyle.None : DisplayStyle.Flex;
			if (status == StatusFight)
			{
				_gaugeText.text = Loc.Get((floorBoss == true) ? Localization.Hud_FloorBossFight : Localization.Hud_GuardianFight);
			}
			else if (status == 0)
			{
				_gaugeText.text = Loc.Get(Localization.Hud_FloorBossReady);
			}
			else if (status > 0)
			{
				_gaugeText.text = Loc.Format(Localization.Hud_ClearRemain, status);
			}
		}

		private void refreshGains()
		{
			if (_gold != _shownGold)
			{
				_shownGold = _gold;
				_goldText.text = "+" + _gold.ToString("N0", CultureInfo.InvariantCulture);
			}

			// 서버 정산이 경험치를 잠깐 낮춰 맞출 수 있다 — 보여 준 값은 줄이지 않는다.
			_exp = Mathf.Max(_exp, Account.Instance.Character.TotalExp - _startExp);
			if (_exp != _shownExp)
			{
				_shownExp = _exp;
				_expText.text = "+" + _exp.ToString("N0", CultureInfo.InvariantCulture);
			}

			if (_kill != _shownKill)
			{
				_shownKill = _kill;
				_killText.text = _kill.ToString("N0", CultureInfo.InvariantCulture);
			}

			if (_equipment != _shownEquipment)
			{
				_shownEquipment = _equipment;
				_equipmentText.text = "+" + _equipment.ToString("N0", CultureInfo.InvariantCulture);
			}

			int bag = Account.Instance.Inventory.InventoryCount;
			if (bag != _shownBag)
			{
				_shownBag = bag;
				_bag.text = Loc.Format(Localization.Idle_Bag, bag, Account.Instance.Inventory.InventoryCapacity);
			}
		}

		// ── 밀어서 해제 ───────────────────────────────────────────────

		// 손잡이에서 시작한 끌기만 받는다 — 주머니 속 스침으로 풀리지 않게.
		private void onSlideDown(PointerDownEvent evt)
		{
			if (_pointerId != NoPointer || _knob.worldBound.Contains(evt.position) == false)
			{
				return;
			}

			_pointerId = evt.pointerId;
			_dragStartX = evt.position.x;
			_slide.CapturePointer(_pointerId);

			// 끄는 동안은 손을 따라와야 하므로 매 프레임 그린다.
			OnDemandRendering.renderFrameInterval = 1;
		}

		private void onSlideMove(PointerMoveEvent evt)
		{
			if (evt.pointerId != _pointerId)
			{
				return;
			}

			_knob.style.translate = new Translate(Mathf.Clamp(evt.position.x - _dragStartX, 0f, getSlideRange()), 0f);
		}

		private void onSlideUp(PointerUpEvent evt)
		{
			if (evt.pointerId != _pointerId)
			{
				return;
			}

			bool released = evt.position.x - _dragStartX >= getSlideRange() * ReleaseRatio;
			_slide.ReleasePointer(_pointerId);
			if (released == true && OnReleased != null)
			{
				OnReleased();
			}
		}

		// 놓거나 끌기가 끊기면 제자리로 돌린다.
		private void onSlideCaptureOut(PointerCaptureOutEvent evt)
		{
			_pointerId = NoPointer;
			_knob.style.translate = new Translate(0f, 0f);
			OnDemandRendering.renderFrameInterval = IdleRenderInterval;
		}

		// 손잡이가 움직일 수 있는 거리 — 왼쪽 여백만큼 오른쪽도 남긴다.
		private float getSlideRange()
		{
			return _slide.contentRect.width - _knob.resolvedStyle.width - _knob.resolvedStyle.left * 2f;
		}
	}
}
