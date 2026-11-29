using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Reward;
using ProjectOne.Utils;

namespace ProjectOne.UI
{
	// 필드 문 보상 원 (월드진행 설계 3.4) — 열린 문 위에 등급색 원 + 아이콘 + 수량, 엘리트 등은 맨 위 원 테두리에 방 종류 표시.
	// 보상 원은 보스방 3개(위 1 · 아래 2), 나머지 방 1개다.
	// 문이 화면 밖이면 같은 원 묶음을 가장자리에 붙이고 화살표로 방향을 가리킨다.
	//
	// 전투 중에는 아무것도 없다 — 문이 열릴 때(FieldDoorsChangedEvent) 만들고, 다음 방으로 넘어가면 걷는다.
	// 위치는 카메라를 따라 매 프레임 다시 잡되, 픽셀이 달라졌을 때만 스타일을 쓴다.
	public sealed class HudDoorMarkers
	{
		// 가장자리 여백 — 상단 바·퀘스트판·필드 정보 패널 / 하단 네비·궁극기와 겹치지 않게 (설계 3.4)
		// 위 여백은 필드 정보 패널(아래 끝 약 560) 밑에 보스방 3개 묶음의 맨 위 원·표시까지 들어가는 값이다.
		private const float EdgeLeft = 70f;
		private const float EdgeRight = 70f;
		private const float EdgeTop = 720f;
		private const float EdgeBottom = 420f;

		private const int MaxRewards = 3;

		private const string EliteIcon = "btn_icon_skull";
		private const string EventIcon = "btn_icon_chest_1";
		private const string BossIcon = "btn_icon_crown_1";

		// 보스방 3개 배치 — 위 1 · 아래 2 (USS 의 오프셋 클래스)
		private static readonly string[] BossSlotClasses = { "door-orb--boss-top", "door-orb--boss-left", "door-orb--boss-right" };

		private static readonly Color EliteColor = new Color32(196, 58, 70, 255);
		private static readonly Color EventColor = new Color32(214, 160, 30, 255);
		private static readonly Color BossColor = new Color32(150, 18, 40, 255);

		// 보상 원 하나
		private sealed class Slot
		{
			public VisualElement root;
			public VisualElement ring;
			public VisualElement icon;
			public Label count;
		}

		// 문 하나의 원 묶음
		private sealed class Offer
		{
			public VisualElement root;
			public readonly Slot[] slots = new Slot[MaxRewards];
			public VisualElement badge;
			public VisualElement badgeIcon;
			public VisualElement arrow;

			public Vector3 world;
			public Vector2 lastPos = new Vector2(float.MinValue, float.MinValue);
			public bool lastEdge;
			public float lastAngle = float.MinValue;
		}

		private readonly VisualElement _layer;
		private readonly ToolkitIconLoader _icons;
		private readonly ItemGradeColorTable _gradeColors;
		private readonly CancellationToken _ct;

		private readonly List<Offer> _active = new List<Offer>(3);
		private readonly Stack<Offer> _idle = new Stack<Offer>(3);

		public HudDoorMarkers(VisualElement root, ToolkitIconLoader icons, ItemGradeColorTable gradeColors, CancellationToken ct)
		{
			_layer = root.Q("door-markers");
			_icons = icons;
			_gradeColors = gradeColors;
			_ct = ct;

			EventManager.Instance.Subscribe<FieldDoorsChangedEvent>(onDoorsChanged);
			EventManager.Instance.Subscribe<GameStateChangedEvent>(onGameStateChanged);
		}

		public void Dispose()
		{
			EventManager.Instance.Unsubscribe<FieldDoorsChangedEvent>(onDoorsChanged);
			EventManager.Instance.Unsubscribe<GameStateChangedEvent>(onGameStateChanged);
		}

