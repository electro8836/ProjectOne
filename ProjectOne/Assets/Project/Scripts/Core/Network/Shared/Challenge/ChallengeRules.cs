using System;
using System.Collections.Generic;
using System.Globalization;
using EDT;

namespace ProjectOne.Shared
{
	// 증명의 전장 · 콜로세움 · 룬석 광산 규칙 — 단계 · 큰 보상 횟수 · 대상 구성 · 드랍 추첨. 클라 · 서버 공용 (도전콘텐츠 설계 2 · 3장).
	//
	// 드랍은 판 시드와 "같은 몬스터 안에서 몇 번째로 잡았는가"로 굴린다. 클라가 잡을 때마다 굴려 보여 준 것과
	// 서버가 클리어 정산에서 단계 데이터로 다시 굴린 것이 같다.
	public static class ChallengeRules
	{
		private const int StageIdUnit = 1000;
		private const int ChanceScale = 1000000;

		// 광석 등급 순서(일반 · 고급 · 희귀 · 영웅 · 전설)의 몬스터 ID 시작값 — ChallengeStage.OreCounts 의 순서와 같다.
		private const int FirstOreMonsterId = 40201;
		public const int OreGradeCount = 5;

		private static Dictionary<int, List<Table_ChallengeDrop.Row>> _drops;
		private static Dictionary<int, List<Table_MonsterSpawn.Row>> _spawnGroups;

		private static readonly List<Table_ChallengeDrop.Row> _emptyDrops = new List<Table_ChallengeDrop.Row>();
		private static readonly List<Table_MonsterSpawn.Row> _emptySpawns = new List<Table_MonsterSpawn.Row>();

		// ── 테이블 조회 ───────────────────────────────────────────────

		public static Table_ChallengeStage.Row GetStage(int challengeId, int stage)
		{
			return Table_ChallengeStage.Get(challengeId * StageIdUnit + stage);
		}

		public static int GetMaxStage(int challengeId)
		{
			int max = 0;
			while (GetStage(challengeId, max + 1) != null)
			{
				max++;
			}

			return max;
		}

		public static int GetOreMonsterId(int gradeIndex)
		{
			return FirstOreMonsterId + gradeIndex;
		}

		// 대상이 될 수 있는 드랍 행 — 콘텐츠 화면의 보상 목록이 쓴다.
		public static IReadOnlyList<Table_ChallengeDrop.Row> GetDrops(int monsterId)
		{
			ensureBuilt();

			List<Table_ChallengeDrop.Row> list;
			return (_drops.TryGetValue(monsterId, out list) == true) ? list : _emptyDrops;
		}

		// ── 단계 · 큰 보상 횟수 ───────────────────────────────────────

		public static ChallengeRecordDto GetRecord(ChallengeDto dto, int challengeId)
		{
			for (int i = 0; i < dto.records.Count; i++)
			{
				if (dto.records[i] != null && dto.records[i].challengeId == challengeId)
				{
					return dto.records[i];
				}
			}

			ChallengeRecordDto created = new ChallengeRecordDto();
			created.challengeId = challengeId;
			dto.records.Add(created);
			return created;
		}

		public static bool IsStageOpen(ChallengeRecordDto record, int stage)
		{
			return stage >= 1 && stage <= record.highestStage + 1 && GetStage(record.challengeId, stage) != null;
		}

		// 하루 큰 보상 횟수 — 히어로패스를 산 시즌에는 더 준다.
		public static int GetDailyCount(int challengeId, bool passPurchased)
		{
			Table_Challenge.Row row = Table_Challenge.Get(challengeId);
			if (row == null)
			{
				return 0;
			}

			return (passPurchased == true) ? row.DailyCount + row.PassBonusCount : row.DailyCount;
		}

		public static int GetRemaining(ChallengeRecordDto record, int today, bool passPurchased)
		{
			int daily = GetDailyCount(record.challengeId, passPurchased);
			return (record.day == today) ? Math.Max(0, daily - record.usedCount) : daily;
		}

