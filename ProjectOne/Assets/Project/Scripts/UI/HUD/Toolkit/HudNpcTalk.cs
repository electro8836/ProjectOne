using System.Threading;
using Cysharp.Threading.Tasks;
using EDT;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.UIElements;
using ProjectOne.Npcs;
using ProjectOne.Quests;
using ProjectOne.Town;
using ProjectOne.UserData;

namespace ProjectOne.UI
{
	// 마을 NPC 대화 (퀘스트 설계 7.5).
	//
	// 히어로가 NPC 반경 안에 들어오면 그 NPC 머리 위에 "대화" 칩이 뜨고, 누르면 양피지 말풍선이 열린다.
	// 말풍선을 누르면 다음 장, 마지막 장에서 누르면 닫힌다. 마지막 장에는 NPC 기능 버튼(상점·제작·보관함)이 붙는다.
	// 말풍선 밖을 누르거나 NPC 에서 멀어지면 닫힌다.
	//
	// 월드 UI(UGUI)가 아니라 HUD 에 두는 이유 — HUD 빈 곳의 터치는 아래 조이스틱이 받으므로, 월드 캔버스 버튼은 눌리지 않는다.
	// 위치는 카메라가 이번 프레임 위치로 옮겨진 뒤(CinemachineCore.CameraUpdatedEvent) 잡는다 — Update 에서 잡으면 한 프레임 늦어 떨린다.
	public sealed class HudNpcTalk
	{
		// 이 거리 안의 가장 가까운 NPC 가 대화 대상이 된다 (히어로 발밑 ↔ NPC 발밑, 월드 유닛)
		private const float EnterRadius = 1.6f;

		// 대상에서 이만큼 멀어져야 놓는다 — 경계에서 칩이 깜빡이지 않게 들어올 때보다 넉넉하다.
		private const float LeaveRadius = 2.0f;

		// 말풍선 폭(USS .npc-bubble 과 같다)과 화면 가장자리 여백 — 말풍선이 화면 밖으로 나가지 않게 좌우를 당긴다.
		private const float BubbleWidth = 640f;
		private const float EdgeMargin = 16f;

		private readonly VisualElement _layer;
		private readonly VisualElement _anchor;
		private readonly VisualElement _chipGroup;
		private readonly Button _chip;
		private readonly VisualElement _bubbleGroup;
		private readonly VisualElement _bubble;
		private readonly Label _name;
		private readonly Label _text;
		private readonly VisualElement _next;
		private readonly Button _action;
		private readonly CancellationToken _ct;

		private NpcUnit _target;
		private string[] _pages;
		private int _page;
		private bool _talking;

		private VisualElement _pointerRoot;
		private Vector2 _lastPos = new Vector2(float.MinValue, float.MinValue);
		private float _lastBubbleLeft = float.MinValue;

		public HudNpcTalk(VisualElement root, CancellationToken ct)
		{
			_ct = ct;
			_layer = root.Q("npc-talk");
			_anchor = root.Q("npc-anchor");
			_chipGroup = root.Q("npc-chip-group");
			_chip = root.Q<Button>("npc-chip");
			_bubbleGroup = root.Q("npc-bubble-group");
			_bubble = root.Q("npc-bubble");
			_name = root.Q<Label>("npc-name");
			_text = root.Q<Label>("npc-text");
			_next = root.Q("npc-next");
			_action = root.Q<Button>("npc-action");

			_chip.clicked += onChipClicked;
			_action.clicked += onActionClicked;
			_bubble.RegisterCallback<ClickEvent>(onBubbleClicked);
			_layer.RegisterCallback<AttachToPanelEvent>(onAttachToPanel);
			_layer.RegisterCallback<DetachFromPanelEvent>(onDetachFromPanel);
			CinemachineCore.CameraUpdatedEvent.AddListener(onCameraUpdated);

			if (_layer.panel != null)
			{
				hookPointer(_layer.panel.visualTree);
			}

			_anchor.style.display = DisplayStyle.None;
			_chipGroup.style.display = DisplayStyle.None;
			_bubbleGroup.style.display = DisplayStyle.None;
		}

