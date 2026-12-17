using System.Collections.Generic;
using EDT;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using ProjectOne.Localizing;

namespace ProjectOne.Npcs
{
	// 배치된 NPC 하나.
	//
	// **UnitBase 파생이 아니다.** NPC 는 스탯도 전투도 AI 도 없다. UnitBase 를 물려받으면
	// UnitManager 의 시뮬레이션 루프(캐시 갱신·공간 해시·분리 계산)에 매 프레임 실려
	// 아무것도 하지 않는 유닛을 계속 계산하게 된다.
	//
	// 상호작용은 이 컴포넌트가 하지 않는다 — 히어로가 다가가면 HUD(HudNpcTalk)가 대화 버튼·말풍선을 띄운다.
	// 여기서는 머리 위 이름표와, HUD 가 말풍선을 붙일 자리만 내놓는다.
	public class NpcUnit : MonoBehaviour
	{
		// 유닛과 같은 레이어여야 Y 정렬이 서로 비교된다 (MapBlocker.SORTING_LAYER 와 같다).
		private const string SORTING_LAYER = "GamePlay";

		// worldY → sortingOrder 변환 정밀도. UnitAnimator._precision / MapBlocker._sortPrecision 과
		// 반드시 같은 값이어야 한다 — 하나만 바꾸면 그 순간 정렬 축이 갈라진다.
		private const float SORT_PRECISION = 1000f;

		// 지금 켜진 방에 서 있는 NPC — HUD 가 히어로와 가장 가까운 NPC 를 고를 때 훑는다.
		private static readonly List<NpcUnit> _active = new List<NpcUnit>(8);

		[Tooltip("머리 위 이름표 (직함 + 이름)")]
		[SerializeField] private TMP_Text _nameText;

		[Tooltip("HUD 말풍선 꼬리가 닿는 자리 — 머리 바로 위 (말풍선이 열리면 이름표는 숨는다)")]
		[SerializeField] private Transform _bubbleAnchor;

		private int _npcId;

		private Table_Npc.Row _row;

		public static IReadOnlyList<NpcUnit> Active
		{
			get { return _active; }
		}

		public int NpcId
		{
			get { return _npcId; }
		}

		public Table_Npc.Row Row
		{
			get { return _row; }
		}

		public Vector3 BubblePosition
		{
			get { return _bubbleAnchor != null ? _bubbleAnchor.position : this.transform.position; }
		}

		private void OnEnable()
		{
			_active.Add(this);
		}

		private void OnDisable()
		{
			_active.Remove(this);
		}

		public void Setup(int npcId, Table_Npc.Row row)
		{
			_npcId = npcId;
			_row = row;

			// 방향은 테이블에 두지 않는다 — 모든 NPC 가 동일 처리라 코드가 정한다 (설계 5.3).
			// 지금은 기본 방향 그대로 둔다. 좌우 반전이 필요해지면 여기서 처리한다.

			applySorting();
			applyName();
		}

		// 말풍선이 떠 있는 동안은 말풍선의 이름 칩이 대신하므로 이름표를 숨긴다.
		public void SetNameVisible(bool visible)
		{
			if (_nameText != null && _nameText.enabled != visible)
			{
				_nameText.enabled = visible;
			}
		}

		// 발밑 Y 로 sortingOrder 를 정해 히어로와 같은 축에서 앞뒤가 결정되게 한다.
		// 그룹을 루트에 얹으면 자식 렌더러(Model / 이름표)의 상대 순서는 그대로 남는다.
		// NPC 는 제자리에서 움직이지 않으므로 스폰 시 1회로 끝난다.
		private void applySorting()
		{
			SortingGroup group = this.GetComponent<SortingGroup>();
			if (group == null)
			{
				group = this.gameObject.AddComponent<SortingGroup>();
			}

			// Y 가 클수록(위) 뒤로 → 음수
			group.sortingOrder = -Mathf.RoundToInt(this.transform.position.y * SORT_PRECISION);
			group.sortingLayerID = SortingLayer.NameToID(SORTING_LAYER);
		}

		// 직함은 작은 금색 윗줄, 이름은 흰 아랫줄.
		private void applyName()
		{
			if (_nameText == null)
			{
				Debug.LogWarning($"[NpcUnit] Npc {_npcId} 프리팹에 이름표(TMP_Text)가 연결되지 않았습니다.");
				return;
			}

			if (_row.Title == Localization.None)
			{
				_nameText.text = Loc.Get(_row.Name);
				return;
			}

			_nameText.text = $"<size=70%><color=#FFD447>{Loc.Get(_row.Title)}</color></size>\n{Loc.Get(_row.Name)}";
		}
	}
}
