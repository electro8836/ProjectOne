using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 각인 노드 하나를 지금 어떻게 보여 줄지 (특성 설계 6.3).
	public enum TalentNodeState
	{
		Locked,			// 이어지지 않았거나 포인트가 모자라다
		Available,		// 지금 찍을 수 있다
		Active,
		Excluded		// 고르지 않은 계열이다
	}

	// 특성 · 각인 규칙 — 포인트 계산 · 점수와 노드 조건 · 최종 상태 검증. 클라·서버 공용 (특성 설계 2~5장).
	//
	// 특성은 레벨 = 포인트이고, 점수마다 스탯이 오르고 정해진 점수에서 단계 효과(TalentStep)가 켜진다.
	// 각인은 선행 노드로 이어지는 한 줄 트리다. 계열의 시작 노드는 포인트 없이 계열을 고를 때 함께 찍힌다 (4.1).
	public static class TalentRules
	{
		private static readonly Dictionary<int, int> _lineStartNodes = new Dictionary<int, int>();	// EngraveLine → 시작 노드 ID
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

		// 남은 특성 포인트 = 캐릭터 레벨 − 넣은 점수 합 (2장)
		public static int GetRemainPoint(TalentDto dto, int characterLevel)
		{
			return characterLevel - GetSpentTrait(dto);
		}

		public static int GetSpentTrait(TalentDto dto)
		{
			int sum = 0;
			int count = getTraitCount(dto);
			for (int i = 0; i < count; i++)
			{
				sum += dto.traits[i].point;
			}

			return sum;
		}

		// 각인 포인트 총량 = 클리어한 각인 포인트 퀘스트 수 (4.2)
		public static int GetEngravePoint(int clearedQuestId)
		{
			int point = 0;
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

		// ── 특성 ──────────────────────────────────────────────────────

		public static int GetTraitPoint(TalentDto dto, int traitId)
		{
			int count = getTraitCount(dto);
			for (int i = 0; i < count; i++)
			{
				if (dto.traits[i].id == traitId)
				{
					return dto.traits[i].point;
				}
			}

			return 0;
		}

		// 그 점수가 올려 주는 스탯 값
		public static float GetTraitValue(Table_TalentTrait.Row row, int point)
		{
			return row.Opt_ValPerPoint * point;
		}

		public static bool IsStepActive(TalentDto dto, Table_TalentStep.Row step)
		{
			return GetTraitPoint(dto, step.TraitID) >= step.Point;
		}

		// 켜진 단계 중 그 규칙을 가진 단계의 수치. 없으면 0.
		public static float GetStepRuleValue(TalentDto dto, TalentRuleType rule)
		{
			Dictionary<int, Table_TalentStep.Row>.Enumerator e = Table_TalentStep.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_TalentStep.Row step = e.Current.Value;
				if (step.RuleType == rule && IsStepActive(dto, step) == true)
				{
					return step.RuleVal_1;
				}
			}

			return 0f;
		}

		// ── 각인 노드 ─────────────────────────────────────────────────

		// 그 계열의 시작 노드 ID. 없는 계열이면 0.
		public static int GetLineStartNode(EngraveLine line)
		{
			ensureBuilt();
			int id;
			return _lineStartNodes.TryGetValue((int)line, out id) == true ? id : 0;
		}

		public static bool IsActive(TalentDto dto, int nodeId)
		{
			return dto != null && dto.engraveNodes != null && dto.engraveNodes.Contains(nodeId);
		}

		public static TalentNodeState GetState(TalentDto dto, int nodeId, int clearedQuestId)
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

			// 각인 시작 노드는 계열을 고를 때 함께 찍힌다 — 따로 활성화하지 않는다.
			if (dto.line == (int)EngraveLine.None)
			{
				return TalentNodeState.Locked;
			}

			if (dto.line != (int)row.Line)
			{
				return TalentNodeState.Excluded;
			}

			bool available = isConnected(dto.engraveNodes, row) == true && GetRemainEngravePoint(dto, clearedQuestId) >= row.Cost;
			return (available == true) ? TalentNodeState.Available : TalentNodeState.Locked;
		}

		// ── 효과 ──────────────────────────────────────────────────────

		// 활성 각인 노드 중 그 규칙을 가진 노드. 없으면 null. 고르지 않은 계열의 노드는 저장 목록에 없으므로 나오지 않는다.
		public static Table_TalentNode.Row FindRule(TalentDto dto, TalentRuleType rule)
		{
			int count = (dto != null && dto.engraveNodes != null) ? dto.engraveNodes.Count : 0;
			for (int i = 0; i < count; i++)
			{
				Table_TalentNode.Row row = Table_TalentNode.Get(dto.engraveNodes[i]);
				if (row != null && row.RuleType == rule)
				{
					return row;
				}
			}

			return null;
		}

		// 특성 단계 · 각인 노드의 정액 전투력 합 (7.4). 특성 점수 · 각인 시작 노드가 올린 스탯은 스탯 점수로 들어간다.
		public static int SumBattlePower(TalentDto dto)
		{
			if (dto == null)
			{
				return 0;
			}

			int sum = 0;
			Dictionary<int, Table_TalentStep.Row>.Enumerator e = Table_TalentStep.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				if (IsStepActive(dto, e.Current.Value) == true)
				{
					sum += e.Current.Value.BattlePower;
				}
			}

			int count = (dto.engraveNodes != null) ? dto.engraveNodes.Count : 0;
			for (int i = 0; i < count; i++)
			{
				Table_TalentNode.Row row = Table_TalentNode.Get(dto.engraveNodes[i]);
				if (row != null)
				{
					sum += row.BattlePower;
				}
			}

			return sum;
		}

		// ── 최종 상태 검증 (8장) ──────────────────────────────────────

		// 저장하려는 최종 상태가 규칙에 맞는가. 어긋나면 이유를 error 에 담는다 — 서버가 거절 응답에 그대로 쓴다.
		// 각인 해금 여부는 퀘스트 규칙(QuestRules.IsUnlocked)이 맡으므로 호출자가 따로 본다.
		public static bool Validate(TalentDto dto, int characterLevel, int clearedQuestId, out string error)
		{
			if (dto == null)
			{
				error = "talent empty";
				return false;
			}

			if (validateTraits(dto, characterLevel, out error) == false)
			{
				return false;
			}

			return validateEngrave(dto, clearedQuestId, out error);
		}

		// 특성마다 1 ~ MaxPoint 점, 합은 레벨 이하.
		private static bool validateTraits(TalentDto dto, int characterLevel, out string error)
		{
			int count = getTraitCount(dto);
			for (int i = 0; i < count; i++)
			{
				TraitPointDto entry = dto.traits[i];
				Table_TalentTrait.Row row = (entry != null) ? Table_TalentTrait.Get(entry.id) : null;
				if (row == null || entry.point <= 0 || entry.point > row.MaxPoint)
				{
					error = "talent trait invalid " + ((entry != null) ? entry.id : 0);
					return false;
				}

				for (int k = 0; k < i; k++)
				{
					if (dto.traits[k].id == entry.id)
					{
						error = "talent trait duplicated " + entry.id;
						return false;
					}
				}
			}

			if (GetSpentTrait(dto) > characterLevel)
			{
				error = "talent point lack";
				return false;
			}

			error = string.Empty;
			return true;
		}

		private static bool validateEngrave(TalentDto dto, int clearedQuestId, out string error)
		{
			int count = (dto.engraveNodes != null) ? dto.engraveNodes.Count : 0;
			if (dto.line == (int)EngraveLine.None)
			{
				error = (count == 0) ? string.Empty : "engrave line empty";
				return count == 0;
			}

			int startNode = GetLineStartNode((EngraveLine)dto.line);
			if (startNode == 0)
			{
				error = "engrave line invalid";
				return false;
			}

			if (count == 0 || dto.engraveNodes.Contains(startNode) == false)
			{
				error = "engrave start node missing";
				return false;
			}

			return validateNodes(dto.engraveNodes, (EngraveLine)dto.line, GetEngravePoint(clearedQuestId), out error);
		}

		private static bool validateNodes(List<int> nodes, EngraveLine line, int point, out string error)
		{
			int count = (nodes != null) ? nodes.Count : 0;
			for (int i = 0; i < count; i++)
			{
				Table_TalentNode.Row row = Table_TalentNode.Get(nodes[i]);
				if (row == null || row.Line != line)
				{
					error = "talent node invalid " + nodes[i];
					return false;
				}

				if (nodes.IndexOf(nodes[i]) != i)
				{
					error = "talent node duplicated " + nodes[i];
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

		private static int getTraitCount(TalentDto dto)
		{
			return (dto != null && dto.traits != null) ? dto.traits.Count : 0;
		}

		// 선행 노드 중 하나라도 활성인가. 선행이 없는 노드(각인 시작 노드)는 이어진 것으로 본다.
		private static bool isConnected(List<int> nodes, Table_TalentNode.Row row)
		{
			if (row.PrevNodeIDs == null || row.PrevNodeIDs.Length == 0)
			{
				return true;
			}

			for (int i = 0; i < row.PrevNodeIDs.Length; i++)
			{
				if (nodes != null && nodes.Contains(row.PrevNodeIDs[i]) == true)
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
				if (row.NodeType == TalentNodeType.EngraveStart)
				{
					_lineStartNodes[(int)row.Line] = row.ID;
				}
			}

			_built = true;
		}
	}
}