		public void Dispose()
		{
			_chip.clicked -= onChipClicked;
			_action.clicked -= onActionClicked;
			_bubble.UnregisterCallback<ClickEvent>(onBubbleClicked);
			_layer.UnregisterCallback<AttachToPanelEvent>(onAttachToPanel);
			_layer.UnregisterCallback<DetachFromPanelEvent>(onDetachFromPanel);
			CinemachineCore.CameraUpdatedEvent.RemoveListener(onCameraUpdated);
			hookPointer(null);
		}

		// 대상 고르기 — NPC 는 마을에 몇 명뿐이라 매 프레임 거리만 비교한다. 표시는 대상이 바뀔 때만 다시 쓴다.
		public void Tick()
		{
			NpcUnit next = pickTarget();
			if (next == _target)
			{
				return;
			}

			closeBubble();
			_target = next;
			_lastPos = new Vector2(float.MinValue, float.MinValue);
			_anchor.style.display = _target != null ? DisplayStyle.Flex : DisplayStyle.None;
			_chipGroup.style.display = _target != null ? DisplayStyle.Flex : DisplayStyle.None;
		}

		private NpcUnit pickTarget()
		{
			if (TownDirector.HasInstance == false || TownDirector.Instance.Hero == null)
			{
				return null;
			}

			Vector2 heroPos = TownDirector.Instance.Hero.transform.position;

			// 지금 대상은 놓는 반경 안이면 그대로 둔다. 파괴된 NPC(소멸 조건)는 Unity null 로 걸러진다.
			if (_target != null && ((Vector2)_target.transform.position - heroPos).sqrMagnitude <= LeaveRadius * LeaveRadius)
			{
				return _target;
			}

			NpcUnit best = null;
			float bestSqr = EnterRadius * EnterRadius;
			for (int i = 0; i < NpcUnit.Active.Count; i++)
			{
				NpcUnit npc = NpcUnit.Active[i];
				float sqr = ((Vector2)npc.transform.position - heroPos).sqrMagnitude;
				if (sqr <= bestSqr)
				{
					best = npc;
					bestSqr = sqr;
				}
			}

			return best;
		}

		// ── 대화 ──────────────────────────────────────────────────────

		private void onChipClicked()
		{
			if (_target == null || _target.Row == null)
			{
				return;
			}

			string[] pages = QuestCatalog.ResolveDialog(_target.NpcId, Account.Instance.Quests);

			// 대사가 없는 NPC 는 말풍선 없이 바로 기능 화면으로 간다.
			if (pages == null || pages.Length == 0)
			{
				openFunction(_target.Row.NpcType);
				return;
			}

			_pages = pages;
			_page = 0;
			_talking = true;
			_name.text = string.IsNullOrEmpty(_target.Row.Title) == true ? _target.Row.Name : _target.Row.Title + " " + _target.Row.Name;
			_action.text = getActionLabel(_target.Row.NpcType);
			_target.SetNameVisible(false);
			_chipGroup.style.display = DisplayStyle.None;
			_bubbleGroup.style.display = DisplayStyle.Flex;
			_lastBubbleLeft = float.MinValue;
			showPage();
		}

		private void showPage()
		{
			bool last = _page >= _pages.Length - 1;
			_text.text = _pages[_page];
			_next.style.display = last == false ? DisplayStyle.Flex : DisplayStyle.None;
			bool hasAction = last == true && UIScreenCatalog.FromNpcType(_target.Row.NpcType) != UIScreenId.None;
			_action.style.display = hasAction == true ? DisplayStyle.Flex : DisplayStyle.None;
		}

		// 기능 버튼 클릭도 말풍선까지 올라오므로 걸러 낸다.
		private void onBubbleClicked(ClickEvent evt)
		{
			if (_talking == false || isWithin(evt.target as VisualElement, _action) == true)
			{
				return;
			}

			if (_page >= _pages.Length - 1)
			{
				closeBubble();
				return;
			}

			_page++;
			showPage();
		}

		private void onActionClicked()
		{
			if (_target == null || _target.Row == null)
			{
				return;
			}

			NpcType type = _target.Row.NpcType;
			closeBubble();
			openFunction(type);
		}

		private void closeBubble()
		{
			if (_talking == false)
			{
				return;
			}

			_talking = false;
			_pages = null;
			_bubbleGroup.style.display = DisplayStyle.None;
			if (_target != null)
			{
				_target.SetNameVisible(true);
				_chipGroup.style.display = DisplayStyle.Flex;
			}
		}

