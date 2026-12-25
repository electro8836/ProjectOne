using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 도감 규칙 — 항목 목록 · 처치 단계 · 수령 · 완성 보너스. 클라·서버 공용 (도감 설계).
	//
	// 항목 목록은 별도 테이블 없이 기존 테이블에서 파생한다(7.1).
	//   몬스터 — 지역(Field) 순서대로 방의 일반 · 정예 스폰 그룹과 조우 스폰 그룹에서 처음 나오는 지역에 둔다.
	//            월드보스(WorldBoss)는 그 월드의 마지막 줄(fieldId 0)이다.
	//            기사 · 도전 콘텐츠 몬스터 · 월드보스 소환물은 이 경로에 없어 도감에 들어오지 않는다.
	//   장비   — Equipment 전 행, 티어별.
	public static class CodexRules
	{
		public const int MaxStep = 3;

		// 몬스터 칸 하나 — fieldId 0 은 월드보스 줄이다.
		public sealed class MonsterEntry
		{
			public int monsterId;
			public int worldId;
			public int fieldId;
			public int order;		// 목록에 넣은 순서 — 같은 월드 안의 정렬 기준
		}

		private static readonly List<MonsterEntry> _monsters = new List<MonsterEntry>();
		private static readonly Dictionary<int, MonsterEntry> _monsterIndex = new Dictionary<int, MonsterEntry>();
		private static readonly List<int> _worlds = new List<int>();
		private static readonly List<int> _equipments = new List<int>();
		private static readonly HashSet<int> _equipmentSet = new HashSet<int>();
		private static readonly List<int> _tiers = new List<int>();
		private static readonly Dictionary<int, Table_CodexKillMilestone.Row> _milestones = new Dictionary<int, Table_CodexKillMilestone.Row>();
		private static bool _built;

		// ── 항목 목록 ─────────────────────────────────────────────────

		// 도감 순서대로의 몬스터 칸 전체.
		public static IReadOnlyList<MonsterEntry> Monsters
		{
			get
			{
				ensureBuilt();
				return _monsters;
			}
		}

		// 몬스터 칸이 하나라도 있는 월드 ID(오름차순).
		public static IReadOnlyList<int> Worlds
		{
			get
			{
				ensureBuilt();
				return _worlds;
			}
		}

		// 장비가 하나라도 있는 티어(오름차순).
		public static IReadOnlyList<int> Tiers
		{
			get
			{
				ensureBuilt();
				return _tiers;
			}
		}

		// 도감 몬스터가 아니면 null.
		public static MonsterEntry FindMonster(int monsterId)
		{
			ensureBuilt();
			MonsterEntry entry;
			_monsterIndex.TryGetValue(monsterId, out entry);
			return entry;
		}

		public static bool IsWorldBoss(int monsterId)
		{
			MonsterEntry entry = FindMonster(monsterId);
			return entry != null && entry.fieldId == 0;
		}

		public static void CollectWorldMonsters(int worldId, List<MonsterEntry> buffer)
		{
			ensureBuilt();
			for (int i = 0; i < _monsters.Count; i++)
			{
				if (_monsters[i].worldId == worldId)
				{
					buffer.Add(_monsters[i]);
				}
			}
		}

		// 서식지 — 그 몬스터가 나오는 지역(방 스폰 · 조우), 지역 순서대로. 월드보스는 비어 있다.
		public static void CollectHabitat(int monsterId, List<Table_Field.Row> buffer)
		{
			Dictionary<int, Table_FieldRoom.Row>.Enumerator e = Table_FieldRoom.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_FieldRoom.Row room = e.Current.Value;
				Table_Field.Row field = Table_Field.Get(room.FieldID);
				if (field == null || buffer.Contains(field) == true)
				{
					continue;
				}

				Table_FieldEncounter.Row encounter = (room.EncounterID > 0) ? Table_FieldEncounter.Get(room.EncounterID) : null;
				if (groupsHave(room.NormalSpawnGroupIDs, monsterId) == true || groupsHave(room.EliteSpawnGroupIDs, monsterId) == true
					|| (encounter != null && groupsHave(encounter.SpawnGroupIDs, monsterId) == true))
				{
					buffer.Add(field);
				}
			}

			buffer.Sort(compareField);
		}

		private static bool groupsHave(int[] groupIds, int monsterId)
		{
			if (groupIds == null)
			{
				return false;
			}

			Dictionary<int, Table_MonsterSpawn.Row>.Enumerator e = Table_MonsterSpawn.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_MonsterSpawn.Row spawn = e.Current.Value;
				if (spawn.MonsterID == monsterId && System.Array.IndexOf(groupIds, spawn.GroupID) >= 0)
				{
					return true;
				}
			}

			return false;
		}

		public static bool IsEquipment(int itemId)
		{
			ensureBuilt();
			return _equipmentSet.Contains(itemId);
		}

		// 티어의 장비 행 ID(오름차순).
		public static void CollectTierEquipments(int tier, List<int> buffer)
		{
			ensureBuilt();
			for (int i = 0; i < _equipments.Count; i++)
			{
				Table_Equipment.Row row = Table_Equipment.Get(_equipments[i]);
				if (row.Tier == tier)
				{
					buffer.Add(row.ID);
				}
			}
		}

		// ── 몬스터 처치 ───────────────────────────────────────────────

		public static CodexKillDto FindKill(CodexDto codex, int monsterId)
		{
			if (codex == null || codex.kills == null)
			{
				return null;
			}

			for (int i = 0; i < codex.kills.Count; i++)
			{
				if (codex.kills[i] != null && codex.kills[i].monsterId == monsterId)
				{
					return codex.kills[i];
				}
			}

			return null;
		}

		public static int GetKillCount(CodexDto codex, int monsterId)
		{
			CodexKillDto kill = FindKill(codex, monsterId);
			return (kill != null) ? kill.count : 0;
		}

		// 처치 수를 더한다. 도감 몬스터가 아니면 아무것도 하지 않고 false.
		public static bool AddKill(CodexDto codex, int monsterId, int count)
		{
			if (codex == null || count <= 0 || FindMonster(monsterId) == null)
			{
				return false;
			}

			CodexKillDto kill = FindKill(codex, monsterId);
			if (kill == null)
			{
				kill = new CodexKillDto();
				kill.monsterId = monsterId;
				codex.kills.Add(kill);
			}

			kill.count += count;
			return true;
		}

		// 등급 · 단계의 처치 단계 행. 없으면 null.
		public static Table_CodexKillMilestone.Row GetMilestone(MonsterType type, int step)
		{
			ensureBuilt();
			Table_CodexKillMilestone.Row row;
			_milestones.TryGetValue(milestoneKey(type, step), out row);
			return row;
		}

		// 그 몬스터의 마지막 처치 단계. 지역 보스 · 미니 보스는 한 번만 잡을 수 있어 1단계뿐이다(도감 설계 3.2).
		public static int GetMaxStep(int monsterId)
		{
			Table_Monster.Row monster = Table_Monster.Get(monsterId);
			return (monster != null && monster.MonsterType == MonsterType.Boss && IsWorldBoss(monsterId) == false) ? 1 : MaxStep;
		}

		// 처치 수로 도달한 단계(0 ~ GetMaxStep).
		public static int GetReachedStep(int monsterId, int count)
		{
			Table_Monster.Row monster = Table_Monster.Get(monsterId);
			if (monster == null)
			{
				return 0;
			}

			int reached = 0;
			int maxStep = GetMaxStep(monsterId);
			for (int step = 1; step <= maxStep; step++)
			{
				Table_CodexKillMilestone.Row row = GetMilestone(monster.MonsterType, step);
				if (row == null || count < row.KillCount)
				{
					break;
				}

				reached = step;
			}

			return reached;
		}

		// ── 장비 등록 ─────────────────────────────────────────────────

		// 처음 얻은 장비를 등록한다. 도감 장비가 아니거나 이미 있으면 false.
		public static bool RegisterEquipment(List<int> registered, int itemId)
		{
			if (registered == null || IsEquipment(itemId) == false || registered.Contains(itemId) == true)
			{
				return false;
			}

			registered.Add(itemId);
			return true;
		}

		// 지금 가진 장비를 등록 집합에 채운다 — 도감 이전에 얻은 장비(로그인 때 서버가 부른다).
		public static bool RegisterOwned(InventoryDto inventory)
		{
			if (inventory == null || inventory.equipments == null)
			{
				return false;
			}

			if (inventory.codexEquipments == null)
			{
				inventory.codexEquipments = new List<int>();
			}

			bool changed = false;
			for (int i = 0; i < inventory.equipments.Count; i++)
			{
				if (inventory.equipments[i] != null && RegisterEquipment(inventory.codexEquipments, inventory.equipments[i].itemId) == true)
				{
					changed = true;
				}
			}

			return changed;
		}

		// ── 완성 ──────────────────────────────────────────────────────

		// 그 월드의 몬스터를 전부 등록했는가.
		public static bool IsWorldComplete(CodexDto codex, int worldId)
		{
			ensureBuilt();
			bool any = false;
			for (int i = 0; i < _monsters.Count; i++)
			{
				if (_monsters[i].worldId != worldId)
				{
					continue;
				}

				any = true;
				if (GetKillCount(codex, _monsters[i].monsterId) <= 0)
				{
					return false;
				}
			}

			return any;
		}

		// 그 티어의 장비를 전부 등록했는가.
		public static bool IsTierComplete(List<int> registered, int tier)
		{
			ensureBuilt();
			bool any = false;
			for (int i = 0; i < _equipments.Count; i++)
			{
				Table_Equipment.Row row = Table_Equipment.Get(_equipments[i]);
				if (row.Tier != tier)
				{
					continue;
				}

				any = true;
				if (registered == null || registered.Contains(row.ID) == false)
				{
					return false;
				}
			}

			return any;
		}

		// 분류 · 묶음(월드 ID 또는 티어)의 완성 보너스 행. 없으면 null.
		public static Table_CodexCompletion.Row GetCompletion(CodexCategory category, int groupId)
		{
			Dictionary<int, Table_CodexCompletion.Row>.Enumerator e = Table_CodexCompletion.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_CodexCompletion.Row row = e.Current.Value;
				if (row.Category == category && row.GroupID == groupId)
				{
					return row;
				}
			}

			return null;
		}

		// 받은 완성 보너스 행 — 스탯 · 전투력에 들어가는 것.
		public static void CollectClaimedBonuses(CodexDto codex, List<Table_CodexCompletion.Row> buffer)
		{
			if (codex == null || codex.completions == null)
			{
				return;
			}

			for (int i = 0; i < codex.completions.Count; i++)
			{
				Table_CodexCompletion.Row row = Table_CodexCompletion.Get(codex.completions[i]);
				if (row != null)
				{
					buffer.Add(row);
				}
			}
		}

		// ── 수령 ──────────────────────────────────────────────────────

		// 받을 것이 하나라도 있는가 — 메뉴 알림 점.
		public static bool HasClaimable(CodexDto codex, List<int> registeredEquipments)
		{
			return collect(codex, registeredEquipments, null, null, false) > 0;
		}

		// 받을 수 있는 것을 전부 받은 것으로 표시한다(서버). 굴릴 보상 그룹은 rewardGroups 에,
		// 이번에 받은 완성 보너스는 completions 에 담는다. 받은 건수를 돌려준다.
		public static int Claim(CodexDto codex, List<int> registeredEquipments, List<int> rewardGroups, List<int> completions)
		{
			return collect(codex, registeredEquipments, rewardGroups, completions, true);
		}

		private static int collect(CodexDto codex, List<int> registeredEquipments, List<int> rewardGroups, List<int> completions, bool mark)
		{
			if (codex == null)
			{
				return 0;
			}

			ensureBuilt();
			int claimed = 0;

			// 몬스터 — 등록 보상과 도달한 처치 단계 보상
			Table_CodexCategory.Row monsterCategory = Table_CodexCategory.Get(CodexCategory.Monster);
			for (int i = 0; i < codex.kills.Count; i++)
			{
				CodexKillDto kill = codex.kills[i];
				if (kill == null || kill.count <= 0 || FindMonster(kill.monsterId) == null)
				{
					continue;
				}

				if (kill.registerClaimed == false)
				{
					claimed++;
					addGroup(rewardGroups, (monsterCategory != null) ? monsterCategory.RegisterRewardGroupID : 0);
					if (mark == true)
					{
						kill.registerClaimed = true;
					}
				}

				int reached = GetReachedStep(kill.monsterId, kill.count);
				MonsterType type = Table_Monster.Get(kill.monsterId).MonsterType;
				for (int step = kill.claimedStep + 1; step <= reached; step++)
				{
					claimed++;
					addGroup(rewardGroups, GetMilestone(type, step).RewardGroupID);
				}

				if (mark == true && reached > kill.claimedStep)
				{
					kill.claimedStep = reached;
				}
			}

			// 장비 — 등록 보상
			Table_CodexCategory.Row equipmentCategory = Table_CodexCategory.Get(CodexCategory.Equipment);
			if (registeredEquipments != null)
			{
				for (int i = 0; i < registeredEquipments.Count; i++)
				{
					int itemId = registeredEquipments[i];
					if (IsEquipment(itemId) == false || codex.claimedEquipments.Contains(itemId) == true)
					{
						continue;
					}

					claimed++;
					addGroup(rewardGroups, (equipmentCategory != null) ? equipmentCategory.RegisterRewardGroupID : 0);
					if (mark == true)
					{
						codex.claimedEquipments.Add(itemId);
					}
				}
			}

			// 완성 보너스
			for (int i = 0; i < _worlds.Count; i++)
			{
				if (IsWorldComplete(codex, _worlds[i]) == true)
				{
					claimed += collectCompletion(codex, GetCompletion(CodexCategory.Monster, _worlds[i]), completions, mark);
				}
			}

			for (int i = 0; i < _tiers.Count; i++)
			{
				if (IsTierComplete(registeredEquipments, _tiers[i]) == true)
				{
					claimed += collectCompletion(codex, GetCompletion(CodexCategory.Equipment, _tiers[i]), completions, mark);
				}
			}

			return claimed;
		}

		private static int collectCompletion(CodexDto codex, Table_CodexCompletion.Row row, List<int> completions, bool mark)
		{
			if (row == null || codex.completions.Contains(row.ID) == true)
			{
				return 0;
			}

			if (completions != null)
			{
				completions.Add(row.ID);
			}

			if (mark == true)
			{
				codex.completions.Add(row.ID);
			}

			return 1;
		}

		private static void addGroup(List<int> rewardGroups, int groupId)
		{
			if (rewardGroups != null && groupId > 0)
			{
				rewardGroups.Add(groupId);
			}
		}

		// ── 구축 ──────────────────────────────────────────────────────

		private static int milestoneKey(MonsterType type, int step)
		{
			return (int)type * 100 + step;
		}

		private static void ensureBuilt()
		{
			if (_built == true)
			{
				return;
			}

			_built = true;
			buildMonsters();
			buildEquipments();

			Dictionary<int, Table_CodexKillMilestone.Row>.Enumerator me = Table_CodexKillMilestone.All().GetEnumerator();
			while (me.MoveNext() == true)
			{
				Table_CodexKillMilestone.Row row = me.Current.Value;
				_milestones[milestoneKey(row.MonsterType, row.Step)] = row;
			}
		}

		private static void buildMonsters()
		{
			// 스폰 그룹 → 몬스터 (행 ID 순)
			List<Table_MonsterSpawn.Row> spawns = new List<Table_MonsterSpawn.Row>(Table_MonsterSpawn.All().Values);
			spawns.Sort(compareSpawn);

			List<Table_Field.Row> fields = new List<Table_Field.Row>(Table_Field.All().Values);
			fields.Sort(compareField);

			List<Table_FieldRoom.Row> rooms = new List<Table_FieldRoom.Row>(Table_FieldRoom.All().Values);
			rooms.Sort(compareRoom);

			for (int f = 0; f < fields.Count; f++)
			{
				Table_Field.Row field = fields[f];
				for (int r = 0; r < rooms.Count; r++)
				{
					Table_FieldRoom.Row room = rooms[r];
					if (room.FieldID != field.ID)
					{
						continue;
					}

					addGroups(room.NormalSpawnGroupIDs, spawns, field.WorldID, field.ID);
					addGroups(room.EliteSpawnGroupIDs, spawns, field.WorldID, field.ID);

					Table_FieldEncounter.Row encounter = (room.EncounterID > 0) ? Table_FieldEncounter.Get(room.EncounterID) : null;
					if (encounter != null)
					{
						addGroups(encounter.SpawnGroupIDs, spawns, field.WorldID, field.ID);
					}
				}
			}

			List<Table_WorldBoss.Row> bosses = new List<Table_WorldBoss.Row>(Table_WorldBoss.All().Values);
			bosses.Sort(compareWorldBoss);
			for (int i = 0; i < bosses.Count; i++)
			{
				addMonster(bosses[i].MonsterID, bosses[i].WorldID, 0);
			}

			// 월드 순으로 다시 세운다 — 월드보스가 다음 월드의 지역보다 뒤에 붙었다.
			_monsters.Sort(compareEntry);

			for (int i = 0; i < _monsters.Count; i++)
			{
				if (_worlds.Contains(_monsters[i].worldId) == false)
				{
					_worlds.Add(_monsters[i].worldId);
				}
			}

			_worlds.Sort();
		}

		private static void addGroups(int[] groupIds, List<Table_MonsterSpawn.Row> spawns, int worldId, int fieldId)
		{
			if (groupIds == null)
			{
				return;
			}

			for (int g = 0; g < groupIds.Length; g++)
			{
				for (int s = 0; s < spawns.Count; s++)
				{
					if (spawns[s].GroupID == groupIds[g])
					{
						addMonster(spawns[s].MonsterID, worldId, fieldId);
					}
				}
			}
		}

		private static void addMonster(int monsterId, int worldId, int fieldId)
		{
			if (monsterId <= 0 || _monsterIndex.ContainsKey(monsterId) == true || Table_Monster.Get(monsterId) == null)
			{
				return;
			}

			MonsterEntry entry = new MonsterEntry();
			entry.monsterId = monsterId;
			entry.worldId = worldId;
			entry.fieldId = fieldId;
			entry.order = _monsters.Count;
			_monsters.Add(entry);
			_monsterIndex.Add(monsterId, entry);
		}

		private static void buildEquipments()
		{
			List<Table_Equipment.Row> rows = new List<Table_Equipment.Row>(Table_Equipment.All().Values);
			rows.Sort(compareEquipment);
			for (int i = 0; i < rows.Count; i++)
			{
				_equipments.Add(rows[i].ID);
				_equipmentSet.Add(rows[i].ID);
				if (_tiers.Contains(rows[i].Tier) == false)
				{
					_tiers.Add(rows[i].Tier);
				}
			}
		}

		private static int compareSpawn(Table_MonsterSpawn.Row a, Table_MonsterSpawn.Row b)
		{
			return a.ID.CompareTo(b.ID);
		}

		private static int compareField(Table_Field.Row a, Table_Field.Row b)
		{
			int byWorld = a.WorldID.CompareTo(b.WorldID);
			if (byWorld != 0)
			{
				return byWorld;
			}

			int byOrder = a.Order.CompareTo(b.Order);
			return (byOrder != 0) ? byOrder : a.ID.CompareTo(b.ID);
		}

		private static int compareRoom(Table_FieldRoom.Row a, Table_FieldRoom.Row b)
		{
			return a.ID.CompareTo(b.ID);
		}

		private static int compareWorldBoss(Table_WorldBoss.Row a, Table_WorldBoss.Row b)
		{
			int byWorld = a.WorldID.CompareTo(b.WorldID);
			return (byWorld != 0) ? byWorld : a.Order.CompareTo(b.Order);
		}

		// 월드 → 지역 칸(넣은 순서) → 월드보스 줄.
		private static int compareEntry(MonsterEntry a, MonsterEntry b)
		{
			int byWorld = a.worldId.CompareTo(b.worldId);
			if (byWorld != 0)
			{
				return byWorld;
			}

			bool aBoss = a.fieldId == 0;
			bool bBoss = b.fieldId == 0;
			if (aBoss != bBoss)
			{
				return aBoss ? 1 : -1;
			}

			return a.order.CompareTo(b.order);
		}

		private static int compareEquipment(Table_Equipment.Row a, Table_Equipment.Row b)
		{
			int byTier = a.Tier.CompareTo(b.Tier);
			return (byTier != 0) ? byTier : a.ID.CompareTo(b.ID);
		}
	}
}
