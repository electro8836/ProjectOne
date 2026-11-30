using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Reward;
using ProjectOne.Resources;
using ProjectOne.Unit;

namespace ProjectOne.UI
{
	// 필드 문 보상 표시 (월드진행 설계 3.4).
	// - 문 위 보상 원: 월드 UI(FieldDoorRewardView)로 문마다 하나 — 문 위치 + 오프셋에 월드로 그려진다.
	// - 문 방향 마커: 그 월드 UI 가 보이는 영역(door-markers 레이어, USS 상하좌우 여백) 밖일 때만 — 화면 밖·상단 바·하단 네비 뒤.
	//   히어로를 중심으로 반지름 MarkerRadius 원 위, 문 쪽 자리에 작은 보상 원 + 화살표로 뜬다. 다른 HUD 를 보고 비켜 가지 않는다.
	//
	// 전투 중에는 아무것도 없다 — 문이 열릴 때(FieldDoorsChangedEvent) 만들고, 다음 방으로 넘어가면 걷는다.
	// 마커 위치는 카메라가 이번 프레임 위치로 옮겨진 뒤(CinemachineCore.CameraUpdatedEvent) 잡는다 — Update 에서 잡으면 한 프레임 늦어 떨린다.
	public sealed class HudDoorMarkers
	{
		private const string ViewAddress = "UIPrefab_FieldDoorReward";

		// 히어로 몸 중심에서 마커까지 거리 (월드 유닛)
		private const float MarkerRadius = 1.5f;

		// 문 하나의 마커
		private sealed class Marker
		{
			public VisualElement root;
			public VisualElement ring;
			public VisualElement icon;
			public VisualElement arrow;
			public VisualElement arrowFill;

			public FieldDoorOffer data;
			public FieldDoorRewardView view;
			public Vector2 lastPos = new Vector2(float.MinValue, float.MinValue);
			public bool lastShown;
			public float lastAngle = float.MinValue;
		}

		private readonly VisualElement _layer;
		private readonly ToolkitIconLoader _icons;
		private readonly ItemGradeColorTable _gradeColors;
		private readonly CancellationToken _ct;

		private readonly List<Marker> _active = new List<Marker>(3);
		private readonly Stack<Marker> _idle = new Stack<Marker>(3);

		private GameObject _viewPrefab;
		private bool _viewLoading;

		public HudDoorMarkers(VisualElement root, ToolkitIconLoader icons, ItemGradeColorTable gradeColors, CancellationToken ct)
		{
			_layer = root.Q("door-markers");
			_icons = icons;
			_gradeColors = gradeColors;
			_ct = ct;

			EventManager.Instance.Subscribe<FieldDoorsChangedEvent>(onDoorsChanged);
			EventManager.Instance.Subscribe<GameStateChangedEvent>(onGameStateChanged);
			CinemachineCore.CameraUpdatedEvent.AddListener(onCameraUpdated);
		}

		public void Dispose()
		{
			EventManager.Instance.Unsubscribe<FieldDoorsChangedEvent>(onDoorsChanged);
			EventManager.Instance.Unsubscribe<GameStateChangedEvent>(onGameStateChanged);
			CinemachineCore.CameraUpdatedEvent.RemoveListener(onCameraUpdated);
			clear();

			if (_viewPrefab != null && ResourceManager.HasInstance == true)
			{
				ResourceManager.Instance.Release(ViewAddress);
			}

			_viewPrefab = null;
		}

		// ── 위치 ───────────────────────────────────────────────────

		private void onCameraUpdated(CinemachineBrain brain)
		{
			if (_active.Count == 0)
			{
				return;
			}

			Camera cam = brain.OutputCamera;
			IPanel panel = _layer.panel;
			Hero hero = FieldDirector.HasInstance == true ? FieldDirector.Instance.Hero : null;
			if (cam == null || panel == null || hero == null)
			{
				return;
			}

			Rect area = _layer.layout;
			Vector2 heroCenter = hero.HitCenter;

			for (int i = 0; i < _active.Count; i++)
			{
				Marker marker = _active[i];
				Vector3 anchor = (marker.view != null) ? marker.view.transform.position : marker.data.door.EnterPosition;

				// 문 위 월드 UI 가 영역 안에 보이면 마커는 숨긴다 — 상단 바·하단 네비 뒤에 깔린 것은 안 보이는 것으로 친다.
				Vector2 target = _layer.WorldToLocal(RuntimePanelUtils.CameraTransformWorldToPanel(panel, anchor, cam));
				bool shown = target.x < 0f || target.x > area.width || target.y < 0f || target.y > area.height;
				setShown(marker, shown);
				if (shown == false)
				{
					continue;
				}

				// 히어로 둘레 원 위, 문 쪽 자리
				Vector2 dir = (Vector2)anchor - heroCenter;
				if (dir.sqrMagnitude < 0.0001f)
				{
					continue;
				}

				dir.Normalize();
				Vector2 world = heroCenter + dir * MarkerRadius;
				Vector2 pos = _layer.WorldToLocal(RuntimePanelUtils.CameraTransformWorldToPanel(panel, world, cam));

				// 패널 좌표는 y 가 아래로 자란다.
				place(marker, pos, new Vector2(dir.x, -dir.y));
			}
		}