		// 말풍선 밖을 누르면 닫는다 — 조이스틱이 받는 빈 곳 터치도 같은 패널이라 여기로 먼저 내려온다.
		private void onPointerDown(PointerDownEvent evt)
		{
			if (_talking == true && isWithin(evt.target as VisualElement, _bubble) == false)
			{
				closeBubble();
			}
		}

		// 상점·제작은 네비게이션 탭을 누른 것과 같다(잠금 안내 포함). 창고지기는 장비 화면을 연 뒤 보관함을 펼친다.
		private void openFunction(NpcType type)
		{
			UIScreenId screen = UIScreenCatalog.FromNpcType(type);
			if (screen == UIScreenId.None)
			{
				return;
			}

			openFunctionAsync(screen, type == NpcType.Storage).Forget();
		}

		private async UniTaskVoid openFunctionAsync(UIScreenId screen, bool openStash)
		{
			UIScreen opened = await UIManager.Instance.OpenTabAsync(screen, _ct);
			if (openStash == false)
			{
				return;
			}

			EquipmentToolkitUI equipment = opened as EquipmentToolkitUI;
			if (equipment != null)
			{
				equipment.OpenStash();
			}
		}

		private static string getActionLabel(NpcType type)
		{
			switch (type)
			{
				case NpcType.Shop:
					return "상점 열기";

				case NpcType.Blacksmith:
					return "제작 열기";

				case NpcType.Storage:
					return "보관함 열기";
			}

			return string.Empty;
		}

		private static bool isWithin(VisualElement element, VisualElement root)
		{
			while (element != null)
			{
				if (element == root)
				{
					return true;
				}

				element = element.hierarchy.parent;
			}

			return false;
		}

		// ── 패널 입력 연결 ─────────────────────────────────────────────

		private void onAttachToPanel(AttachToPanelEvent evt)
		{
			hookPointer(_layer.panel.visualTree);
		}

		private void onDetachFromPanel(DetachFromPanelEvent evt)
		{
			hookPointer(null);
		}

		private void hookPointer(VisualElement root)
		{
			if (_pointerRoot == root)
			{
				return;
			}

			if (_pointerRoot != null)
			{
				_pointerRoot.UnregisterCallback<PointerDownEvent>(onPointerDown, TrickleDown.TrickleDown);
			}

			_pointerRoot = root;
			if (_pointerRoot != null)
			{
				_pointerRoot.RegisterCallback<PointerDownEvent>(onPointerDown, TrickleDown.TrickleDown);
			}
		}

		// ── 위치 ───────────────────────────────────────────────────

		private void onCameraUpdated(CinemachineBrain brain)
		{
			if (_target == null)
			{
				return;
			}

			Camera cam = brain.OutputCamera;
			IPanel panel = _layer.panel;
			if (cam == null || panel == null)
			{
				return;
			}

			Vector2 pos = _layer.WorldToLocal(RuntimePanelUtils.CameraTransformWorldToPanel(panel, _target.BubblePosition, cam));
			if (Mathf.Abs(pos.x - _lastPos.x) >= 0.5f || Mathf.Abs(pos.y - _lastPos.y) >= 0.5f)
			{
				_anchor.style.left = pos.x;
				_anchor.style.top = pos.y;
				_lastPos = pos;
			}

			if (_talking == true)
			{
				placeBubble(pos.x);
			}
		}

		// 말풍선은 NPC 위 가운데가 기본이고, 화면 가장자리에 닿으면 안쪽으로 당긴다. 꼬리는 NPC 자리에 그대로 남는다.
		private void placeBubble(float anchorX)
		{
			float width = _layer.layout.width;
			float left = anchorX - BubbleWidth * 0.5f;
			if (float.IsNaN(width) == false && width > BubbleWidth + EdgeMargin * 2f)
			{
				left = Mathf.Clamp(left, EdgeMargin, width - EdgeMargin - BubbleWidth);
			}

			float offset = Mathf.Round(left - anchorX);
			if (offset != _lastBubbleLeft)
			{
				_bubble.style.left = offset;
				_lastBubbleLeft = offset;
			}
		}
	}
}
