using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Field;
using ProjectOne.Network;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.UserData;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 월드 지도 (월드진행 설계 8.2 · 8.3) — 월드 하나를 한 장의 대륙 그림으로 보인다. 모양은 WorldScreen.uss 의 .world-map 이하.
	//
	//   그림   : Table_World.MapImage. 길까지 그려져 있고 방 · 이름표 · 보스는 테이블 좌표(지도 1080x1976, 왼쪽 위 기준)에 얹는다
	//   덮개   : 아직 열리지 않은 지역(2~4번째)에 어둠과 구름을 덮는다. 새로 열린 지역은 처음 볼 때 걷히는 연출을 한다
	//   방     : 본길은 순서 번호, 곁가지는 "정예", 보스 방은 해골. 클리어 · 현재 위치 · 퀘스트 · 고른 방을 테두리로 구분한다
	//   이름표 : 지역 이름 + 클리어한 방 수. 모두 클리어하면 눌러서 완주 보상을 받는다
	//   아래 판: 고른 방의 정보와 [이동]. 처음에는 지금 있는 방이다
	// 지도는 아래쪽에 맞춘다 — 세로로 긴 화면에서는 월드보스 위쪽 땅이 더 보인다.
	public sealed class WorldMapView
	{
		private const int MaxRewards = 4;
		private const int FirstCoverOrder = 2;
		private const int CoverCount = 3;
		private const long RevealDelayMs = 500;
		private const long LeavePollMs = 500;
		private const string RevealedPrefKey = "WorldMap.Revealed";	// 구름을 걷는 연출까지 본 가장 뒤 지역 ID

		private sealed class RoomMark
		{
			public Table_FieldRoom.Row room;
			public VisualElement root;
		}

		private sealed class RegionSign
		{
			public Table_Field.Row field;
			public VisualElement root;
			public Label state;
		}

		private readonly ToolkitIconLoader _icons;
		private readonly CancellationToken _ct;
		private readonly List<Table_Field.Row> _fields = new List<Table_Field.Row>();
		private readonly List<RoomMark> _marks = new List<RoomMark>(24);
		private readonly List<RegionSign> _signs = new List<RegionSign>(4);
		private readonly List<RewardPreviewItem> _preview = new List<RewardPreviewItem>(4);
		private readonly List<GrantedReward> _granted = new List<GrantedReward>();
		private readonly System.Text.StringBuilder _text = new System.Text.StringBuilder(128);

		private readonly VisualElement _image;
		private readonly VisualElement[] _covers = new VisualElement[CoverCount];
		private readonly VisualElement _markLayer;
		private readonly VisualElement _boss;
		private readonly VisualElement _bossPortrait;
		private readonly Label _bossName;
		private readonly VisualElement _hero;

		private readonly Label _name;
		private readonly Label _info;
		private readonly VisualElement _here;
		private readonly Label _type;
		private readonly Button _mutation;
		private readonly Label _power;
		private readonly Label _state;
		private readonly VisualElement[] _rewards = new VisualElement[MaxRewards];
		private readonly Label _reason;
		private readonly Button _move;

		private int _selectedRoomId;
		private int _revealingFieldId;
		private int _rewardFieldId;
		private bool _rewardRequesting;
		private bool _canLeave;
		private bool _disposed;
		private readonly IVisualElementScheduledItem _leavePoll;

		public event Action<int> OnMoveClicked;		// 방 ID
		public event Action OnBossClicked;

		public WorldMapView(VisualElement root, ToolkitIconLoader icons, CancellationToken ct)
		{
			_icons = icons;
			_ct = ct;
			_image = root.Q("map-image");
			_markLayer = root.Q("map-marks");
			_boss = root.Q("map-boss");
			_bossPortrait = root.Q("map-boss-portrait");
			_bossName = root.Q<Label>("map-boss-name");
			_hero = root.Q("map-hero");
			for (int i = 0; i < CoverCount; i++)
			{
				_covers[i] = root.Q("map-cover-" + (FirstCoverOrder + i));
				_icons.SetAsync(_covers[i], "WorldMapCover_" + (FirstCoverOrder + i), _ct).Forget();
			}

			_name = root.Q<Label>("room-name");
			_info = root.Q<Label>("room-info");
			_here = root.Q("room-here");
			_type = root.Q<Label>("room-type");
			_mutation = root.Q<Button>("room-mutation");
			_power = root.Q<Label>("room-power");
			_state = root.Q<Label>("room-state");
			_reason = root.Q<Label>("room-reason");
			_move = root.Q<Button>("room-move");
			for (int i = 0; i < MaxRewards; i++)
			{
				_rewards[i] = root.Q("room-reward-" + i);
			}

			_boss.RegisterCallback<ClickEvent>(onBossClicked);
			_mutation.clicked += onMutationClicked;
			_move.clicked += onMoveClicked;
			_leavePoll = _move.schedule.Execute(pollLeave).Every(LeavePollMs);
		}

		public void Dispose()
		{
			_disposed = true;
			_leavePoll.Pause();
			_boss.UnregisterCallback<ClickEvent>(onBossClicked);
			_mutation.clicked -= onMutationClicked;
			_move.clicked -= onMoveClicked;
		}

		public void SetHeroTexture(RenderTexture texture)
		{
			_hero.style.backgroundImage = Background.FromRenderTexture(texture);
		}

		// 보여 줄 월드를 바꾼다 — 그림 · 방 · 이름표 · 보스를 다시 만들고 지금 있는 방을 고른다.
		public void SetWorld(int worldId, Table_WorldBoss.Row boss)
		{
			FieldProgress.CollectFields(worldId, _fields);
			Table_World.Row world = Table_World.Get(worldId);
			_icons.SetAsync(_image, (world != null) ? world.MapImage : string.Empty, _ct).Forget();

			setDisplay(_boss, world != null && boss != null);
			if (world != null && boss != null)
			{
				setPosition(_boss, world.BossX, world.BossY);
				_bossName.text = Loc.Get(boss.Name);
				_icons.SetAsync(_bossPortrait, boss.Portrait, _ct).Forget();
			}

			// 월드를 넘길 때는 걷히는 연출 없이 바로 바꾼다.
			_revealingFieldId = 0;
			for (int i = 0; i < CoverCount; i++)
			{
				_covers[i].RemoveFromClassList("world-map__cover--fade");
			}

			buildMarks();
			_selectedRoomId = findInitialRoom();
			bindRoom();
			Refresh();
		}

		// 진행이 바뀔 때마다 — 표시만 바꾼다.
		public void Refresh()
		{
			int current = getCurrentRoomId();
			int questRoom = Account.Instance.Quests.GetTargetRoomId();
			bool heroShown = false;
			for (int i = 0; i < _marks.Count; i++)
			{
				RoomMark mark = _marks[i];
				bool open = FieldProgress.IsOpen(Table_Field.Get(mark.room.FieldID));
				bool here = mark.room.ID == current;
				mark.root.EnableInClassList("world-room--locked", open == false);
				mark.root.EnableInClassList("world-room--far", open == true && IsEnterable(mark.room) == false);
				mark.root.EnableInClassList("world-room--done", FieldProgress.GetState(mark.room.ID) == FieldRoomState.Cleared);
				mark.root.EnableInClassList("world-room--now", here);
				mark.root.EnableInClassList("world-room--quest", mark.room.ID == questRoom);
				mark.root.EnableInClassList("world-room--selected", mark.room.ID == _selectedRoomId);
				mark.root.EnableInClassList("world-room--mutation", open == true && FieldProgress.GetMutation(mark.room) != null);
				if (here == true)
				{
					heroShown = true;
					setPosition(_hero, mark.room.MapX, mark.room.MapY);
				}
			}

			setDisplay(_hero, heroShown);
			_boss.EnableInClassList("world-map__boss--locked", _fields.Count == 0 || FieldProgress.IsWorldCleared(_fields[0].WorldID) == false);
			refreshSigns();
			refreshCovers();
			refreshRoom();
		}

		// 지도에서 이동할 수 있는 방 — 방문한 방, 또는 열린 지역의 시작 방
		public static bool IsEnterable(Table_FieldRoom.Row room)
		{
			if (room == null)
			{
				return false;
			}

			if (FieldProgress.IsVisited(room.ID) == true)
			{
				return true;
			}

			return room.RoomType == FieldRoomType.Start && FieldProgress.GetState(room.ID) != FieldRoomState.Locked;
		}

		// ── 만들기 ────────────────────────────────────────────────────

		private void buildMarks()
		{
			_markLayer.Clear();
			_marks.Clear();
			_signs.Clear();
			for (int i = 0; i < _fields.Count; i++)
			{
				buildRooms(_fields[i]);
				buildSign(_fields[i]);
			}
		}

		// 본길 번호는 방 ID 순서다.
		private void buildRooms(Table_Field.Row field)
		{
			int first = _marks.Count;
			Dictionary<int, Table_FieldRoom.Row>.Enumerator e = Table_FieldRoom.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				if (e.Current.Value.FieldID == field.ID)
				{
					RoomMark mark = new RoomMark();
					mark.room = e.Current.Value;
					_marks.Add(mark);
				}
			}

			_marks.Sort(first, _marks.Count - first, _markOrder);
			int number = 0;
			for (int i = first; i < _marks.Count; i++)
			{
				RoomMark mark = _marks[i];
				mark.root = new VisualElement();
				mark.root.AddToClassList("world-room");
				mark.root.AddToClassList("sfx-click");
				mark.root.userData = mark;
				mark.root.RegisterCallback<ClickEvent>(onRoomClicked);
				setPosition(mark.root, mark.room.MapX, mark.room.MapY);
				_markLayer.Add(mark.root);

				VisualElement face = addElement(mark.root, "world-room__face");
				if (mark.room.RoomType == FieldRoomType.Final)
				{
					mark.root.AddToClassList("world-room--boss");
					addElement(face, "world-room__skull");
				}
				else if (mark.room.RoomType == FieldRoomType.Side)
				{
					mark.root.AddToClassList("world-room--elite");
					addLabel(face, "world-room__text", Loc.Get(Localization.Common_Elite));
				}
				else
				{
					number++;
					addLabel(face, "world-room__text", number.ToString());
				}

				addElement(face, "world-room__check");
				addLabel(mark.root, "world-room__level", "Lv." + mark.room.MonsterLevel.ToString());
				addLabel(mark.root, "world-room__mutation", Loc.Get(Localization.Room_Mutation));
			}
		}

		private sealed class MarkOrder : IComparer<RoomMark>
		{
			public int Compare(RoomMark a, RoomMark b)
			{
				return a.room.ID.CompareTo(b.room.ID);
			}
		}

		private static readonly MarkOrder _markOrder = new MarkOrder();

		private void buildSign(Table_Field.Row field)
		{
			RegionSign sign = new RegionSign();
			sign.field = field;
			sign.root = new VisualElement();
			sign.root.AddToClassList("world-sign");
			sign.root.AddToClassList("sfx-click");
			sign.root.userData = sign;
			sign.root.RegisterCallback<ClickEvent>(onSignClicked);
			setPosition(sign.root, field.SignX, field.SignY);
			addLabel(sign.root, "world-sign__name", Loc.Get(field.Name));
			sign.state = addLabel(sign.root, "world-sign__state", string.Empty);
			addElement(sign.root, "world-sign__lock");
			_markLayer.Add(sign.root);
			_signs.Add(sign);
		}

		// 지금 있는 방. 다른 월드를 볼 때는 열린 가장 뒤 지역의 시작 방.
		private int findInitialRoom()
		{
			int current = getCurrentRoomId();
			int found = 0;
			for (int i = 0; i < _marks.Count; i++)
			{
				Table_FieldRoom.Row room = _marks[i].room;
				if (room.ID == current)
				{
					return current;
				}

				if (room.RoomType == FieldRoomType.Start && (found == 0 || IsEnterable(room) == true))
				{
					found = room.ID;
				}
			}

			return found;
		}

		private static int getCurrentRoomId()
		{
			return (FieldDirector.HasInstance == true) ? FieldDirector.Instance.CurrentRoomId : 0;
		}

		// ── 지역 ──────────────────────────────────────────────────────

		private void refreshSigns()
		{
			for (int i = 0; i < _signs.Count; i++)
			{
				RegionSign sign = _signs[i];
				bool open = FieldProgress.IsOpen(sign.field);
				sign.root.EnableInClassList("world-sign--locked", open == false);
				FieldProgress.GetFloorProgress(sign.field.ID, out int cleared, out int total);
				bool complete = total > 0 && cleared >= total;
				bool claimable = isClaimable(sign.field.ID, complete);
				sign.root.EnableInClassList("world-sign--claim", claimable);
				sign.root.EnableInClassList("world-sign--done", complete == true && claimable == false);
				sign.state.text = (claimable == true) ? Loc.Get(Localization.Region_RewardClaim) : (complete == true ? Loc.Get(Localization.Common_Done) : cleared.ToString() + " / " + total.ToString());
			}
		}

		private bool isClaimable(int fieldId, bool complete)
		{
			return complete == true && FieldProgress.IsFloorRewarded(fieldId) == false && _rewardRequesting == false;
		}

		// 열린 지역의 덮개를 치운다. 처음 보는 지역이면 덮인 모습을 잠깐 보인 뒤 서서히 걷는다.
		private void refreshCovers()
		{
			int lastOpen = 0;
			for (int i = 0; i < _fields.Count; i++)
			{
				if (_fields[i].Order >= FirstCoverOrder && FieldProgress.IsOpen(_fields[i]) == true)
				{
					lastOpen = _fields[i].ID;
				}
			}

			if (lastOpen > PlayerPrefs.GetInt(RevealedPrefKey, 0))
			{
				PlayerPrefs.SetInt(RevealedPrefKey, lastOpen);
				PlayerPrefs.Save();
				_revealingFieldId = lastOpen;
				_image.schedule.Execute(finishReveal).StartingIn(RevealDelayMs);
			}

			for (int i = 0; i < CoverCount; i++)
			{
				Table_Field.Row field = findField(FirstCoverOrder + i);
				bool revealing = field != null && field.ID == _revealingFieldId;
				bool open = field == null || FieldProgress.IsOpen(field) == true;
				_covers[i].EnableInClassList("world-map__cover--off", open == true && revealing == false);
			}
		}

		private void finishReveal()
		{
			for (int i = 0; i < CoverCount; i++)
			{
				Table_Field.Row field = findField(FirstCoverOrder + i);
				if (field != null && field.ID == _revealingFieldId)
				{
					_covers[i].AddToClassList("world-map__cover--fade");
					_covers[i].AddToClassList("world-map__cover--off");
				}
			}

			_revealingFieldId = 0;
		}

		private Table_Field.Row findField(int order)
		{
			for (int i = 0; i < _fields.Count; i++)
			{
				if (_fields[i].Order == order)
				{
					return _fields[i];
				}
			}

			return null;
		}

		// 이름표 — 잠긴 지역은 여는 조건, 모두 클리어했으면 완주 보상, 아니면 안내.
		private void onSignClicked(ClickEvent e)
		{
			VisualElement target = (VisualElement)e.currentTarget;
			RegionSign sign = (RegionSign)target.userData;
			if (FieldProgress.IsOpen(sign.field) == false)
			{
				UIManager.Instance.ShowTooltipAsync(getLockReason(sign.field), string.Empty, target, _ct).Forget();
				return;
			}

			FieldProgress.GetFloorProgress(sign.field.ID, out int cleared, out int total);
			bool complete = total > 0 && cleared >= total;
			if (isClaimable(sign.field.ID, complete) == true)
			{
				claimReward(sign.field);
			}
			else if (complete == false)
			{
				UIManager.Instance.ShowTooltipAsync(Loc.Get(Localization.Region_RewardGuide), string.Empty, target, _ct).Forget();
			}
		}

		private string getLockReason(Table_Field.Row field)
		{
			Table_Field.Row before = findField(field.Order - 1);
			return (before != null) ? Loc.Format(Localization.Region_LockedBy, Loc.Get(before.Name)) : Loc.Get(Localization.Room_NotEnterable);
		}

		private void claimReward(Table_Field.Row field)
		{
			if (NetworkManager.Instance.IsLoggedIn == false)
			{
				if (FieldProgress.TryClaimFloorReward(field.ID) == false)
				{
					return;
				}

				_granted.Clear();
				RewardGranter.Grant(field.CompleteRewardGroupID, RewardContext.None, _granted);
				UIManager.Instance.ShowRewardPopupAsync(_granted, CancellationToken.None).Forget();
				return;
			}

			_rewardRequesting = true;
			_rewardFieldId = field.ID;
			refreshSigns();
			NetworkManager.Instance.RequestFieldFloorReward(field.ID, onRewardResponse);
		}

		// 화면이 닫혔어도 보상은 받는다 — 서버는 이미 지급했다. 화면 표시만 건너뛴다.
		private void onRewardResponse(bool success, FieldFloorRewardResponse data, string error)
		{
			_rewardRequesting = false;
			if (success == false || data == null)
			{
				Debug.LogWarning($"[WorldMapView] 지역 완주 보상 거절: {error}");
			}
			else
			{
				_granted.Clear();
				RewardGranter.FromServer(data.rewards, data.equipments, _granted);
				RewardGranter.ApplyAll(_granted, true);
				FieldProgress.TryClaimFloorReward(_rewardFieldId);
				UIManager.Instance.ShowRewardPopupAsync(_granted, CancellationToken.None).Forget();
			}

			if (_disposed == false)
			{
				refreshSigns();
			}
		}

		// ── 방 정보 판 ────────────────────────────────────────────────

		private void onRoomClicked(ClickEvent e)
		{
			RoomMark mark = (RoomMark)((VisualElement)e.currentTarget).userData;
			if (mark.room.ID == _selectedRoomId)
			{
				return;
			}

			_selectedRoomId = mark.room.ID;
			for (int i = 0; i < _marks.Count; i++)
			{
				_marks[i].root.EnableInClassList("world-room--selected", _marks[i] == mark);
			}

			bindRoom();
			refreshRoom();
		}

		// 고른 방이 바뀔 때 — 진행과 무관한 내용
		private void bindRoom()
		{
			Table_FieldRoom.Row room = Table_FieldRoom.Get(_selectedRoomId);
			if (room == null)
			{
				return;
			}

			bool boss = room.RoomType == FieldRoomType.Final;
			bool elite = room.RoomType == FieldRoomType.Side;
			_name.text = Loc.Get(room.Name);
			_info.text = Loc.Get(Table_Field.Get(room.FieldID).Name) + " · Lv." + room.MonsterLevel.ToString();
			_power.text = room.RecommendedPower.ToString("N0");
			setDisplay(_type, boss == true || elite == true);
			_type.text = Loc.Get(boss == true ? Localization.RoomType_Final : Localization.Common_Elite);
			_type.EnableInClassList("world-info__chip--boss", boss);

			// 보스 방은 첫 클리어 보상, 사냥터는 지역 보스 재료 + 게이지 보상. 칸이 모자라면 앞에서부터 보인다.
			_preview.Clear();
			if (boss == false)
			{
				RewardPreview.Build(FieldRoomRules.GetFloorBoundGroupId(room), _preview);
			}

			RewardPreview.Build(boss == true ? room.FirstRewardGroupID : room.BoundRewardGroupID, _preview);

			for (int i = 0; i < MaxRewards; i++)
			{
				setDisplay(_rewards[i], i < _preview.Count);
				if (i < _preview.Count)
				{
					_icons.SetAsync(_rewards[i], RewardPreview.GetIconAddress(_preview[i]), _ct).Forget();
				}
			}
		}

		// 진행에 따라 바뀌는 내용 — 현재 위치 · 변이 · 클리어와 게이지 · 이동 가능 여부
		private void refreshRoom()
		{
			Table_FieldRoom.Row room = Table_FieldRoom.Get(_selectedRoomId);
			if (room == null)
			{
				return;
			}

			bool cleared = FieldProgress.GetState(room.ID) == FieldRoomState.Cleared;
			if (cleared == false)
			{
				_state.text = Loc.Get(Localization.Room_NotCleared);
			}
			else if (room.GaugeMax > 0)
			{
				_state.text = Loc.Format(Localization.Room_Cleared, FieldProgress.GetGauge(room.ID) * 100 / room.GaugeMax);
			}
			else
			{
				_state.text = Loc.Get(Localization.Common_Done);
			}

			RoomMutation mutation = FieldProgress.GetMutation(room);
			setDisplay(_mutation, mutation != null);
			if (mutation != null)
			{
				_mutation.text = Loc.Get(Localization.Room_Mutation) + " " + formatMultiplier(RoomMutationRules.GetRewardPermille(mutation));
				_mutation.EnableInClassList("world-info__chip--pending", cleared == false);
			}

			bool here = room.ID == getCurrentRoomId();
			setDisplay(_here, here);
			string reason = getMoveBlockReason(room);
			_move.SetEnabled(here == false && reason == null);
			_reason.text = (here == false && reason != null) ? reason : string.Empty;
		}

		// 이동할 수 없으면 이유, 갈 수 있으면 null (설계 7.2 · 7.4). 지금 있는 방은 부르는 쪽이 따로 다룬다.
		private string getMoveBlockReason(Table_FieldRoom.Row room)
		{
			Table_Field.Row field = Table_Field.Get(room.FieldID);
			if (FieldProgress.IsOpen(field) == false)
			{
				return getLockReason(field);
			}

			if (IsEnterable(room) == false)
			{
				return Loc.Get(Localization.Room_NotEnterable);
			}

			if (FieldDirector.HasInstance == false)
			{
				return null;
			}

			FieldDirector director = FieldDirector.Instance;
			if (director.CanLeave == false)
			{
				return Loc.Get(Localization.Room_InEncounter);
			}

			if (director.CurrentFieldId == room.FieldID && director.CanTeleport(room.ID) == false)
			{
				return Loc.Get(Localization.Room_CannotMove);
			}

			return null;
		}

		// 지도를 열어 둔 채 조우 · 방 이동이 끝날 수 있다 — 떠날 수 있는지가 바뀌면 [이동] 을 다시 정한다.
		private void pollLeave()
		{
			bool canLeave = FieldDirector.HasInstance == false || FieldDirector.Instance.CanLeave;
			if (canLeave != _canLeave)
			{
				_canLeave = canLeave;
				refreshRoom();
			}
		}

		private void onMoveClicked()
		{
			Table_FieldRoom.Row room = Table_FieldRoom.Get(_selectedRoomId);

			// 판을 그린 뒤 조우가 시작됐을 수 있다.
			if (room == null || getMoveBlockReason(room) != null)
			{
				refreshRoom();
				return;
			}

			if (OnMoveClicked != null)
			{
				OnMoveClicked(room.ID);
			}
		}

		// 변이 효과 설명 — 클리어 전 방이면 "클리어 후 적용" 을 앞에 붙인다.
		private void onMutationClicked()
		{
			Table_FieldRoom.Row room = Table_FieldRoom.Get(_selectedRoomId);
			RoomMutation mutation = FieldProgress.GetMutation(room);
			if (mutation == null)
			{
				return;
			}

			_text.Clear();
			if (FieldProgress.GetState(room.ID) != FieldRoomState.Cleared)
			{
				_text.Append(Loc.Get(Localization.Hud_ApplyAfterClear));
			}

			for (int i = 0; i < mutation.effects.Count; i++)
			{
				Table_RoomMutation.Row row = Table_RoomMutation.Get(mutation.effects[i]);
				if (row == null)
				{
					continue;
				}

				if (_text.Length > 0)
				{
					_text.Append('\n');
				}

				_text.Append(Loc.Get(row.Name)).Append(" : ").Append(Loc.Get(row.Desc));
			}

			UIManager.Instance.ShowTooltipAsync(_mutation.text, _text.ToString(), _mutation, _ct).Forget();
		}

		private void onBossClicked(ClickEvent e)
		{
			if (OnBossClicked != null)
			{
				OnBossClicked();
			}
		}

		// ── 도우미 ────────────────────────────────────────────────────

		// 게이지 보상 배율 글자 — 1500 → "×1.5", 2000 → "×2"
		private static string formatMultiplier(int permille)
		{
			if (permille % RoomMutationRules.NoMultiplier == 0)
			{
				return "×" + (permille / RoomMutationRules.NoMultiplier).ToString();
			}

			return "×" + (permille / (float)RoomMutationRules.NoMultiplier).ToString("0.##");
		}

		private static void setPosition(VisualElement element, int x, int y)
		{
			element.style.left = x;
			element.style.top = y;
		}

		private static void setDisplay(VisualElement element, bool visible)
		{
			element.style.display = (visible == true) ? DisplayStyle.Flex : DisplayStyle.None;
		}

		private static VisualElement addElement(VisualElement parent, string className)
		{
			VisualElement element = new VisualElement();
			element.AddToClassList(className);
			element.pickingMode = PickingMode.Ignore;
			parent.Add(element);
			return element;
		}

		private static Label addLabel(VisualElement parent, string className, string text)
		{
			Label label = new Label(text);
			label.AddToClassList(className);
			label.pickingMode = PickingMode.Ignore;
			parent.Add(label);
			return label;
		}
	}
}
