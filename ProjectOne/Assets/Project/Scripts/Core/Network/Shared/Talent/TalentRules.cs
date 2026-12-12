using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 노드 하나를 지금 어떻게 보여 줄지 (재능 설계 8.4).
	public enum TalentNodeState
	{
		Locked,			// 이어지지 않았거나 포인트가 모자라다
		Available,		// 지금 찍을 수 있다
		Active,
		Excluded		// 택1 그룹의 다른 쪽이 활성이거나, 고르지 않은 계열이다
	}

	// 재능 규칙 — 포인트 계산 · 노드 활성화 조건 · 최종 상태 검증. 클라·서버 공용 (재능 설계 2~5장).
	//
	// 선행 관계는 중앙에서 바깥으로만 이어지므로, 노드마다 "선행 중 하나가 활성인가"만 보면 시작 노드까지의 연결이 보장된다.
	public static class TalentRules
	{
		// 계열을 고르면 바로 주는 각인 포인트 — 첫 노드 + 1단 (5.5)
		public const int BaseEngravePoint = 2;

		private static readonly Dictionary<int, int> _mainNodes = new Dictionary<int, int>();	// EngraveLine → 첫 노드 ID
		private static int _startNode;
		private static bool _built;

		// ── 포인트 ────────────────────────────────────────────────────

		// 노드들의 필요 포인트 합. 테이블에 없는 노드는 0 으로 센다.
		public static int GetSpent(List<int> nodes)
		{
			int sum = 0;
			int count = (nodes != null) ? nodes.Count : 0;
			for (int i = 0; i < count; i++)
			{
				Table_TalentNode.Row row = Table_TalentNode.Get(nodes[i]);
				if (row != null)
				{
					sum += row.Cost;
				}
			}

			return sum;
		}

		// 남은 재능포인트 = 캐릭터 레벨 − 쓴 포인트 (2장)
		public static int GetRemainPoint(TalentDto dto, int characterLevel)
		{
			return characterLevel - GetSpent((dto != null) ? dto.nodes : null);
		}

		// 각인 포인트 총량 = 기본 2 + 클리어한 각인 포인트 퀘스트 수 (5.5)
		public static int GetEngravePoint(int clearedQuestId)
		{
			int point = BaseEngravePoint;
			Dictionary<int, Table_TalentEngravePoint.Row>.Enumerator e = Table_TalentEngravePoint.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				int questId = e.Current.Value.QuestID;
				if (questId > 0 && clearedQuestId >= questId)
				{
					point++;
				}
			}

			return point;
		}

		public static int GetRemainEngravePoint(TalentDto dto, int clearedQuestId)
		{
			return GetEngravePoint(clearedQuestId) - GetSpent((dto != null) ? dto.engraveNodes : null);
		}

		// ── 노드 ──────────────────────────────────────────────────────

		public static int StartNode
		{
			get
			{
				ensureBuilt();
				return _startNode;
			}
		}

		// 그 계열의 첫 노드 ID. 없는 계열이면 0.
		public static int GetMainNode(EngraveLine line)
		{
			ensureBuilt();
			int id;
			return _mainNodes.TryGetValue((int)line, out id) == true ? id : 0;
		}

		// 저장 목록에 있거나 시작 노드면 활성이다.
		public static bool IsActive(TalentDto dto, int nodeId)
		{
			Table_TalentNode.Row row = Table_TalentNode.Get(nodeId);
			if (dto == null || row == null)
			{
				return false;
			}

			if (row.NodeType == TalentNodeType.Start)
			{
				return true;
			}

			List<int> nodes = getNodes(dto, row.Board);
			return nodes != null && nodes.Contains(nodeId);
		}

		public static TalentNodeState GetState(TalentDto dto, int nodeId, int characterLevel, int clearedQuestId)
		{
			Table_TalentNode.Row row = Table_TalentNode.Get(nodeId);
			if (dto == null || row == null)
			{
				return TalentNodeState.Locked;
			}

			if (IsActive(dto, nodeId) == true)
			{
				return TalentNodeState.Active;
			}

			bool engrave = row.Board == TalentBoard.Engrave;
			if (engrave == true)
			{
				// 각인 첫 노드는 계열을 고를 때 함께 찍힌다 — 따로 활성화하지 않는다.
				if (dto.line == (int)EngraveLine.None)
				{
					return TalentNodeState.Locked;
				}

				if (dto.line != (int)row.Line)
				{
					return TalentNodeState.Excluded;
				}
			}

			List<int> nodes = getNodes(dto, row.Board);
			if (isBlocked(nodes, row) == true)
			{
				return TalentNodeState.Excluded;
			}

			int remain = (engrave == true) ? GetRemainEngravePoint(dto, clearedQuestId) : GetRemainPoint(dto, characterLevel);
			return (isConnected(nodes, row) == true && remain >= row.Cost) ? TalentNodeState.Available : TalentNodeState.Locked;
		}

		// ── 효과 ──────────────────────────────────────────────────────

		// 활성 노드 중 그 규칙을 가진 노드. 없으면 null. 고르지 않은 계열의 노드는 저장 목록에 없으므로 나오지 않는다.
		public static Table_TalentNode.Row FindRule(TalentDto dto, TalentRuleType rule)
		{
			if (dto == null)
			{
				return null;
			}

			Table_TalentNode.Row row = findRule(dto.nodes, rule);
			return (row != null) ? row : findRule(dto.engraveNodes, rule);
		}

		// 스킬 노드의 정액 전투력 합 (9.4). 수치 노드는 올린 스탯이 스탯 점수로 들어가므로 0 이다.
		public static int SumBattlePower(TalentDto dto)
		{
			return (dto != null) ? sumBattlePower(dto.nodes) + sumBattlePower(dto.engraveNodes) : 0;
		}

		// 빠른 개척 — 방 게이지 증가량 보너스(‰)
		public static int GetGaugeBonusPermille(TalentDto dto)
		{
			return toPermille(FindRule(dto, TalentRuleType.RoomGaugeSpeed));
		}

		// 알뜰한 사냥 — 방 게이지 보상 수량 배율(‰)에 곱한다. 방 변이 배율과 함께 쓴다.
		public static int ApplyBoxReward(TalentDto dto, int countPermille)
		{
			return Permille.Apply(countPermille, toPermille(FindRule(dto, TalentRuleType.RoomGaugeReward)));
		}

		// 정예 추적 — 정예 처치의 골드·경험치 보너스(‰). 스탯 보너스까지 더한 최종 획득량에 곱한다.
		public static int ApplyEliteBonus(TalentDto dto, MonsterType monsterType, int bonusPermille)
		{
			if (monsterType != MonsterType.Elite)
			{
				return bonusPermille;
			}

			return Permille.Apply(1000 + bonusPermille, toPermille(FindRule(dto, TalentRuleType.EliteReward))) - 1000;
		}

		// ── 최종 상태 검증 (10장) ─────────────────────────────────────

		// 저장하려는 최종 상태가 규칙에 맞는가. 어긋나면 이유를 error 에 담는다 — 서버가 거절 응답에 그대로 쓴다.
		// 각인 해금 여부는 퀘스트 규칙(QuestRules.IsUnlocked)이 맡으므로 호출자가 따로 본다.
		public static bool Validate(TalentDto dto, int characterLevel, int clearedQuestId, out string error)
		{
			if (dto == null)
			{
				error = "talent empty";
				return false;
			}

			if (validateNodes(dto.nodes, TalentBoard.Common, EngraveLine.None, characterLevel, out error) == false)
			{
				return false;
			}

			return validateEngrave(dto, clearedQuestId, out error);
		}

		private static bool validateEngrave(TalentDto dto, int clearedQuestId, out string error)
		{
			int count = (dto.engraveNodes != null) ? dto.engraveNodes.Count : 0;
			if (dto.line == (int)EngraveLine.None)
			{
				error = (count == 0) ? string.Empty : "engrave line empty";
				return count == 0;
			}

			int mainNode = GetMainNode((EngraveLine)dto.line);
			if (mainNode == 0)
			{
				error = "engrave line invalid";
				return false;
			}

			if (count == 0 || dto.engraveNodes.Contains(mainNode) == false)
			{
				error = "engrave main node missing";
				return false;
			}

			return validateNodes(dto.engraveNodes, TalentBoard.Engrave, (EngraveLine)dto.line, GetEngravePoint(clearedQuestId), out error);
		}

		private static bool validateNodes(List<int> nodes, TalentBoard board, EngraveLine line, int point, out string error)
		{
			int count = (nodes != null) ? nodes.Count : 0;
			for (int i = 0; i < count; i++)
			{
				Table_TalentNode.Row row = Table_TalentNode.Get(nodes[i]);
				if (row == null || row.Board != board || row.Line != line || row.NodeType == TalentNodeType.Start)
				{
					error = "talent node invalid " + nodes[i];
					return false;
				}

				if (nodes.IndexOf(nodes[i]) != i)
				{
					error = "talent node duplicated " + nodes[i];
					return false;
				}

				if (hasExclusive(nodes, row) == true)
				{
					error = "talent node exclusive " + nodes[i];
					return false;
				}

				if (isConnected(nodes, row) == false)
				{
					error = "talent node disconnected " + nodes[i];
					return false;
				}
			}

			if (GetSpent(nodes) > point)
			{
				error = "talent point lack";
				return false;
			}

			error = string.Empty;
			return true;
		}

		// ── 내부 ──────────────────────────────────────────────────────

		private static Table_TalentNode.Row findRule(List<int> nodes, TalentRuleType rule)
		{
			int count = (nodes != null) ? nodes.Count : 0;
			for (int i = 0; i < count; i++)
			{
				Table_TalentNode.Row row = Table_TalentNode.Get(nodes[i]);
				if (row != null && row.RuleType == rule)
				{
					return row;
				}
			}

			return null;
		}

		private static int sumBattlePower(List<int> nodes)
		{
			int sum = 0;
			int count = (nodes != null) ? nodes.Count : 0;
			for (int i = 0; i < count; i++)
			{
				Table_TalentNode.Row row = Table_TalentNode.Get(nodes[i]);
				if (row != null)
				{
					sum += row.BattlePower;
				}
			}

			return sum;
		}

		// 규칙 값(비율)을 정수 퍼밀로 — 클라·서버가 같은 정수로 정산한다.
		private static int toPermille(Table_TalentNode.Row row)
		{
			return (row != null) ? (int)System.Math.Round((double)row.RuleVal_1 * 1000.0) : 0;
		}

		private static List<int> getNodes(TalentDto dto, TalentBoard board)
		{
			return (board == TalentBoard.Engrave) ? dto.engraveNodes : dto.nodes;
		}

		// 선행 노드 중 하나라도 활성인가. 선행이 없는 노드(각인 첫 노드)는 이어진 것으로 본다.
		private static bool isConnected(List<int> nodes, Table_TalentNode.Row row)
		{
			if (row.PrevNodeIDs == null || row.PrevNodeIDs.Length == 0)
			{
				return true;
			}

			for (int i = 0; i < row.PrevNodeIDs.Length; i++)
			{
				if (row.PrevNodeIDs[i] == StartNode || (nodes != null && nodes.Contains(row.PrevNodeIDs[i]) == true))
				{
					return true;
				}
			}

			return false;
		}

		// 택1 에서 고르지 않은 쪽이거나, 그 쪽을 지나야만 닿는 노드인가.
		private static bool isBlocked(List<int> nodes, Table_TalentNode.Row row)
		{
			if (hasExclusive(nodes, row) == true)
			{
				return true;
			}

			int count = (row.PrevNodeIDs != null) ? row.PrevNodeIDs.Length : 0;
			for (int i = 0; i < count; i++)
			{
				Table_TalentNode.Row prev = Table_TalentNode.Get(row.PrevNodeIDs[i]);
				if (prev == null || prev.NodeType == TalentNodeType.Start || isBlocked(nodes, prev) == false)
				{
					return false;
				}
			}

			return count > 0;
		}

		// 같은 택1 그룹의 다른 노드가 이미 활성인가.
		private static bool hasExclusive(List<int> nodes, Table_TalentNode.Row row)
		{
			int count = (row.ExclusiveGroup != 0 && nodes != null) ? nodes.Count : 0;
			for (int i = 0; i < count; i++)
			{
				if (nodes[i] == row.ID)
				{
					continue;
				}

				Table_TalentNode.Row other = Table_TalentNode.Get(nodes[i]);
				if (other != null && other.ExclusiveGroup == row.ExclusiveGroup)
				{
					return true;
				}
			}

			return false;
		}

		private static void ensureBuilt()
		{
			if (_built == true)
			{
				return;
			}

			Dictionary<int, Table_TalentNode.Row>.Enumerator e = Table_TalentNode.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_TalentNode.Row row = e.Current.Value;
				if (row.NodeType == TalentNodeType.Start)
				{
					_startNode = row.ID;
				}
				else if (row.NodeType == TalentNodeType.EngraveMain)
				{
					_mainNodes[(int)row.Line] = row.ID;
				}
			}

			_built = true;
		}
	}
}