		public void Tick()
		{
			if (_active.Count == 0)
			{
				return;
			}

			Camera cam = Camera.main;
			IPanel panel = _layer.panel;
			if (cam == null || panel == null)
			{
				return;
			}

			Rect area = _layer.layout;
			float minX = EdgeLeft;
			float maxX = area.width - EdgeRight;
			float minY = EdgeTop;
			float maxY = area.height - EdgeBottom;

			for (int i = 0; i < _active.Count; i++)
			{
				Offer offer = _active[i];
				Vector2 pos = RuntimePanelUtils.CameraTransformWorldToPanel(panel, offer.world, cam);
				Vector2 clamped = new Vector2(Mathf.Clamp(pos.x, minX, maxX), Mathf.Clamp(pos.y, minY, maxY));
				bool edge = (clamped - pos).sqrMagnitude > 1f;
				place(offer, clamped, edge, pos);
			}
		}

		private void place(Offer offer, Vector2 pos, bool edge, Vector2 target)
		{
			if (Mathf.Abs(pos.x - offer.lastPos.x) >= 0.5f || Mathf.Abs(pos.y - offer.lastPos.y) >= 0.5f)
			{
				offer.root.style.left = pos.x;
				offer.root.style.top = pos.y;
				offer.lastPos = pos;
			}

			if (edge != offer.lastEdge)
			{
				offer.root.EnableInClassList("door-offer--edge", edge);
				offer.lastEdge = edge;
			}

			if (edge == false)
			{
				return;
			}

			// 패널 좌표는 y 가 아래로 자란다 — 회전도 같은 방향(시계)이라 그대로 쓴다.
			Vector2 dir = target - pos;
			float angle = Mathf.Round(Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg);
			if (angle != offer.lastAngle)
			{
				offer.arrow.style.rotate = new Rotate(new Angle(angle, AngleUnit.Degree));
				offer.lastAngle = angle;
			}
		}

		// ── 생성 / 해제 ───────────────────────────────────────────────

		private void onDoorsChanged(FieldDoorsChangedEvent e)
		{
			clear();
			if (FieldDirector.HasInstance == false)
			{
				return;
			}

			IReadOnlyList<FieldDoorOffer> offers = FieldDirector.Instance.OpenOffers;
			for (int i = 0; i < offers.Count; i++)
			{
				Offer offer = take();
				bind(offer, offers[i]);
				_layer.Add(offer.root);
				_active.Add(offer);
			}
		}

		private void onGameStateChanged(GameStateChangedEvent e)
		{
			clear();
		}

		private void clear()
		{
			for (int i = 0; i < _active.Count; i++)
			{
				_active[i].root.RemoveFromHierarchy();
				_idle.Push(_active[i]);
			}

			_active.Clear();
		}

		private Offer take()
		{
			if (_idle.Count > 0)
			{
				return _idle.Pop();
			}

			Offer offer = new Offer();
			offer.root = addChild(null, "door-offer");
			for (int i = 0; i < MaxRewards; i++)
			{
				Slot slot = new Slot();
				slot.root = addChild(offer.root, "door-orb");
				slot.ring = addChild(slot.root, "door-orb__ring");
				slot.icon = addChild(slot.ring, "door-orb__icon");

				slot.count = new Label();
				slot.count.AddToClassList("door-orb__count");
				slot.count.AddToClassList("hud-text");
				slot.count.pickingMode = PickingMode.Ignore;
				slot.root.Add(slot.count);
				offer.slots[i] = slot;
			}

			// 방 종류 표시는 맨 위(첫) 원에 붙는다.
			offer.badge = addChild(offer.slots[0].root, "door-orb__badge");
			offer.badgeIcon = addChild(offer.badge, "door-orb__badge-icon");

			offer.arrow = addChild(offer.root, "door-orb__arrow");
			addChild(offer.arrow, "door-orb__arrow-head");
			return offer;
		}