		// 큰 보상 판인가 — 횟수가 남았고, 고른 단계가 깬 최고 단계이거나 새 단계다.
		public static bool IsBigRun(ChallengeRecordDto record, int stage, int today, bool passPurchased)
		{
			return stage >= record.highestStage && GetRemaining(record, today, passPurchased) > 0;
		}

		public static bool CanSweep(ChallengeRecordDto record, int today, bool passPurchased)
		{
			return record.highestStage > 0 && GetRemaining(record, today, passPurchased) > 0;
		}

		// 큰 보상 횟수를 1 쓴다.
		public static void UseCount(ChallengeRecordDto record, int day)
		{
			ensureDay(record, day);
			if (record.day == day)
			{
				record.usedCount++;
			}
		}

		// 클리어를 기록에 반영한다 — 큰 보상 판이면 횟수를 쓰고, 새 단계면 하나 돌려받는다.
		// 횟수는 입장한 날에 적용한다. 그 사이 새 날의 횟수를 이미 썼다면 지난 날 몫은 버린다.
		public static void ApplyClear(ChallengeRecordDto record, ChallengeRunDto run, int elapsedMs, out bool newRecord)
		{
			bool newStage = run.stage > record.highestStage;
			newRecord = false;

			if (run.isBig == true)
			{
				UseCount(record, run.day);
			}

			if (newStage == true)
			{
				ensureDay(record, run.day);
				if (record.day == run.day && record.usedCount > 0)
				{
					record.usedCount--;
				}

				record.highestStage = run.stage;
				record.bestTimeMs = elapsedMs;
				newRecord = true;
				return;
			}

			if (run.stage == record.highestStage && elapsedMs < record.bestTimeMs)
			{
				record.bestTimeMs = elapsedMs;
				newRecord = true;
			}
		}

		private static void ensureDay(ChallengeRecordDto record, int day)
		{
			if (record.day >= day)
			{
				return;
			}

			record.day = day;
			record.usedCount = 0;
		}

		// ── 대상 구성 ─────────────────────────────────────────────────

		// 그 단계에서 잡아야 하는 대상 전부를 나오는 순서로 담는다.
		public static void GetTargets(Table_Challenge.Row challenge, Table_ChallengeStage.Row stage, List<int> buffer)
		{
			buffer.Clear();

			if (challenge.Dungeon == EDT.Dungeon.ProvingGround)
			{
				for (int wave = 1; wave <= challenge.WaveCount; wave++)
				{
					AddWaveMonsters(challenge, stage, wave, buffer);
				}

				return;
			}

			if (challenge.Dungeon == EDT.Dungeon.Colosseum)
			{
				addGroup(stage.SpawnGroupID, buffer);
				return;
			}

			for (int i = 0; i < stage.OreCounts.Length; i++)
			{
				for (int n = 0; n < stage.OreCounts[i]; n++)
				{
					buffer.Add(GetOreMonsterId(i));
				}
			}
		}

		// 웨이브 하나의 몬스터를 buffer 뒤에 붙인다 — 수는 웨이브마다 같고, 나누어떨어지지 않는 몫은 앞 웨이브부터 1마리씩 더한다.
		public static void AddWaveMonsters(Table_Challenge.Row challenge, Table_ChallengeStage.Row stage, int wave, List<int> buffer)
		{
			Table_ChallengeWave.Row row = findWave(challenge.ID, wave);
			if (row == null || challenge.WaveCount <= 0)
			{
				return;
			}

			List<int> pattern = new List<int>();
			addGroup(row.SpawnGroupID, pattern);
			if (pattern.Count == 0)
			{
				return;
			}

			int count = stage.TargetCount / challenge.WaveCount;
			if (wave <= stage.TargetCount % challenge.WaveCount)
			{
				count++;
			}

			for (int i = 0; i < count; i++)
			{
				buffer.Add(pattern[i % pattern.Count]);
			}
		}

