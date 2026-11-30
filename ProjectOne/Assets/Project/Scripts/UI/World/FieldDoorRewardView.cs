using System.Threading;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using EDT;
using ProjectOne.Field;
using ProjectOne.Reward;

namespace ProjectOne.UI
{
	// 열린 문 위에 뜨는 보상 원 (월드진행 설계 3.4) — 등급색 테 + 아이콘 + 수량, 맨 위 원 테에 방 종류 표시.
	// 보스방은 3개(위 1 · 아래 2), 나머지 방은 1개다.
	//
	// UIManager 의 Canvas_World(WorldSpace) 아래에 문마다 하나 만들어진다 — HudDoorMarkers 가 만들고 걷는다.
	// 월드에 그려지므로 카메라가 움직여도 문에 붙어 있다. 문은 움직이지 않아 위치는 Bind 때 한 번만 잡는다.
	public sealed class FieldDoorRewardView : MonoBehaviour
	{
		private const int MaxRewards = 3;

		[Header("배치")]
		[Tooltip("문의 진입 위치(FieldRoomDoor.EnterPosition)에서 띄울 거리 (월드 유닛)")]
		[SerializeField] private Vector2 _offset = new Vector2(0f, 0.9f);

		[Tooltip("보스방 3개 배치 — 위 · 왼쪽 아래 · 오른쪽 아래 (px, 원 중심)")]
		[SerializeField] private Vector2[] _bossPositions = { new Vector2(0f, 64f), new Vector2(-58f, -30f), new Vector2(58f, -30f) };

		[Header("보상 원 (같은 인덱스끼리 한 원)")]
		[SerializeField] private RectTransform[] _slots = new RectTransform[MaxRewards];
		[SerializeField] private Image[] _rings = new Image[MaxRewards];
		[SerializeField] private Image[] _icons = new Image[MaxRewards];
		[SerializeField] private TextMeshProUGUI[] _counts = new TextMeshProUGUI[MaxRewards];

		[Header("방 종류 표시 (첫 원에 붙는다)")]
		[SerializeField] private GameObject _badge;
		[SerializeField] private Image _badgeRing;
		[SerializeField] private Image _badgeIcon;

		public void Bind(FieldDoorOffer data, ItemGradeColorTable gradeColors, ToolkitIconLoader iconLoader, CancellationToken ct)
		{
			Vector3 enter = data.door.EnterPosition;
			transform.position = new Vector3(enter.x + _offset.x, enter.y + _offset.y, transform.position.z);

			// 보스방은 3개, 나머지는 1개만 보인다 (보상 목록이 더 길어도 앞에서부터).
			bool boss = data.roomType == FieldRoomType.Boss;
			int shown = boss == true ? Mathf.Min(MaxRewards, data.rewards.Count) : Mathf.Min(1, data.rewards.Count);
			if (shown == 0)
			{
				shown = 1;
			}

			for (int i = 0; i < MaxRewards; i++)
			{
				if (i >= shown)
				{
					_slots[i].gameObject.SetActive(false);
					continue;
				}

				_slots[i].gameObject.SetActive(true);
				_slots[i].anchoredPosition = (shown > 1 && i < _bossPositions.Length) ? _bossPositions[i] : Vector2.zero;

				GrantedReward reward = (i < data.rewards.Count) ? data.rewards[i] : default(GrantedReward);
				string icon;
				string count;
				ItemGradeType grade;
				FieldDoorDisplay.ResolveReward(reward, out icon, out count, out grade);

				_rings[i].color = (gradeColors != null) ? gradeColors.Get(grade).border : Color.white;
				_counts[i].text = count;
				_counts[i].gameObject.SetActive(string.IsNullOrEmpty(count) == false);
				setIconAsync(_icons[i], icon, iconLoader, ct).Forget();
			}

			string badgeIcon;
			Color badgeColor;
			bool hasBadge = FieldDoorDisplay.ResolveBadge(data.roomType, out badgeIcon, out badgeColor);
			_badge.SetActive(hasBadge);
			if (hasBadge == true)
			{
				_badgeRing.color = badgeColor;
				setIconAsync(_badgeIcon, badgeIcon, iconLoader, ct).Forget();
			}
		}

		// 로드 전까지 비워 둔다. 그 사이 문이 바뀌어 이 뷰가 걷혔으면 버린다.
		private async UniTask setIconAsync(Image target, string address, ToolkitIconLoader iconLoader, CancellationToken ct)
		{
			target.enabled = false;
			Sprite sprite = await iconLoader.LoadAsync(address, ct);
			if (target == null || sprite == null)
			{
				return;
			}

			target.sprite = sprite;
			target.enabled = true;
		}
	}
}
