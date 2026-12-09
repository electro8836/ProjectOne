using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 의뢰 게시판 규칙 — 뽑기 · 수락 · 진행 · 보상 · 교체. 클라·서버 공용 (계급 설계 4장).
	//
	// 의뢰는 필드 방 하나에 걸린다. 방(층)이 장소와 난이도를, 등급(일반~신화)과 종류가 목표량 · 보상 크기를,
	// 계급이 나오는 등급과 슬롯 · 수락 수를 정한다.
	// 뽑기는 서버만 한다(클라는 서버가 돌려준 슬롯을 그대로 쓴다). 진행도는 받은 의뢰만, 걸린 방에서 나온
	// 처치 · 제단만 센다 — 클라는 표시용으로 같이 세고, 서버가 처치 배치 정산 · 제단 정산 때 같은 규칙으로 센다.
	public static class ContractRules
	{
		// 의뢰 구조 버전 — 저장값이 이보다 낮으면 게시판을 전부 다시 뽑고 공적을 0 으로 둔다.
		public const int Version = 2;

		public const int FreeSwapsPerDay = 3;
		public const int SwapDiaCost = 50;		// 무료 교체를 다 쓴 뒤 1회 비용 (임시 값)

		// 걸 방 범위 — 클리어한 방이 있는 가장 깊은 층부터 아래로 이만큼 더 (계급 설계 4.5)
		public const int FloorRange = 2;

		// 수배 처치 정산 — 수배 몬스터가 나온 뒤 이보다 빨리 온 처치는 받지 않는다
		public const int BountyMinKillSeconds = 3;

		// ── 슬롯 ──────────────────────────────────────────────────────

		public static int GetSlotCount(MercenaryDto dto)
		{
			Table_MercenaryRank.Row row = MercenaryRules.GetRow(dto);
			return (row != null) ? row.ContractSlot : 0;
		}

		public static int GetAcceptLimit(MercenaryDto dto)
		{
			Table_MercenaryRank.Row row = MercenaryRules.GetRow(dto);
			return (row != null) ? row.AcceptLimit : 0;
		}

		public static int GetAcceptedCount(MercenaryDto dto)
		{
			int count = 0;
			if (dto.contracts == null)
			{
				return 0;
			}

			for (int i = 0; i < dto.contracts.Count; i++)
			{
				if (dto.contracts[i] != null && dto.contracts[i].accepted == true)
				{
					count++;
				}
			}

			return count;
		}

		public static bool IsValidSlot(MercenaryDto dto, int slot)
		{
			return dto.contracts != null && slot >= 0 && slot < dto.contracts.Count && dto.contracts[slot] != null;
		}

		// 의뢰가 걸린 칸인가 — 걸 방이 없어 비어 있는 칸은 false.
		public static bool IsFilled(ContractSlotDto slot)
		{
			return slot != null && Table_Contract.Get(slot.contractId) != null && Table_FieldRoom.Get(slot.roomId) != null;
		}

		// 슬롯 수만큼 채운다. 구조 버전이 낮으면 전부 다시 뽑는다. 테이블에서 사라진 의뢰 · 방이 걸린 칸과
		// 빈 칸도 새로 뽑는다(걸 방이 없으면 빈 칸으로 둔다). 바뀐 게 있으면 true.
		public static bool FillSlots(MercenaryDto dto, FieldSessionDto field, IRandomSource random)
		{
			bool changed = false;
			if (dto.contracts == null)
			{
				dto.contracts = new List<ContractSlotDto>();
				changed = true;
			}

			if (dto.contractVersion < Version)
			{
				dto.contracts.Clear();
				dto.merit = 0;
				dto.bountyRun = null;
				dto.contractVersion = Version;
				changed = true;
			}

			for (int i = 0; i < dto.contracts.Count; i++)
			{
				if (IsFilled(dto.contracts[i]) == true)
				{
					continue;
				}

				ContractSlotDto drawn = Draw(dto, field, random);
				if (dto.contracts[i] == null || drawn.contractId != dto.contracts[i].contractId)
				{
					dto.contracts[i] = drawn;
					changed = true;
				}
			}

			int slotCount = GetSlotCount(dto);
			while (dto.contracts.Count < slotCount)
			{
				dto.contracts.Add(Draw(dto, field, random));
				changed = true;
			}

			return changed;
		}

		// 보고 · 교체로 비운 칸을 새 의뢰로 바꾼다. 계급이 올랐으면 새 계급 기준으로 뽑는다(4.2).
		public static void Redraw(MercenaryDto dto, FieldSessionDto field, int slot, IRandomSource random)
		{
			dto.contracts[slot] = null;
			dto.contracts[slot] = Draw(dto, field, random);
		}

		// ── 뽑기 ──────────────────────────────────────────────────────

		// 등급(계급 확률표) → 종류(걸 방이 있는 종류만, 가중치) → 방 → 수배면 몬스터 · 특성.
		// 한 방에 의뢰 하나 — 다른 칸이 걸리지 않은 방이 있는 종류만 뽑고, 그런 방이 하나도 없을 때만 겹쳐 건다(4.5).
		// 걸 방이 하나도 없으면 빈 칸(contractId 0)을 돌려준다.
		public static ContractSlotDto Draw(MercenaryDto dto, FieldSessionDto field, IRandomSource random)
		{
			ContractSlotDto slot = new ContractSlotDto();
			ItemGradeType grade = drawGrade(MercenaryRules.GetRank(dto), random);

			List<int> killRooms = new List<int>();
			List<int> eliteRooms = new List<int>();
			List<int> altarRooms = new List<int>();
			collectRooms(field, killRooms, eliteRooms, altarRooms);

			int freeCount = removeTaken(dto, killRooms) + removeTaken(dto, eliteRooms) + removeTaken(dto, altarRooms);
			if (freeCount == 0)
			{
				killRooms.Clear();
				eliteRooms.Clear();
				altarRooms.Clear();
				collectRooms(field, killRooms, eliteRooms, altarRooms);
			}

			List<Table_Contract.Row> candidates = new List<Table_Contract.Row>();
			List<int> weights = new List<int>();
			Dictionary<int, Table_Contract.Row>.Enumerator e = Table_Contract.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_Contract.Row row = e.Current.Value;
				if (row.Grade != grade || row.Weight <= 0 || getRooms(row.TargetType, killRooms, eliteRooms, altarRooms).Count == 0)
				{
					continue;
				}

				candidates.Add(row);
				weights.Add(row.Weight);
			}

			int index = WeightedPick.PickIndex(weights, random);
			if (index < 0)
			{
				return slot;
			}

			Table_Contract.Row contract = candidates[index];
			slot.contractId = contract.ID;
			List<int> rooms = getRooms(contract.TargetType, killRooms, eliteRooms, altarRooms);
			slot.roomId = rooms[random.Range(0, rooms.Count)];

			if (contract.TargetType == ContractTargetType.Bounty)
			{
				drawBounty(slot, contract, random);
			}

			return slot;
		}

		private static ItemGradeType drawGrade(int rank, IRandomSource random)
		{
			List<ItemGradeType> grades = new List<ItemGradeType>();
			List<int> weights = new List<int>();
			Dictionary<int, Table_ContractGradeWeight.Row>.Enumerator e = Table_ContractGradeWeight.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_ContractGradeWeight.Row row = e.Current.Value;
				if (row.Rank == rank && row.Weight > 0)
				{
					grades.Add(row.Grade);
					weights.Add(row.Weight);
				}
			}

			int index = WeightedPick.PickIndex(weights, random);
			return (index >= 0) ? grades[index] : ItemGradeType.Normal;
		}

		// 걸 방 후보 (4.5) — 클리어한 방이 있는 가장 깊은 층부터 아래로 FloorRange 개 층.
		// 처치 · 수배는 클리어한 방(제단 방 제외), 정예는 그중 정예 방, 제단은 발견한 제단 방(범위에 없으면 전체).
		private static void collectRooms(FieldSessionDto field, List<int> killRooms, List<int> eliteRooms, List<int> altarRooms)
		{
			if (field == null || field.rooms == null)
			{
				return;
			}

			int deepest = -1;
			for (int i = 0; i < field.rooms.Count; i++)
			{
				FieldRoomDto saved = field.rooms[i];
				Table_FieldRoom.Row room = (saved != null) ? Table_FieldRoom.Get(saved.roomId) : null;
				if (room != null && saved.state == FieldRoomState.Cleared && room.RoomType != FieldRoomType.Altar)
				{
					deepest = System.Math.Max(deepest, GetFloorIndex(room.FieldID));
				}
			}

			List<int> allAltars = new List<int>();
			for (int i = 0; i < field.rooms.Count; i++)
			{
				FieldRoomDto saved = field.rooms[i];
				Table_FieldRoom.Row room = (saved != null) ? Table_FieldRoom.Get(saved.roomId) : null;
				if (room == null)
				{
					continue;
				}

				int floor = GetFloorIndex(room.FieldID);
				bool inRange = deepest >= 0 && floor <= deepest && floor >= deepest - FloorRange;

				if (room.RoomType == FieldRoomType.Altar)
				{
					Table_FieldAltar.Row altar = FieldAltarRules.FindByRoom(room.ID);
					if (altar != null && FieldAltarRules.IsDiscovered(field, altar.ID) == true)
					{
						allAltars.Add(room.ID);
						if (inRange == true)
						{
							altarRooms.Add(room.ID);
						}
					}

					continue;
				}

				if (inRange == false || saved.state != FieldRoomState.Cleared)
				{
					continue;
				}

				killRooms.Add(room.ID);
				if (IsEliteRoom(room) == true)
				{
					eliteRooms.Add(room.ID);
				}
			}

			if (altarRooms.Count == 0)
			{
				altarRooms.AddRange(allAltars);
			}
		}

		private static List<int> getRooms(ContractTargetType type, List<int> killRooms, List<int> eliteRooms, List<int> altarRooms)
		{
			switch (type)
			{
				case ContractTargetType.EliteKill:
					return eliteRooms;
				case ContractTargetType.AltarClear:
					return altarRooms;
				default:
					return killRooms;
			}
		}

		// 다른 칸이 걸린 방을 뺀다. 남은 방 수를 돌려준다.
		private static int removeTaken(MercenaryDto dto, List<int> rooms)
		{
			for (int i = rooms.Count - 1; i >= 0; i--)
			{
				if (isRoomTaken(dto, rooms[i]) == true)
				{
					rooms.RemoveAt(i);
				}
			}

			return rooms.Count;
		}

		private static bool isRoomTaken(MercenaryDto dto, int roomId)
		{
			if (dto.contracts == null)
			{
				return false;
			}

			for (int i = 0; i < dto.contracts.Count; i++)
			{
				if (dto.contracts[i] != null && dto.contracts[i].contractId != 0 && dto.contracts[i].roomId == roomId)
				{
					return true;
				}
			}

			return false;
		}

		// 수배 몬스터(걸린 방 지역의 풀) · 특성(등급 수만큼 겹치지 않게).
		private static void drawBounty(ContractSlotDto slot, Table_Contract.Row contract, IRandomSource random)
		{
			int worldId = GetWorldId(slot.roomId);
			List<int> monsters = new List<int>();
			List<int> weights = new List<int>();
			Dictionary<int, Table_Bounty.Row>.Enumerator e = Table_Bounty.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_Bounty.Row row = e.Current.Value;
				if (row.WorldID == worldId && row.Weight > 0 && Table_Monster.Get(row.MonsterID) != null)
				{
					monsters.Add(row.MonsterID);
					weights.Add(row.Weight);
				}
			}

			int index = WeightedPick.PickIndex(weights, random);
			slot.bountyMonsterId = (index >= 0) ? monsters[index] : 0;

			Table_ContractGrade.Row grade = GetGrade(contract);
			int traitCount = (grade != null) ? System.Math.Min(grade.BountyTraits, MonsterTraitRules.All.Length) : 0;
			List<int> pool = new List<int>();
			for (int i = 0; i < MonsterTraitRules.All.Length; i++)
			{
				pool.Add((int)MonsterTraitRules.All[i]);
			}

			slot.bountyTraits = new List<int>();
			for (int i = 0; i < traitCount; i++)
			{
				int pick = random.Range(0, pool.Count);
				slot.bountyTraits.Add(pool[pick]);
				pool.RemoveAt(pick);
			}
		}

		// ── 방 · 층 ───────────────────────────────────────────────────

		// 층 순서 — 월드 순 → 층 순. 월드가 바뀌어도 이어서 센다.
		public static int GetFloorIndex(int fieldId)
		{
			Table_Field.Row field = Table_Field.Get(fieldId);
			if (field == null)
			{
				return -1;
			}

			return field.WorldID * 1000 + field.Order;
		}

		public static int GetWorldId(int roomId)
		{
			Table_FieldRoom.Row room = Table_FieldRoom.Get(roomId);
			Table_Field.Row field = (room != null) ? Table_Field.Get(room.FieldID) : null;
			return (field != null) ? field.WorldID : 0;
		}

		// 정예 방 — 정예 스폰 그룹이 있는 방 (월드진행 설계 9장).
		public static bool IsEliteRoom(Table_FieldRoom.Row room)
		{
			return room != null && room.EliteSpawnGroupIDs != null && room.EliteSpawnGroupIDs.Length > 0 && room.EliteChance > 0;
		}

		// ── 조회 ──────────────────────────────────────────────────────

		public static Table_ContractGrade.Row GetGrade(Table_Contract.Row contract)
		{
			return (contract != null) ? Table_ContractGrade.Get((int)contract.Grade) : null;
		}

		public static Table_ContractKind.Row GetKind(ContractTargetType type)
		{
			Dictionary<int, Table_ContractKind.Row>.Enumerator e = Table_ContractKind.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				if (e.Current.Value.TargetType == type)
				{
					return e.Current.Value;
				}
			}

			return null;
		}

		// 보고하면 받는 공적 — 등급 공적 점수 × 종류 계수, 버림, 최소 1 (4.7).
		public static int GetMerit(ContractSlotDto slot)
		{
			Table_Contract.Row contract = (slot != null) ? Table_Contract.Get(slot.contractId) : null;
			Table_ContractGrade.Row grade = GetGrade(contract);
			if (grade == null)
			{
				return 0;
			}

			Table_ContractKind.Row kind = GetKind(contract.TargetType);
			int ratio = (kind != null) ? kind.Ratio : 1000;
			return System.Math.Max((int)((long)grade.Merit * ratio / 1000), 1);
		}

		// 보상 배율(퍼밀 곱) — 등급 보상 배율 × 종류 계수. 1000 이 1배다.
		public static int GetRewardRatio(ContractSlotDto slot)
		{
			Table_Contract.Row contract = (slot != null) ? Table_Contract.Get(slot.contractId) : null;
			Table_ContractGrade.Row grade = GetGrade(contract);
			if (grade == null)
			{
				return 1000;
			}

			Table_ContractKind.Row kind = GetKind(contract.TargetType);
			int ratio = (kind != null) ? kind.Ratio : 1000;
			return (int)((long)grade.RewardRatio * ratio / 1000);
		}

		// 배율을 곱한 수량 — 버림, 최소 1.
		public static int ScaleCount(int count, int ratio)
		{
			return System.Math.Max((int)((long)count * ratio / 1000), 1);
		}

		// 걸린 층의 의뢰 보상 그룹.
		public static int GetRewardGroup(ContractSlotDto slot)
		{
			Table_FieldRoom.Row room = (slot != null) ? Table_FieldRoom.Get(slot.roomId) : null;
			Table_Field.Row field = (room != null) ? Table_Field.Get(room.FieldID) : null;
			return (field != null) ? field.ContractRewardGroup : 0;
		}

		// 장비를 확정으로 주는가 — 영웅 이상 수배 (4.7).
		public static bool GivesEquipment(ContractSlotDto slot)
		{
			Table_Contract.Row contract = (slot != null) ? Table_Contract.Get(slot.contractId) : null;
			Table_ContractGrade.Row grade = GetGrade(contract);
			return grade != null && grade.BountyEquip == true && contract.TargetType == ContractTargetType.Bounty;
		}

		// 수배 몬스터 레벨 — 걸린 방 몬스터 레벨 + 등급 가산.
		public static int GetBountyLevel(ContractSlotDto slot)
		{
			Table_Contract.Row contract = (slot != null) ? Table_Contract.Get(slot.contractId) : null;
			Table_ContractGrade.Row grade = GetGrade(contract);
			Table_FieldRoom.Row room = (slot != null) ? Table_FieldRoom.Get(slot.roomId) : null;
			int level = (room != null) ? room.MonsterLevel : 1;
			return System.Math.Max(level + ((grade != null) ? grade.BountyLevel : 0), 1);
		}

		// ── 보상 굴리기 ───────────────────────────────────────────────

		// 보고 보상을 굴려 buffer 에 누적한다 (4.7).
		//   층 의뢰 보상 그룹 × 배율 (장비는 배율 없음) + 등급 추가 보상(보호석 · 재련석) + 영웅 이상 수배면 장비 1개(최소 의뢰 등급).
		public static void RollReward(ContractSlotDto slot, IRandomSource random, List<RolledReward> buffer)
		{
			Table_Contract.Row contract = Table_Contract.Get(slot.contractId);
			Table_ContractGrade.Row grade = GetGrade(contract);
			if (contract == null || grade == null)
			{
				return;
			}

			int start = buffer.Count;
			RewardRoller.Roll(GetRewardGroup(slot), 0, random, buffer, null);
			int ratio = GetRewardRatio(slot);
			for (int i = start; i < buffer.Count; i++)
			{
				if (buffer[i].isEquipment == false)
				{
					RolledReward scaled = buffer[i];
					scaled.count = ScaleCount(scaled.count, ratio);
					buffer[i] = scaled;
				}
			}

			RewardRoller.Roll(grade.BonusRewardGroupID, 0, random, buffer, null);

			if (GivesEquipment(slot) == false)
			{
				return;
			}

			Table_FieldRoom.Row room = Table_FieldRoom.Get(slot.roomId);
			Table_Field.Row field = (room != null) ? Table_Field.Get(room.FieldID) : null;
			if (field == null)
			{
				return;
			}

			int equipStart = buffer.Count;
			RewardRoller.Roll(field.BountyEquipRewardGroup, 0, random, buffer, null);
			for (int i = equipStart; i < buffer.Count; i++)
			{
				if (buffer[i].isEquipment == true && buffer[i].grade < contract.Grade)
				{
					RolledReward raised = buffer[i];
					raised.grade = clampGrade(raised.itemId, contract.Grade);
					buffer[i] = raised;
				}
			}
		}

		// 최소 등급을 올리되 장비 최대 등급은 넘기지 않는다.
		private static ItemGradeType clampGrade(int itemId, ItemGradeType grade)
		{
			Table_Equipment.Row equipment = Table_Equipment.Get(itemId);
			if (equipment != null && equipment.MaxGrade != ItemGradeType.None && grade > equipment.MaxGrade)
			{
				return equipment.MaxGrade;
			}

			return grade;
		}

		// ── 진행 ──────────────────────────────────────────────────────

		public static bool IsBounty(ContractSlotDto slot)
		{
			Table_Contract.Row row = (slot != null) ? Table_Contract.Get(slot.contractId) : null;
			return row != null && row.TargetType == ContractTargetType.Bounty;
		}

		// 수배 몬스터가 나올 차례인가 — 받은 수배 의뢰가 출현 처치 수를 채웠고 아직 잡지 않았다.
		public static bool IsBountyReady(ContractSlotDto slot)
		{
			Table_Contract.Row row = (slot != null) ? Table_Contract.Get(slot.contractId) : null;
			return row != null && row.TargetType == ContractTargetType.Bounty && slot.accepted == true
				&& slot.progress >= row.TargetCount && slot.bountyKilled == false;
		}

		public static bool IsComplete(ContractSlotDto slot)
		{
			Table_Contract.Row row = (slot != null) ? Table_Contract.Get(slot.contractId) : null;
			if (row == null || slot.accepted == false)
			{
				return false;
			}

			if (row.TargetType == ContractTargetType.Bounty)
			{
				return slot.bountyKilled;
			}

			return slot.progress >= row.TargetCount;
		}

		// 처치 1마리 — 받은 의뢰 중 걸린 방이 같은 칸만 올린다. 처치 · 수배(출현 전)는 일반 · 정예, 정예 처치는 정예만.
		// 보스는 세지 않는다. 바뀐 게 있으면 true.
		public static bool CountKill(MercenaryDto dto, int roomId, int monsterId)
		{
			Table_Monster.Row monster = Table_Monster.Get(monsterId);
			if (dto.contracts == null || roomId == 0 || monster == null)
			{
				return false;
			}

			bool isNormal = monster.MonsterType == MonsterType.Normal;
			bool isElite = monster.MonsterType == MonsterType.Elite;
			bool changed = false;
			for (int i = 0; i < dto.contracts.Count; i++)
			{
				ContractSlotDto slot = dto.contracts[i];
				Table_Contract.Row row = (slot != null) ? Table_Contract.Get(slot.contractId) : null;
				if (row == null || slot.accepted == false || slot.roomId != roomId || slot.progress >= row.TargetCount)
				{
					continue;
				}

				bool counts = false;
				switch (row.TargetType)
				{
					case ContractTargetType.MonsterKill:
					case ContractTargetType.Bounty:
						counts = isNormal == true || isElite == true;
						break;
					case ContractTargetType.EliteKill:
						counts = isElite;
						break;
				}

				if (counts == true)
				{
					slot.progress++;
					changed = true;
				}
			}

			return changed;
		}

		// 제단 판 성공 — 그 제단 방에 걸린 받은 제단 의뢰를 올린다.
		public static bool CountAltarClear(MercenaryDto dto, int roomId)
		{
			if (dto.contracts == null)
			{
				return false;
			}

			bool changed = false;
			for (int i = 0; i < dto.contracts.Count; i++)
			{
				ContractSlotDto slot = dto.contracts[i];
				Table_Contract.Row row = (slot != null) ? Table_Contract.Get(slot.contractId) : null;
				if (row == null || row.TargetType != ContractTargetType.AltarClear || slot.accepted == false
					|| slot.roomId != roomId || slot.progress >= row.TargetCount)
				{
					continue;
				}

				slot.progress++;
				changed = true;
			}

			return changed;
		}

		// ── 수락 · 포기 ───────────────────────────────────────────────

		public static bool CanAccept(MercenaryDto dto, int slot)
		{
			return IsValidSlot(dto, slot) == true && IsFilled(dto.contracts[slot]) == true && dto.contracts[slot].accepted == false
				&& GetAcceptedCount(dto) < GetAcceptLimit(dto);
		}

		// 포기 — 받지 않은 상태로 게시판에 남고 진행도(처치 수 · 수배 출현)는 사라진다(4.4).
		public static void Abandon(MercenaryDto dto, int slot)
		{
			ContractSlotDto contract = dto.contracts[slot];
			contract.accepted = false;
			contract.progress = 0;
			contract.bountyKilled = false;
			if (dto.bountyRun != null && dto.bountyRun.slot == slot && dto.bountyRun.runId > 0)
			{
				CloseBountyRun(dto);
			}
		}

		// 수배 런을 닫는다 — runId 는 음수로 남겨 다음 발급 번호를 잇는다.
		public static void CloseBountyRun(MercenaryDto dto)
		{
			if (dto.bountyRun == null)
			{
				return;
			}

			dto.bountyRun.runId = -System.Math.Abs(dto.bountyRun.runId);
			dto.bountyRun.slot = -1;
			dto.bountyRun.startUnixMs = 0;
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