		private static Table_ChallengeWave.Row findWave(int challengeId, int wave)
		{
			Dictionary<int, Table_ChallengeWave.Row>.Enumerator e = Table_ChallengeWave.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_ChallengeWave.Row row = e.Current.Value;
				if (row.ChallengeID == challengeId && wave >= row.StartWave && wave <= row.EndWave)
				{
					return row;
				}
			}

			return null;
		}

		private static void addGroup(int groupId, List<int> buffer)
		{
			ensureBuilt();

			List<Table_MonsterSpawn.Row> rows;
			if (_spawnGroups.TryGetValue(groupId, out rows) == false)
			{
				rows = _emptySpawns;
			}

			for (int i = 0; i < rows.Count; i++)
			{
				for (int n = 0; n < rows[i].Count; n++)
				{
					buffer.Add(rows[i].MonsterID);
				}
			}
		}

		// ── 드랍 ──────────────────────────────────────────────────────

		// 대상 하나의 드랍을 굴려 buffer 에 합친다. order 는 같은 몬스터 안에서 몇 번째로 잡았는가(0 부터)다. 대박이면 true.
		public static bool RollDrops(Table_Challenge.Row challenge, Table_ChallengeStage.Row stage, long seed, bool isBig, int monsterId, int order, List<RolledReward> buffer)
		{
			DeterministicRandom rng = new DeterministicRandom(KillSeed.Derive(seed, order, monsterId));
			bool jackpot = challenge.JackpotChance > 0f && rng.Range(0, ChanceScale) < toPpm(challenge.JackpotChance);
			int permille = (jackpot == true) ? stage.RewardPermille * 2 : stage.RewardPermille;

			IReadOnlyList<Table_ChallengeDrop.Row> rows = GetDrops(monsterId);
			for (int i = 0; i < rows.Count; i++)
			{
				Table_ChallengeDrop.Row row = rows[i];
				float chance = (isBig == true) ? row.BigChance : row.NormalChance;
				if (chance <= 0f || (chance < 1f && rng.Range(0, ChanceScale) >= toPpm(chance)))
				{
					continue;
				}

				int min = (isBig == true) ? row.BigMin : row.NormalMin;
				int max = (isBig == true) ? row.BigMax : row.NormalMax;
				int count = (max > min) ? rng.Range(min, max + 1) : min;
				count = RoomMutationRules.ScaleCount(count, permille, rng);
				if (count > 0 && tryMakeReward(row, count, out RolledReward rolled) == true)
				{
					rolled.isJackpot = jackpot;
					Merge(buffer, rolled);
				}
			}

			return jackpot;
		}

		// 단계의 대상을 모두 잡은 것으로 치고 드랍 전부를 굴린다 — 서버의 클리어 정산과 소탕이 쓴다.
		public static void RollAll(Table_Challenge.Row challenge, Table_ChallengeStage.Row stage, long seed, bool isBig, List<RolledReward> buffer)
		{
			List<int> targets = new List<int>();
			GetTargets(challenge, stage, targets);

			Dictionary<int, int> orders = new Dictionary<int, int>();
			for (int i = 0; i < targets.Count; i++)
			{
				int order;
				orders.TryGetValue(targets[i], out order);
				orders[targets[i]] = order + 1;
				RollDrops(challenge, stage, seed, isBig, targets[i], order, buffer);
			}
		}

		// 소탕 몫만 남긴다 — 재화 · 아이템별 합계에 비율을 곱하고, 소수 몫은 그 확률로 1개를 더 준다.
		public static void ScaleForSweep(Table_Challenge.Row challenge, List<RolledReward> rewards, IRandomSource rng)
		{
			for (int i = rewards.Count - 1; i >= 0; i--)
			{
				RolledReward rolled = rewards[i];
				rolled.count = RoomMutationRules.ScaleCount(rolled.count, challenge.SweepPermille, rng);
				if (rolled.count <= 0)
				{
					rewards.RemoveAt(i);
					continue;
				}

				rewards[i] = rolled;
			}
		}

