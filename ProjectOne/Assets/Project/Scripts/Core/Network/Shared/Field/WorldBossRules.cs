using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 월드보스 규칙 (균열 설계 · 월드진행 설계 6장). 클라 표시와 서버 판정이 같은 규칙을 쓴다.
	//
	//   입장   : 무료 · 무제한. 그 월드의 마지막 층 보스를 처치하면 그 월드의 균열(월드보스)이 열린다.
	//   옵션   : 공통 옵션 + 그 월드 고유 옵션을 켜고 끈다. 켠 옵션의 보상 증가(‰)를 더해 옵션 보너스로 쓴다.
	//   큰 보상: 보스마다 하루 첫 처치 — 확정 · 대량 · 완제품 그룹. 그 뒤 처치는 반복 보상 그룹만.
	//   소환석 : 하루 첫 처치 보상을 이미 받았으면 1개를 써서 그 판을 하루 첫 처치 보상으로 받는다(처치했을 때만 차감).
	//   첫 처치: 그 월드의 월드보스를 처음 잡으면 첫 처치 보상과 다음 월드 개방.
	public static class WorldBossRules
	{
		// 옵션 보너스 단위 — ×1. 보너스는 RoomMutationRules.ScaleCount 로 수량에 곱하므로 그 기준값을 그대로 쓴다.
		public const int PermilleBase = RoomMutationRules.NoMultiplier;

		// 하루 첫 처치 보상을 한 번 더 받는 데 드는 소환석 수.
		public const int StoneCost = 1;

		// 제한 시간에 더해 주는 여유(초) — 로딩 · 결과 연출 · 통신 지연 몫.
		public const int SettleSlackSeconds = 30;

		// 통로를 지나는 시간 몫(초) — 통로에는 시간 제한이 없고 쓰러져 다시 시작하는 시간 · 손을 놓은 시간도 들어가므로 넉넉히 둔다(균열 설계 4.3).
		// 전투 결과 시간 검증은 보안 강화 때 다시 정한다(설계 9장).
		public const int CorridorAllowanceSeconds = 3600;

		// 처치 연쇄 — 이 수 이상이면 광란 (균열 설계 6.2 가안). 통로 한 판의 몬스터가 90 안팎이라 그 안에서 닿게 둔다.
		public const int FrenzyChain = 50;

		// 연쇄 구간별 통로 전리품 배율(퍼밀) — 구간 시작 연쇄 수와 짝이다 (설계 6.1 가안)
		private static readonly int[] _chainSteps = { 25, 50, 75 };
		private static readonly int[] _chainPermilles = { 1200, 1350, 1500 };

		// 한 판의 보물상자 수 (설계 3.2 가안 1 ~ 2)
		public const int MinChests = 1;
		public const int MaxChests = 2;

		// 통로 처치 칸 — 등급(일반 · 정예) × 연쇄 구간(구간 전 · 구간 1 ~ 3). 정산 요청의 kills 는 칸마다 처치 수다 (설계 7.1).
		// 칸 안 몇 번째 처치인지와 판 시드로 보상을 굴려, 클라이언트(처치할 때)와 서버(정산할 때)가 같은 결과를 얻는다.
		public const int KillGrades = 2;
		public static readonly int KillSlotCount = KillGrades * (_chainSteps.Length + 1);

		// 처치 칸 다음의 드랍 칸 — 보물상자(칸 안 순번 = 연 순서), 보스(순번 0).
		public static readonly int ChestSlot = KillSlotCount;
		public static readonly int BossSlot = KillSlotCount + 1;

		// 한 판 통로 처치 수 상한 — 서버 검증. 정예 출몰을 다 켠 통로보다 넉넉하게 둔다. 드랍 번호의 순번(10비트) 안이다.
		public const int MaxCorridorKills = 1000;

		// 판을 연 뒤 지난 시간 1초당 인정하는 통로 처치 수 — 필드 처치 검증과 같은 값.
		public const int MaxCorridorKillsPerSecond = 10;

		// 정산 요청의 주운 드랍 번호 수 상한 — 서버 검증.
		public const int MaxPickedDrops = 8192;

		// 드랍 번호 — 칸(4비트) · 칸 안 순번(10비트) · 그 굴림 안 보상 인덱스(8비트). 주운 드랍을 정산 요청에 이 번호로 싣는다.
		public static int GetDropCode(int slot, int index, int rewardIndex)
		{
			return (slot << 18) | (index << 8) | rewardIndex;
		}

		// 처치 보너스(경험치 · 골드) 상한(퍼밀) — 필드 처치 검증과 같은 값.
		public const int MaxKillBonusPermille = 1000;

		public static WorldBossDto GetBoss(FieldSessionDto dto, int bossId, bool create)
		{
			for (int i = 0; i < dto.worldBosses.Count; i++)
			{
				if (dto.worldBosses[i].bossId == bossId)
				{
					return dto.worldBosses[i];
				}
			}

			if (create == false)
			{
				return null;
			}

			WorldBossDto boss = new WorldBossDto();
			boss.bossId = bossId;
			dto.worldBosses.Add(boss);
			return boss;
		}

		// 오늘(today = ResetDay) 하루 첫 처치 보상이 남았는가.
		public static bool IsDailyRewardAvailable(FieldSessionDto dto, int bossId, int today)
		{
			WorldBossDto boss = GetBoss(dto, bossId, false);
			return boss == null || boss.freeDay != today;
		}

		// 도전할 수 있는가 — 그 월드를 완료했다.
		public static bool IsOpen(FieldSessionDto dto, Table_WorldBoss.Row boss)
		{
			return boss != null && FieldRoomRules.IsWorldCleared(dto, boss.WorldID);
		}

		// 처치한 판으로 옵션 기록을 갱신한다 — 옵션이 더 많거나, 같으면 더 빠르면 바꾼다. 바꿨으면 true.
		public static bool UpdateRecord(WorldBossDto record, int[] options, long elapsedMs)
		{
			int count = (options != null) ? options.Length : 0;
			long ms = (elapsedMs > 0) ? elapsedMs : 1;
			bool better = record.recordMs <= 0 || count > record.recordOptions || (count == record.recordOptions && ms < record.recordMs);
			if (better == true)
			{
				record.recordOptions = count;
				record.recordMs = ms;
			}

			return better;
		}

		// 그 보스의 균열에서 켤 수 있는 옵션인가 — 공통(WorldID 0) 또는 그 월드 고유이고, 효과가 구현된 옵션.
		// 공통 옵션은 몬스터 스탯 변이(GetStatEffect) 또는 통로 정예 무리 배수(GetEliteEffect, 정예 출몰)가 효과다. 월드 고유 옵션은 그 월드 보스의 패턴 강화라 보스 기믹이 처리한다
		// (고유 옵션 행을 추가하면 그 보스 기믹도 같이 만든다). 효과 없이 보상 가산만 받는 옵션은 막는다.
		public static bool IsOptionAllowed(Table_WorldBoss.Row boss, Table_RiftOption.Row option)
		{
			if (boss == null || option == null)
			{
				return false;
			}

			if (option.WorldID > 0)
			{
				return option.WorldID == boss.WorldID;
			}

			return GetStatEffect(option) != null || GetEliteEffect(option) != null;
		}

		// 그 옵션을 켰는가.
		public static bool HasOption(int[] options, int optionId)
		{
			if (options == null)
			{
				return false;
			}

			for (int i = 0; i < options.Length; i++)
			{
				if (options[i] == optionId)
				{
					return true;
				}
			}

			return false;
		}

		// 옵션이 아레나 몬스터에 거는 스탯 변이(방 변이 MonsterStat 행). 없으면 null.
		public static Table_RoomMutation.Row GetStatEffect(Table_RiftOption.Row option)
		{
			Table_RoomMutation.Row effect = (option != null && option.MutationID > 0) ? Table_RoomMutation.Get(option.MutationID) : null;
			return (effect != null && effect.EffectType == RoomMutationEffect.MonsterStat) ? effect : null;
		}

		// 옵션이 통로 정예 무리를 늘리는 방 변이(EliteRate 행)면 그 행. 없으면 null.
		public static Table_RoomMutation.Row GetEliteEffect(Table_RiftOption.Row option)
		{
			Table_RoomMutation.Row effect = (option != null && option.MutationID > 0) ? Table_RoomMutation.Get(option.MutationID) : null;
			return (effect != null && effect.EffectType == RoomMutationEffect.EliteRate) ? effect : null;
		}

		// 통로 정예 무리 배수 — 정예 출몰(설계 5.1)을 켰으면 그 값, 아니면 1.
		public static int GetEliteMultiplier(int[] options)
		{
			int multiplier = 1;
			if (options == null)
			{
				return multiplier;
			}

			for (int i = 0; i < options.Length; i++)
			{
				Table_RoomMutation.Row effect = GetEliteEffect(Table_RiftOption.Get(options[i]));
				if (effect != null)
				{
					multiplier *= System.Math.Max((int)effect.Value, 1);
				}
			}

			return multiplier;
		}

		// 정산이 처치로 인정하는 한도(초) — 보스 제한 시간에 통로를 지나는 시간을 더한다. 통로는 시간 제한이 없다.
		public static int GetSettleTimeLimit(Table_WorldBoss.Row boss, int[] options)
		{
			int limit = GetTimeLimit(boss, options);
			return (limit > 0) ? limit + CorridorAllowanceSeconds : 0;
		}

		// 연쇄 수가 속한 구간 — 0 은 첫 구간 전(배율 없음).
		public static int GetChainStep(int chain)
		{
			int step = 0;
			for (int i = 0; i < _chainSteps.Length; i++)
			{
				if (chain >= _chainSteps[i])
				{
					step = i + 1;
				}
			}

			return step;
		}

		// 구간의 통로 전리품 배율(퍼밀)
		public static int GetStepPermille(int step)
		{
			return (step > 0) ? _chainPermilles[step - 1] : PermilleBase;
		}

		// 처치한 몬스터의 등급 — 정예면 1, 그 밖은 0.
		public static int GetKillGrade(int monsterId)
		{
			Table_Monster.Row monster = Table_Monster.Get(monsterId);
			return (monster != null && monster.MonsterType == MonsterType.Elite) ? 1 : 0;
		}

		// 등급 · 연쇄 구간의 처치 칸 번호
		public static int GetKillSlot(int grade, int step)
		{
			return grade * (_chainSteps.Length + 1) + step;
		}

		// 처치 칸의 보상 그룹 — 등급(일반 · 정예) 그룹
		public static int GetKillRewardGroup(Table_WorldBoss.Row boss, int slot)
		{
			if (boss == null)
			{
				return 0;
			}

			return (slot / (_chainSteps.Length + 1) == 1) ? boss.EliteKillRewardGroupID : boss.NormalKillRewardGroupID;
		}

		// 처치 칸의 수량 배율(퍼밀) — 연쇄 구간 배율 × 옵션 보너스
		public static int GetKillCountPermille(int slot, int bonusPermille)
		{
			return GetStepPermille(slot % (_chainSteps.Length + 1)) * bonusPermille / PermilleBase;
		}

		// 처치 칸의 index 번째 처치 난수 — 판 시드 · 칸 · 칸 안 순번에서 만든다. 처치 순서가 달라도 칸별 수만 같으면 같은 결과다.
		public static DeterministicRandom GetKillRandom(long seed, int slot, int index)
		{
			return new DeterministicRandom(KillSeed.Derive(seed, index, slot));
		}

		// 처치 칸의 index 번째 처치 보상 — 서버 정산이 쓴다. 클라이언트도 이것을 불러 RewardGranter.FromRolled 로 바꿔 떨어뜨린다(RiftLoot).
		public static void RollKill(Table_WorldBoss.Row boss, long seed, int slot, int index, int goldBonusPermille, int bonusPermille, List<RolledReward> buffer)
		{
			if (boss == null || buffer == null)
			{
				return;
			}

			RewardRoller.Roll(GetKillRewardGroup(boss, slot), goldBonusPermille, GetKillCountPermille(slot, bonusPermille), GetKillRandom(seed, slot, index), buffer, null);
		}

		// 처치 칸의 처치 1건 경험치 — 등급 경험치에 경험치 보너스를 건다.
		public static int GetKillExp(Table_WorldBoss.Row boss, int slot, int expBonusPermille)
		{
			if (boss == null)
			{
				return 0;
			}

			int baseExp = (slot / (_chainSteps.Length + 1) == 1) ? boss.EliteKillExp : boss.NormalKillExp;
			return (baseExp > 0) ? Permille.Apply(baseExp, expBonusPermille) : 0;
		}

		// 칸별 처치 수 검사 — 칸 수 · 상한 · 판을 연 뒤 지난 시간(elapsedMs)의 처치 속도, 그리고 연쇄 구간은 그 구간까지 이어 온 처치가 있어야 한다.
		// 구간 s 이상의 처치가 n 건이면 그 앞에 구간 시작 연쇄 수만큼의 처치가 있었다. 비어 있으면 통과(통로를 지나지 않은 판).
		public static bool AreKillsValid(int[] kills, long elapsedMs)
		{
			if (kills == null || kills.Length == 0)
			{
				return true;
			}

			if (kills.Length != KillSlotCount)
			{
				return false;
			}

			int total = 0;
			for (int i = 0; i < kills.Length; i++)
			{
				if (kills[i] < 0)
				{
					return false;
				}

				total += kills[i];
			}

			if (total > MaxCorridorKills || total > (elapsedMs / 1000 + 1) * MaxCorridorKillsPerSecond)
			{
				return false;
			}

			int steps = _chainSteps.Length + 1;
			for (int s = 1; s < steps; s++)
			{
				int atOrAbove = 0;
				for (int grade = 0; grade < KillGrades; grade++)
				{
					for (int t = s; t < steps; t++)
					{
						atOrAbove += kills[GetKillSlot(grade, t)];
					}
				}

				if (atOrAbove > 0 && atOrAbove + _chainSteps[s - 1] > total)
				{
					return false;
				}
			}

			return true;
		}

		// 판 시드로 정하는 보물상자 수 — 서버가 판을 열 때 정해 판에 적는다.
		public static int GetChestCount(long seed)
		{
			ulong span = (ulong)(MaxChests - MinChests + 1);
			return MinChests + (int)((ulong)seed % span);
		}

		// index 번째로 연 보물상자 보상 — 상자 그룹을 수량에 옵션 보너스를 걸어 굴린다 (설계 7.1).
		public static void RollChest(Table_WorldBoss.Row boss, long seed, int index, int bonusPermille, List<RolledReward> buffer)
		{
			if (boss == null || buffer == null)
			{
				return;
			}

			RewardRoller.Roll(boss.ChestRewardGroupID, 0, bonusPermille, GetKillRandom(seed, ChestSlot, index), buffer, null);
		}

		// 보스 처치 보상 — 판 시드의 보스 칸 난수로 굴린다. 처치 판정(WorldBossKill)이 정한 하루 첫 처치 · 첫 처치를 쓴다.
		public static void RollBoss(Table_WorldBoss.Row boss, long seed, bool daily, int bonusPermille, bool firstKill, List<RolledReward> buffer)
		{
			RollRewards(boss, daily, bonusPermille, firstKill, GetKillRandom(seed, BossSlot, 0), buffer);
		}

		// 옵션 목록 검사 — 모두 그 보스에서 켤 수 있고 겹치지 않는다. 비어 있으면 통과.
		public static bool AreOptionsValid(Table_WorldBoss.Row boss, int[] options)
		{
			if (options == null)
			{
				return true;
			}

			for (int i = 0; i < options.Length; i++)
			{
				if (IsOptionAllowed(boss, Table_RiftOption.Get(options[i])) == false)
				{
					return false;
				}

				for (int j = 0; j < i; j++)
				{
					if (options[j] == options[i])
					{
						return false;
					}
				}
			}

			return true;
		}

		// 옵션 보너스(‰) — 1000 + 켠 옵션의 보상 증가 합.
		public static int GetBonusPermille(int[] options)
		{
			int permille = PermilleBase;
			if (options == null)
			{
				return permille;
			}

			for (int i = 0; i < options.Length; i++)
			{
				Table_RiftOption.Row row = Table_RiftOption.Get(options[i]);
				if (row != null)
				{
					permille += row.RewardPermille;
				}
			}

			return permille;
		}

		// 제한 시간(초) — 보스 기본 + 켠 옵션의 시간 연장. 0 이면 제한 없음.
		public static int GetTimeLimit(Table_WorldBoss.Row boss, int[] options)
		{
			if (boss == null || boss.TimeLimit <= 0)
			{
				return 0;
			}

			int seconds = boss.TimeLimit;
			if (options != null)
			{
				for (int i = 0; i < options.Length; i++)
				{
					Table_RiftOption.Row row = Table_RiftOption.Get(options[i]);
					if (row != null)
					{
						seconds += row.TimeBonus;
					}
				}
			}

			return seconds;
		}

		// 처치로 인정하는가 — 승리했고, 경과 시간이 제한 시간(+여유) 이하다. 빨리 잡은 판은 막지 않는다.
		public static bool IsSuccess(int timeLimitSeconds, bool victory, long elapsedMs)
		{
			if (victory == false)
			{
				return false;
			}

			return timeLimitSeconds <= 0 || elapsedMs <= (timeLimitSeconds + SettleSlackSeconds) * 1000L;
		}

		// 한 판의 보상을 굴려 buffer 에 누적한다.
		//   daily  : 하루 첫 처치 보상 — 확정 그룹 수량 × 보너스, 대량 · 완제품 그룹은 보너스만큼 굴린다(×1.5 = 1번 + 50% 로 1번 더).
		//   아니면 : 반복 보상 그룹 수량 × 보너스.
		// 장비는 인스턴스라 수량을 곱하지 않는다(확정 · 반복 그룹에 장비를 넣지 않는다).
		public static void RollRewards(Table_WorldBoss.Row boss, bool daily, int bonusPermille, bool firstKill, IRandomSource rng, List<RolledReward> buffer)
		{
			if (boss == null || buffer == null)
			{
				return;
			}

			int start = buffer.Count;
			RewardRoller.Roll((daily == true) ? boss.FixedRewardGroupID : boss.RepeatRewardGroupID, 0, rng, buffer, null);
			for (int i = start; i < buffer.Count; i++)
			{
				RolledReward rolled = buffer[i];
				if (rolled.isEquipment == false)
				{
					rolled.count = RoomMutationRules.ScaleCount(rolled.count, bonusPermille, rng);
					buffer[i] = rolled;
				}
			}

			if (daily == true)
			{
				int rolls = RoomMutationRules.ScaleCount(1, bonusPermille, rng);
				for (int i = 0; i < rolls; i++)
				{
					RewardRoller.Roll(boss.BulkRewardGroupID, 0, rng, buffer, null);
					RewardRoller.Roll(boss.ProductRewardGroupID, 0, rng, buffer, null);
				}
			}

			if (firstKill == true)
			{
				RewardRoller.Roll(boss.FirstKillRewardGroupID, 0, rng, buffer, null);
			}
		}

		// 첫 처치 — 다음 월드를 연다. 새로 열린 방을 changed 에 담는다.
		public static void OpenNextWorld(FieldSessionDto dto, int worldId, List<FieldRoomDto> changed)
		{
			if (Table_World.Get(worldId + 1) == null)
			{
				return;
			}

			FieldRoomDto opened = FieldRoomRules.OpenWorld(dto, worldId + 1);
			if (opened != null && changed != null)
			{
				changed.Add(opened);
			}
		}
	}
}
