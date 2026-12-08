using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 의뢰 게시판 규칙 — 뽑기·진행·교체. 클라·서버 공용 (계급 설계 4장).
	//
	// 뽑기는 서버만 한다(클라는 서버가 돌려준 슬롯을 그대로 쓴다). 진행도는 클라가 표시용으로 같이 세고,
	// 서버가 처치 배치 정산(FieldSettle)·제단 정산(FieldAltarSettle) 때 같은 규칙으로 센다.
	public static class ContractRules
	{
		public const int FreeSwapsPerDay = 3;
		public const int SwapDiaCost = 50;		// 무료 교체를 다 쓴 뒤 1회 비용 (임시 값)

		// ── 슬롯 ──────────────────────────────────────────────────────

		public static int GetSlotCount(MercenaryDto dto)
		{
			Table_MercenaryRank.Row row = MercenaryRules.GetRow(dto);
			return (row != null) ? row.ContractSlot : 0;
		}

		// 슬롯 수만큼 채운다. 테이블에서 사라진 의뢰가 걸린 칸도 새로 뽑는다. 바뀐 게 있으면 true.
		public static bool FillSlots(MercenaryDto dto, IRandomSource random)
		{
			if (dto.contracts == null)
			{
				dto.contracts = new List<ContractSlotDto>();
			}

			bool changed = false;
			int rank = MercenaryRules.GetRank(dto);
			for (int i = 0; i < dto.contracts.Count; i++)
			{
				if (dto.contracts[i] == null || Table_Contract.Get(dto.contracts[i].contractId) == null)
				{
					dto.contracts[i] = Draw(rank, random);
					changed = true;
				}
			}

			int slotCount = GetSlotCount(dto);
			while (dto.contracts.Count < slotCount)
			{
				dto.contracts.Add(Draw(rank, random));
				changed = true;
			}

			return changed;
		}

		// 보고·교체로 비운 칸을 새 의뢰로 바꾼다. 계급이 올랐으면 새 계급 기준으로 뽑는다(4.2).
		public static void Redraw(MercenaryDto dto, int slot, IRandomSource random)
		{
			dto.contracts[slot] = Draw(MercenaryRules.GetRank(dto), random);
		}

		public static bool IsValidSlot(MercenaryDto dto, int slot)
		{
			return dto.contracts != null && slot >= 0 && slot < dto.contracts.Count && dto.contracts[slot] != null;
		}

		// ── 뽑기 ──────────────────────────────────────────────────────

		// 등급(내 계급 −1/0/+1)을 먼저 뽑고, 그 등급의 의뢰를 가중치로 뽑는다(4.1).
		// 없는 쪽 등급(F 아래·SSS 위)의 확률은 같은 등급에 합친다.
		public static ContractSlotDto Draw(int rank, IRandomSource random)
		{
			int grade = drawGrade(rank, random);

			List<Table_Contract.Row> candidates = new List<Table_Contract.Row>();
			int totalWeight = 0;
			Dictionary<int, Table_Contract.Row>.Enumerator e = Table_Contract.All().GetEnumerator();
			while (e.MoveNext())
			{
				Table_Contract.Row row = e.Current.Value;
				if (row.Grade == grade && row.Weight > 0)
				{
					candidates.Add(row);
					totalWeight += row.Weight;
				}
			}

			ContractSlotDto slot = new ContractSlotDto();
			if (totalWeight <= 0)
			{
				return slot;
			}

			int pick = random.Range(0, totalWeight);
			for (int i = 0; i < candidates.Count; i++)
			{
				pick -= candidates[i].Weight;
				if (pick < 0)
				{
					slot.contractId = candidates[i].ID;
					break;
				}
			}

			return slot;
		}

		private static int drawGrade(int rank, IRandomSource random)
		{
			List<int> grades = new List<int>();
			List<int> weights = new List<int>();
			int totalWeight = 0;
			Dictionary<int, Table_ContractGradeWeight.Row>.Enumerator e = Table_ContractGradeWeight.All().GetEnumerator();
			while (e.MoveNext())
			{
				Table_ContractGradeWeight.Row row = e.Current.Value;
				if (row.Weight <= 0)
				{
					continue;
				}

				int grade = rank + row.Diff;
				if (Table_MercenaryRank.Get(grade) == null)
				{
					grade = rank;
				}

				grades.Add(grade);
				weights.Add(row.Weight);
				totalWeight += row.Weight;
			}

			if (totalWeight <= 0)
			{
				return rank;
			}

			int pick = random.Range(0, totalWeight);
			for (int i = 0; i < grades.Count; i++)
			{
				pick -= weights[i];
				if (pick < 0)
				{
					return grades[i];
				}
			}

			return rank;
		}

		// ── 진행 ──────────────────────────────────────────────────────

		public static bool IsComplete(ContractSlotDto slot)
		{
			Table_Contract.Row row = (slot != null) ? Table_Contract.Get(slot.contractId) : null;
			return row != null && slot.progress >= row.TargetCount;
		}

		// 같은 종류의 의뢰 칸을 모두 올린다(목표량이 상한). 바뀐 게 있으면 true.
		public static bool AddProgress(MercenaryDto dto, ContractTargetType type, int amount)
		{
			if (dto.contracts == null || amount <= 0)
			{
				return false;
			}

			bool changed = false;
			for (int i = 0; i < dto.contracts.Count; i++)
			{
				ContractSlotDto slot = dto.contracts[i];
				Table_Contract.Row row = (slot != null) ? Table_Contract.Get(slot.contractId) : null;
				if (row == null || row.TargetType != type || slot.progress >= row.TargetCount)
				{
					continue;
				}

				slot.progress = System.Math.Min(slot.progress + amount, row.TargetCount);
				changed = true;
			}

			return changed;
		}

		// 처치 1마리 — 일반은 MonsterKill, 정예는 EliteKill. 보스는 세지 않는다.
		public static bool CountKill(MercenaryDto dto, int monsterId)
		{
			Table_Monster.Row monster = Table_Monster.Get(monsterId);
			if (monster == null)
			{
				return false;
			}

			switch (monster.MonsterType)
			{
				case MonsterType.Normal:
					return AddProgress(dto, ContractTargetType.MonsterKill, 1);

				case MonsterType.Elite:
					return AddProgress(dto, ContractTargetType.EliteKill, 1);

				default:
					return false;
			}
		}

		// ── 교체 ──────────────────────────────────────────────────────

		public static int GetFreeSwapsLeft(MercenaryDto dto, int today)
		{
			int used = (dto.swapDay == today) ? dto.swapsUsed : 0;
			return System.Math.Max(FreeSwapsPerDay - used, 0);
		}

		// 이번 교체 비용(다이아) — 무료 횟수가 남았으면 0.
		public static int GetSwapCost(MercenaryDto dto, int today)
		{
			return (GetFreeSwapsLeft(dto, today) > 0) ? 0 : SwapDiaCost;
		}

		// 교체 1회를 기록한다. 무료 횟수를 썼으면 true.
		public static bool MarkSwap(MercenaryDto dto, int today)
		{
			if (dto.swapDay != today)
			{
				dto.swapDay = today;
				dto.swapsUsed = 0;
			}

			if (dto.swapsUsed >= FreeSwapsPerDay)
			{
				return false;
			}

			dto.swapsUsed++;
			return true;
		}
	}
}
