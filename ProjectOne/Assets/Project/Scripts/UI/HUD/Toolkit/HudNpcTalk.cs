using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using EDT;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.UIElements;
using ProjectOne.Event;
using ProjectOne.Npcs;
using ProjectOne.Quests;
using ProjectOne.Field;
using ProjectOne.UserData;
using ProjectOne.Shared;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// NPC 방의 NPC 대화 (퀘스트 설계 7.5).
	//
	// 히어로가 NPC 반경 안에 들어오면 그 NPC 머리 위에 양피지 말풍선이 저절로 열리고, 멀어지면 닫힌다.
	// 대사는 한 말풍선에 전부 담는다 — 높이는 1~3줄에 맞추고, 4줄 이상이면 연 뒤 잠깐 기다렸다가 위로 천천히 흘려 끝에서 멈춘다.
	// NPC 기능 버튼(상점·강화·스킬·용병단·제작)은 말풍선이 열릴 때부터 붙어 있다.
	// 그 NPC 방을 찾아가는 메인 퀘스트가 수령 대기면 기능 버튼 자리에 [완료]가 뜨고, 누르면 퀘스트가 완료되어 기능이 열린다.
	//
	// 월드 UI(UGUI)가 아니라 HUD 에 두는 이유 — HUD 빈 곳의 터치는 아래 조이스틱이 받으므로, 월드 캔버스 버튼은 눌리지 않는다.
	// 위치는 카메라가 이번 프레임 위치로 옮겨진 뒤(CinemachineCore.CameraUpdatedEvent) 잡는다 — Update 에서 잡으면 한 프레임 늦어 떨린다.
	public sealed class HudNpcTalk
	{
		// 이 거리 안의 가장 가까운 NPC 가 대화 대상이 된다 (히어로 발밑 ↔ NPC 발밑, 월드 유닛)
		private const float EnterRadius = 1.6f;

		// 대상에서 이만큼 멀어져야 놓는다 — 경계에서 말풍선이 깜빡이지 않게 들어올 때보다 넉넉하다.
		private const float LeaveRadius = 2.0f;

		// 화면 가장자리 여백 — 말풍선이 화면 밖으로 나가지 않게 좌우를 당긴다.
		private const float EdgeMargin = 16f;

		// 말풍선에 보이는 최대 줄 수. 넘으면 자동 스크롤한다.
		private const int MaxVisibleLines = 3;

		// 자동 스크롤 — 열고 나서 이만큼 기다렸다가, 이 속도(px/초)로 흘린다.
		private const float ScrollDelay = 0.5f;
		private const float ScrollSpeed = 28f;

		private readonly VisualElement _layer;
		private readonly VisualElement _anchor;
		private readonly VisualElement _bubbleGroup;
		private readonly VisualElement _bubble;
		private readonly Label _name;
		private readonly VisualElement _viewport;
		private readonly Label _text;
		private readonly Button _action;
		private readonly CancellationToken _ct;

		private NpcUnit _target;
		private bool _talking;

		// 기능 버튼 자리에 [완료]를 띄운 메인 퀘스트 ID — 0 이면 기능 버튼이다.
		private int _completeQuestId;

		// 말풍선을 연 프레임 — 글자 배치는 레이아웃 갱신 뒤에 정해지므로 두 프레임 뒤에 줄 수를 잰다.
		// (여는 시점이 패널 갱신 앞뒤 어느 쪽이든 그 사이에 레이아웃이 한 번은 돈다)
		private int _openFrame;
		private bool _measurePending;
		private float _lineHeight;

		private Vector2 _lastPos = new Vector2(float.MinValue, float.MinValue);
		private float _lastBubbleLeft = float.MinValue;

		public HudNpcTalk(VisualElement root, CancellationToken ct)
		{
			_ct = ct;
			_layer = root.Q("npc-talk");
			_anchor = root.Q("npc-anchor");
			_bubbleGroup = root.Q("npc-bubble-group");
			_bubble = root.Q("npc-bubble");
			_name = root.Q<Label>("npc-name");
			_viewport = root.Q("npc-viewport");
			_text = root.Q<Label>("npc-text");
			_action = root.Q<Button>("npc-action");

			_action.clicked += onActionClicked;
			CinemachineCore.CameraUpdatedEvent.AddListener(onCameraUpdated);
			EventManager.Instance.Subscribe<QuestChangeEvent>(onQuestChanged);

			_bubbleGroup.style.display = DisplayStyle.None;
		}

		public void Dispose()
		{
			_action.clicked -= onActionClicked;
			CinemachineCore.CameraUpdatedEvent.RemoveListener(onCameraUpdated);
			EventManager.Instance.Unsubscribe<QuestChangeEvent>(onQuestChanged);
		}

		// 대상 고르기 — 켜진 방의 NPC 는 몇 명뿐이라 매 프레임 거리만 비교한다. 표시는 대상이 바뀔 때만 다시 쓴다.
		public void Tick()
		{
			if (_measurePending == true && Time.frameCount >= _openFrame + 2)
			{
				fitText();
			}

			// 참조로 비교한다 — 대화 중이던 NPC 가 소멸하면 Unity 비교로는 null 과 같아져 말풍선이 남는다.
			NpcUnit next = pickTarget();
			if (ReferenceEquals(next, _target) == true)
			{
				return;
			}

			closeBubble();
			_target = next;
			_lastPos = new Vector2(float.MinValue, float.MinValue);
			if (_target != null)
			{
				openBubble(QuestCatalog.ResolveDialog(_target.NpcId, Account.Instance.Quests));
			}
		}

		private NpcUnit pickTarget()
		{
			if (FieldDirector.HasInstance == false || FieldDirector.Instance.Hero == null)
			{
				return null;
			}

			Vector2 heroPos = FieldDirector.Instance.Hero.transform.position;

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
				if (npc.Row == null)
				{
					continue;
				}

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

		// 대사가 없는 NPC 는 말풍선을 열지 않는다.
		private void openBubble(string text)
		{
			if (string.IsNullOrEmpty(text) == true)
			{
				return;
			}

			_talking = true;
			_name.text = QuestCatalog.GetNpcLabel(_target.Row);
			_text.text = text;
			_completeQuestId = findCompletableQuest(_target.NpcId);
			bool hasAction = _completeQuestId != 0 || UIScreenCatalog.FromNpcType(_target.Row.NpcType) != UIScreenId.None;
			_action.text = (_completeQuestId != 0) ? Loc.Get(Localization.Common_Done) : getActionLabel(_target.Row.NpcType);
			_action.style.display = hasAction == true ? DisplayStyle.Flex : DisplayStyle.None;
			_bubble.EnableInClassList("npc-bubble--action", hasAction);

			// 줄 수를 재기 전까지는 감춰 둔다 — 첫 프레임에 4줄 이상이 통째로 비치지 않게.
			resetScroll();
			_viewport.style.height = StyleKeyword.Auto;
			_text.style.height = StyleKeyword.Auto;
			_bubbleGroup.style.visibility = Visibility.Hidden;
			_openFrame = Time.frameCount;
			_measurePending = true;

			_target.SetNameVisible(false);
			_bubbleGroup.style.display = DisplayStyle.Flex;
			_lastBubbleLeft = float.MinValue;
		}

		// 글 높이로 줄 수를 세어 보이는 높이를 1~3줄로 맞추고, 넘치면 넘친 만큼 자동 스크롤을 건다.
		// 스크롤은 USS 전환(translate)이 맡는다 — 매 프레임 코드로 옮기지 않는다.
		private void fitText()
		{
			_measurePending = false;
			if (_lineHeight <= 0f)
			{
				_lineHeight = _text.MeasureTextSize("가", 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).y;	// 번역 제외
			}

			float height = _text.layout.height;
			int lines = Mathf.Max(1, Mathf.RoundToInt(height / _lineHeight));
			float visible = Mathf.Min(lines, MaxVisibleLines) * _lineHeight;
			_viewport.style.height = Mathf.Ceil(visible);
			_bubbleGroup.style.visibility = Visibility.Visible;

			if (lines <= MaxVisibleLines)
			{
				return;
			}

			// 보이는 칸을 줄이면 글도 칸 높이로 눌리므로 잰 높이로 묶어 둔다.
			_text.style.height = height;
			float overflow = height - visible;
			_text.style.transitionDelay = new List<TimeValue> { new TimeValue(ScrollDelay, TimeUnit.Second) };
			_text.style.transitionDuration = new List<TimeValue> { new TimeValue(overflow / ScrollSpeed, TimeUnit.Second) };
			_text.style.translate = new Translate(0f, -Mathf.Ceil(overflow));
		}

		// 전환 없이 맨 위로 되돌린다.
		private void resetScroll()
		{
			_text.style.transitionDuration = new List<TimeValue> { new TimeValue(0f, TimeUnit.Second) };
			_text.style.transitionDelay = new List<TimeValue> { new TimeValue(0f, TimeUnit.Second) };
			_text.style.translate = new Translate(0f, 0f);
		}

		private void onActionClicked()
		{
			if (_target == null)
			{
				return;
			}

			// 완료 응답이 오면 QuestChangeEvent 로 대사와 버튼이 바뀐다. 실패하면 [완료]가 남아 다시 누를 수 있다.
			if (_completeQuestId != 0)
			{
				Account.Instance.Quests.TryComplete(_completeQuestId);
				return;
			}

			openFunction(_target.Row.NpcType);
		}

		// 진행 중 메인 퀘스트가 이 NPC 가 사는 방을 찾아가는 것이고 수령 대기면 그 퀘스트 ID. 아니면 0.
		private static int findCompletableQuest(int npcId)
		{
			QuestBook book = Account.Instance.Quests;
			QuestCatalog.BakedQuest baked = book.GetCurrentBaked();
			if (baked == null || baked.target.type != QuestTargetType.RoomVisit || book.IsObjectiveMet(baked.row.ID) == false)
			{
				return 0;
			}

			IReadOnlyList<Table_NpcSpawn.Row> spawns = QuestCatalog.GetSpawnsOfRoom(baked.target.roomId);
			for (int i = 0; i < spawns.Count; i++)
			{
				if (spawns[i].NpcID == npcId)
				{
					return baked.row.ID;
				}
			}

			return 0;
		}

		// NPC 곁에 선 채로 퀘스트가 진행·완료되면 대사와 버튼을 바꿔 연다.
		private void onQuestChanged(QuestChangeEvent e)
		{
			if (_talking == false || _target == null)
			{
				return;
			}

			string text = QuestCatalog.ResolveDialog(_target.NpcId, Account.Instance.Quests);
			if (text != _text.text || findCompletableQuest(_target.NpcId) != _completeQuestId)
			{
				openBubble(text);
			}
		}

		private void closeBubble()
		{
			if (_talking == false)
			{
				return;
			}

			_talking = false;
			_measurePending = false;
			resetScroll();
			_bubbleGroup.style.display = DisplayStyle.None;
			if (_target != null)
			{
				_target.SetNameVisible(true);
			}
		}

		// 네비게이션 탭을 누른 것과 같다(잠금 안내 포함). 대장장이는 제작 화면의 강화 모드, 제작 장인은 제작 모드, 용병단장은 모험 화면의 용병 토글로 연다.
		private void openFunction(NpcType type)
		{
			UIScreenId screen = UIScreenCatalog.FromNpcType(type);
			if (screen == UIScreenId.None)
			{
				return;
			}

			openFunctionAsync(screen, type).Forget();
		}

		private async UniTaskVoid openFunctionAsync(UIScreenId screen, NpcType type)
		{
			UIScreen opened = await UIManager.Instance.OpenTabAsync(screen, _ct);

			CraftUI craft = opened as CraftUI;
			if (craft != null && type == NpcType.Blacksmith)
			{
				craft.Preselect(CraftMode.Enhance, 0);
			}
			else if (craft != null && type == NpcType.Artisan && ContentLock.IsUnlocked(UnlockContent.Craft) == true)
			{
				craft.Preselect(CraftMode.Craft, 0);
			}

			WorldScreen world = opened as WorldScreen;
			if (world != null && type == NpcType.MercenaryCaptain)
			{
				world.ShowMercenary();
			}
		}

		private static string getActionLabel(NpcType type)
		{
			switch (type)
			{
				case NpcType.Shop:
					return Loc.Get(Localization.Hud_OpenShop);

				case NpcType.Blacksmith:
					return Loc.Get(Localization.Hud_OpenEnhance);

				case NpcType.SkillMaster:
					return Loc.Get(Localization.Hud_OpenSkill);

				case NpcType.MercenaryCaptain:
					return Loc.Get(Localization.Hud_OpenMercenary);

				case NpcType.Artisan:
					return Loc.Get(Localization.Hud_OpenCraft);
			}

			return string.Empty;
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
		// 폭은 글 길이에 따라 바뀌므로 레이아웃에서 읽는다.
		private void placeBubble(float anchorX)
		{
			float width = _layer.layout.width;
			float bubbleWidth = _bubble.layout.width;
			if (float.IsNaN(bubbleWidth) == true || bubbleWidth <= 0f)
			{
				return;
			}

			float left = anchorX - bubbleWidth * 0.5f;
			if (float.IsNaN(width) == false && width > bubbleWidth + EdgeMargin * 2f)
			{
				left = Mathf.Clamp(left, EdgeMargin, width - EdgeMargin - bubbleWidth);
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