		private void setShown(Marker marker, bool shown)
		{
			if (shown == marker.lastShown)
			{
				return;
			}

			marker.root.style.display = shown == true ? DisplayStyle.Flex : DisplayStyle.None;
			marker.lastShown = shown;
		}

		private void place(Marker marker, Vector2 pos, Vector2 dir)
		{
			if (Mathf.Abs(pos.x - marker.lastPos.x) >= 0.5f || Mathf.Abs(pos.y - marker.lastPos.y) >= 0.5f)
			{
				marker.root.style.left = pos.x;
				marker.root.style.top = pos.y;
				marker.lastPos = pos;
			}

			// 패널 좌표는 y 가 아래로 자란다 — 회전도 같은 방향(시계)이라 그대로 쓴다.
			float angle = Mathf.Round(Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg);
			if (angle != marker.lastAngle)
			{
				marker.arrow.style.rotate = new Rotate(new Angle(angle, AngleUnit.Degree));
				marker.lastAngle = angle;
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
				Marker marker = take();
				bind(marker, offers[i]);
				_layer.Add(marker.root);
				_active.Add(marker);
			}

			if (_active.Count == 0)
			{
				return;
			}

			if (_viewPrefab != null)
			{
				spawnViews();
			}
			else if (_viewLoading == false)
			{
				loadViewPrefabAsync().Forget();
			}
		}

		private void onGameStateChanged(GameStateChangedEvent e)
		{
			clear();
		}

		private async UniTask loadViewPrefabAsync()
		{
			_viewLoading = true;
			(bool cancelled, GameObject prefab) = await ResourceManager.Instance.AcquireAsync<GameObject>(ViewAddress, _ct).SuppressCancellationThrow();
			_viewLoading = false;
			if (cancelled == true)
			{
				return;
			}

			if (prefab == null)
			{
				Debug.LogError($"[HudDoorMarkers] 문 보상 월드 UI 프리팹을 찾지 못했습니다: {ViewAddress}");
				return;
			}

			_viewPrefab = prefab;

			// 기다리는 사이 열린 문들 — 그 사이 문이 바뀌었으면 지금 목록 기준이다.
			spawnViews();
		}

		private void spawnViews()
		{
			Transform parent = UIManager.HasInstance == true ? UIManager.Instance.WorldCanvas : null;
			if (parent == null)
			{
				return;
			}

			for (int i = 0; i < _active.Count; i++)
			{
				Marker marker = _active[i];
				if (marker.view != null)
				{
					continue;
				}

				GameObject go = Object.Instantiate(_viewPrefab, parent);
				marker.view = go.GetComponent<FieldDoorRewardView>();
				if (marker.view == null)
				{
					Debug.LogError($"[HudDoorMarkers] {ViewAddress} 에 FieldDoorRewardView 컴포넌트가 없습니다.");
					Object.Destroy(go);
					return;
				}

				marker.view.Bind(marker.data, _gradeColors, _icons, _ct);
			}
		}

		private void clear()
		{
			for (int i = 0; i < _active.Count; i++)
			{
				Marker marker = _active[i];
				if (marker.view != null)
				{
					Object.Destroy(marker.view.gameObject);
				}

				marker.view = null;
				marker.data = null;
				marker.root.RemoveFromHierarchy();
				_idle.Push(marker);
			}

			_active.Clear();
		}

		private Marker take()
		{
			if (_idle.Count > 0)
			{
				return _idle.Pop();
			}

			Marker marker = new Marker();
			marker.root = addChild(null, "door-offer");
			VisualElement orb = addChild(marker.root, "door-orb");
			marker.ring = addChild(orb, "door-orb__ring");
			marker.icon = addChild(marker.ring, "door-orb__icon");

			marker.arrow = addChild(marker.root, "door-orb__arrow");
			marker.arrowFill = addChild(marker.arrow, "door-orb__arrow-fill");
			addChild(marker.arrow, "door-orb__arrow-outline");
			return marker;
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

		// 마커는 첫 보상 원 + 등급색 화살촉만 — 보스방의 나머지 보상과 방 종류 표시는 문 위 월드 UI 에서 본다.
		// (방 종류 표시를 원 위에 붙이면 위쪽을 가리킬 때 화살촉을 가린다)
		private void bind(Marker marker, FieldDoorOffer data)
		{
			marker.data = data;
			marker.lastPos = new Vector2(float.MinValue, float.MinValue);
			marker.lastAngle = float.MinValue;
			marker.lastShown = false;
			marker.root.style.display = DisplayStyle.None;

			GrantedReward reward = (data.rewards.Count > 0) ? data.rewards[0] : default(GrantedReward);
			string icon;
			string count;
			ItemGradeType grade;
			FieldDoorDisplay.ResolveReward(reward, out icon, out count, out grade);

			Color ringColor = (_gradeColors != null) ? _gradeColors.Get(grade).border : Color.white;
			marker.ring.style.borderTopColor = ringColor;
			marker.ring.style.borderBottomColor = ringColor;
			marker.ring.style.borderLeftColor = ringColor;
			marker.ring.style.borderRightColor = ringColor;
			marker.arrowFill.style.unityBackgroundImageTintColor = ringColor;

			_icons.SetAsync(marker.icon, icon, _ct).Forget();
		}
	}
}