		private static VisualElement addChild(VisualElement parent, string className)
		{
			VisualElement element = new VisualElement();
			element.AddToClassList(className);
			element.pickingMode = PickingMode.Ignore;
			if (parent != null)
			{
				parent.Add(element);
			}

			return element;
		}

		private void bind(Offer offer, FieldDoorOffer data)
		{
			offer.world = data.door.MarkerPosition;
			offer.lastPos = new Vector2(float.MinValue, float.MinValue);
			offer.lastAngle = float.MinValue;
			offer.lastEdge = false;
			offer.root.EnableInClassList("door-offer--edge", false);

			// 보스방은 3개, 나머지는 1개만 보인다 (보상 목록이 더 길어도 앞에서부터).
			bool boss = data.roomType == FieldRoomType.Boss;
			int shown = boss == true ? Mathf.Min(MaxRewards, data.rewards.Count) : Mathf.Min(1, data.rewards.Count);
			if (shown == 0)
			{
				shown = 1;
			}

			for (int i = 0; i < MaxRewards; i++)
			{
				Slot slot = offer.slots[i];
				for (int c = 0; c < BossSlotClasses.Length; c++)
				{
					slot.root.EnableInClassList(BossSlotClasses[c], boss == true && shown > 1 && c == i);
				}

				if (i >= shown)
				{
					slot.root.style.display = DisplayStyle.None;
					continue;
				}

				slot.root.style.display = DisplayStyle.Flex;
				bindReward(slot, (i < data.rewards.Count) ? data.rewards[i] : default(GrantedReward));
			}

			bindBadge(offer, data.roomType);
		}

		private void bindReward(Slot slot, GrantedReward reward)
		{
			ItemGradeType grade = ItemGradeType.Normal;
			string icon = string.Empty;
			string count = string.Empty;

			if (reward.type == RewardType.Currency)
			{
				Table_Currency.Row row = Table_Currency.Get(reward.currency);
				icon = (row != null) ? row.Icon : string.Empty;
				count = NumberFormat.ToShort(reward.count);
			}
			else if (reward.type != RewardType.None)
			{
				Table_Item.Row row = Table_Item.Get(reward.itemId);
				icon = (row != null) ? row.Icon : string.Empty;
				count = "x" + reward.count.ToString();
				if (reward.equipment != null)
				{
					grade = reward.equipment.grade;
				}
				else if (row != null)
				{
					grade = row.Grade;
				}
			}

			Color ringColor = (_gradeColors != null) ? _gradeColors.Get(grade).border : Color.white;
			slot.ring.style.borderTopColor = ringColor;
			slot.ring.style.borderBottomColor = ringColor;
			slot.ring.style.borderLeftColor = ringColor;
			slot.ring.style.borderRightColor = ringColor;

			slot.count.text = count;
			slot.count.style.display = string.IsNullOrEmpty(count) == true ? DisplayStyle.None : DisplayStyle.Flex;
			_icons.SetAsync(slot.icon, icon, _ct).Forget();
		}

		// 일반방은 표시가 없다.
		private void bindBadge(Offer offer, FieldRoomType roomType)
		{
			string icon;
			Color color;
			if (roomType == FieldRoomType.Elite)
			{
				icon = EliteIcon;
				color = EliteColor;
			}
			else if (roomType == FieldRoomType.Event)
			{
				icon = EventIcon;
				color = EventColor;
			}
			else if (roomType == FieldRoomType.Boss)
			{
				icon = BossIcon;
				color = BossColor;
			}
			else
			{
				offer.badge.EnableInClassList("door-orb__badge--shown", false);
				return;
			}

			offer.badge.style.borderTopColor = color;
			offer.badge.style.borderBottomColor = color;
			offer.badge.style.borderLeftColor = color;
			offer.badge.style.borderRightColor = color;
			offer.badge.EnableInClassList("door-orb__badge--shown", true);
			_icons.SetAsync(offer.badgeIcon, icon, _ct).Forget();
		}
	}
}