		// 같은 재화 · 아이템이면 수량을 더하고, 아니면 새로 넣는다.
		public static void Merge(List<RolledReward> buffer, RolledReward rolled)
		{
			for (int i = 0; i < buffer.Count; i++)
			{
				RolledReward current = buffer[i];
				if (current.type == rolled.type && current.itemId == rolled.itemId && current.currency == rolled.currency)
				{
					current.count += rolled.count;
					current.isJackpot |= rolled.isJackpot;
					buffer[i] = current;
					return;
				}
			}

			buffer.Add(rolled);
		}

		// 드랍 행의 대상 — 재화 이름이거나 아이템 ID 다.
		public static bool TryGetTarget(Table_ChallengeDrop.Row row, out EDT.Currency currency, out int itemId)
		{
			currency = EDT.Currency.None;
			itemId = 0;
			if (row.RewardType == RewardType.Currency)
			{
				return Enum.TryParse<EDT.Currency>(row.TargetID, false, out currency) == true && currency != EDT.Currency.None;
			}

			return int.TryParse(row.TargetID, NumberStyles.Integer, CultureInfo.InvariantCulture, out itemId) == true && Table_Item.Get(itemId) != null;
		}

		// ── 내부 ──────────────────────────────────────────────────────

		private static bool tryMakeReward(Table_ChallengeDrop.Row row, int count, out RolledReward rolled)
		{
			rolled = default(RolledReward);
			if (TryGetTarget(row, out EDT.Currency currency, out int itemId) == false)
			{
				return false;
			}

			rolled.type = row.RewardType;
			rolled.currency = currency;
			rolled.itemId = itemId;
			rolled.count = count;
			return true;
		}

		private static int toPpm(float chance)
		{
			return (int)Math.Round((double)chance * ChanceScale);
		}

		// 테이블 로드 후 처음 쓸 때 만든다. 행 순서는 ID 순이다 — 클라와 서버가 같은 순서로 굴려야 한다.
		private static void ensureBuilt()
		{
			if (_drops != null)
			{
				return;
			}

			Dictionary<int, List<Table_MonsterSpawn.Row>> spawnGroups = new Dictionary<int, List<Table_MonsterSpawn.Row>>();
			Dictionary<int, Table_MonsterSpawn.Row>.Enumerator se = Table_MonsterSpawn.All().GetEnumerator();
			while (se.MoveNext() == true)
			{
				Table_MonsterSpawn.Row row = se.Current.Value;
				List<Table_MonsterSpawn.Row> list;
				if (spawnGroups.TryGetValue(row.GroupID, out list) == false)
				{
					list = new List<Table_MonsterSpawn.Row>();
					spawnGroups.Add(row.GroupID, list);
				}

				list.Add(row);
			}

			_spawnGroups = spawnGroups;

			Dictionary<int, List<Table_ChallengeDrop.Row>> drops = new Dictionary<int, List<Table_ChallengeDrop.Row>>();
			Dictionary<int, Table_ChallengeDrop.Row>.Enumerator de = Table_ChallengeDrop.All().GetEnumerator();
			while (de.MoveNext() == true)
			{
				Table_ChallengeDrop.Row row = de.Current.Value;
				List<Table_ChallengeDrop.Row> list;
				if (drops.TryGetValue(row.MonsterID, out list) == false)
				{
					list = new List<Table_ChallengeDrop.Row>();
					drops.Add(row.MonsterID, list);
				}

				list.Add(row);
			}

			Dictionary<int, List<Table_ChallengeDrop.Row>>.Enumerator le = drops.GetEnumerator();
			while (le.MoveNext() == true)
			{
				le.Current.Value.Sort(compareDropById);
			}

			_drops = drops;
		}

		private static int compareDropById(Table_ChallengeDrop.Row a, Table_ChallengeDrop.Row b)
		{
			return a.ID.CompareTo(b.ID);
		}
	}
}
