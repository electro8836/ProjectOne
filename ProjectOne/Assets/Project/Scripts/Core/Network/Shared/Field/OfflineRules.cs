using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 오프라인 보상 계산 결과 — 클라 미리보기와 서버 지급이 같은 값을 쓴다.
	public struct OfflineReward
	{
		public int seconds;			// 계산에 쓴 오프라인 시간(초)
		public int roomId;			// 마지막 사냥터
		public int kills;			// 오프라인 처치 수
		public int exp;
		public int gold;
		public int boundCount;		// 바인딩 보상을 굴릴 횟수
		public int gaugeAfter;		// 지급 뒤 그 방에 남는 게이지
	}

	// 오프라인 보상 규칙 (오프라인보상 설계 2장). 클라·서버 공용.
	//
	// 마지막 사냥터에서 앱을 끈 시간만큼 사냥한 것으로 친다. 처치 속도는 방 데이터(OfflineKillsPerHour) 고정값이고,
	// 경험치 · 골드는 한 마리 기대값 × 처치 수, 바인딩 보상은 그 방 게이지가 찬 횟수다.
	// 시간은 서버 시각으로만 잰다. 실수 오차가 끼지 않게 정수로만 계산한다.
	public static class OfflineRules
	{
		// 이보다 짧은 오프라인은 0 으로 친다.
		public const int MinSeconds = 10 * 60;

		// 받지 않은 시간과 합쳐 이 값을 넘지 않는다.
		public const int MaxSeconds = 8 * 60 * 60;

		// 한 번에 굴리는 바인딩 보상 상한 — 데이터 실수로 서버 실행 시간이 늘지 않게 막는다.
		public const int MaxBoundRolls = 200;

		private const int SecondsPerHour = 3600;

		// Reward.Chance(0 ~ 1)를 정수로 다루는 분모 — RewardRoller 와 같은 백만분율.
		private const long ChanceScale = 1000000;

		// 로그인 — 마지막 접속 시각부터 지금까지를 받지 않은 시간에 더하고, 지금을 마지막 접속 시각으로 적는다.
		// 처음(마지막 접속 시각 0)이면 시각만 적는다.
		public static void Accrue(FieldSessionDto field, long nowMs)
		{
			if (field.lastSeenUnixMs > 0 && nowMs > field.lastSeenUnixMs)
			{
				long elapsed = (nowMs - field.lastSeenUnixMs) / 1000;
				if (elapsed >= MinSeconds)
				{
					long sum = field.offlineSeconds + elapsed;
					field.offlineSeconds = (int)(sum > MaxSeconds ? MaxSeconds : sum);
				}
			}

			Touch(field, nowMs);
		}

		// 접속 중임을 적는다 — 필드 정산 · 세션 교체 · 로그인. 적었으면 true(USER_FIELD 를 저장해야 한다).
		public static bool Touch(FieldSessionDto field, long nowMs)
		{
			if (nowMs <= field.lastSeenUnixMs)
			{
				return false;
			}

			field.lastSeenUnixMs = nowMs;
			return true;
		}

		// 받지 않은 시간으로 보상을 계산한다. 받을 것이 없으면(시간 0 · 사냥터 없음 · 처치 0) false.
		public static bool TryCalc(FieldSessionDto field, out OfflineReward reward)
		{
			reward = new OfflineReward();
			if (field == null || field.offlineSeconds <= 0)
			{
				return false;
			}

			Table_FieldRoom.Row room = Table_FieldRoom.Get(FieldRoomRules.GetHuntRoomId(field));
			if (room == null || room.OfflineKillsPerHour <= 0 || FieldRoomRules.GetState(field, room.ID) != FieldRoomState.Cleared)
			{
				return false;
			}

			int seconds = field.offlineSeconds > MaxSeconds ? MaxSeconds : field.offlineSeconds;
			long kills = (long)room.OfflineKillsPerHour * seconds / SecondsPerHour;
			if (kills <= 0)
			{
				return false;
			}

			reward.seconds = seconds;
			reward.roomId = room.ID;
			reward.kills = (int)kills;

			calcExpGold(room, kills, out reward.exp, out reward.gold);
			CalcBound(field, room, kills, out reward.boundCount, out reward.gaugeAfter);
			return true;
		}

		// 한 마리 기대값 — 방 일반 스폰 행을 사냥과 같은 가중치(max(Count, 1))로 평균한다. 레벨은 방 MonsterLevel.
		// 골드는 사냥 드랍과 같은 두 보상 그룹(몬스터 고유 + 스폰 지역)의 골드 행만 모은다.
		private static void calcExpGold(Table_FieldRoom.Row room, long kills, out int exp, out int gold)
		{
			long weightSum = 0;
			long expSum = 0;
			long goldSum = 0;	// 가중 × 확률(ppm) × (MinCount + MaxCount) — 마지막에 ChanceScale × 2 로 나눈다

			int[] groups = room.NormalSpawnGroupIDs;
			Dictionary<int, Table_MonsterSpawn.Row>.Enumerator e = Table_MonsterSpawn.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_MonsterSpawn.Row spawn = e.Current.Value;
				if (spawn.MonsterID <= 0 || groups == null || System.Array.IndexOf(groups, spawn.GroupID) < 0)
				{
					continue;
				}

				int weight = spawn.Count > 1 ? spawn.Count : 1;
				weightSum += weight;
				expSum += (long)weight * MonsterExp.GetBase(spawn.MonsterID, room.MonsterLevel);

				Table_Monster.Row monster = Table_Monster.Get(spawn.MonsterID);
				long goldScaled = (monster != null ? goldScaledOf(monster.RewardGroupID) : 0) + goldScaledOf(spawn.RewardGroupID);
				goldSum += weight * goldScaled;
			}

			if (weightSum <= 0)
			{
				exp = 0;
				gold = 0;
				return;
			}

			exp = toInt(kills * expSum / weightSum);
			gold = toInt(kills * goldSum / (weightSum * ChanceScale * 2));
		}

		// 보상 그룹 하나의 골드 기대값 × ChanceScale × 2 (확률 ppm × (MinCount + MaxCount)).
		private static long goldScaledOf(int groupId)
		{
			if (groupId <= 0)
			{
				return 0;
			}

			long sum = 0;
			IReadOnlyList<RewardTable.RewardEntry> entries = RewardTable.GetGroup(groupId);
			for (int i = 0; i < entries.Count; i++)
			{
				RewardTable.RewardEntry entry = entries[i];
				if (entry.isValid == false || entry.row.RewardType != RewardType.Currency || entry.currency != EDT.Currency.Gold)
				{
					continue;
				}

				float chance = entry.row.Chance;
				if (chance <= 0f)
				{
					continue;
				}

				long ppm = chance >= 1f ? ChanceScale : (long)System.Math.Round((double)chance * ChanceScale);
				sum += ppm * ((long)entry.row.MinCount + entry.row.MaxCount);
			}

			return sum;
		}

		// 처치 수만큼 그 방 게이지를 채워 찬 횟수를 센다. 남은 게이지는 그 방에 남긴다.
		// 클라는 수령 응답의 처치 수로 자기 게이지(미정산 처치 포함)에 같은 계산을 한다.
		public static void CalcBound(FieldSessionDto field, Table_FieldRoom.Row room, long kills, out int count, out int gaugeAfter)
		{
			int current = FieldRoomRules.GetGauge(field, room.ID);
			if (room.BoundRewardGroupID <= 0 || room.GaugeMax <= 0 || room.NormalGauge <= 0)
			{
				count = 0;
				gaugeAfter = current;
				return;
			}

			long gauge = current + kills * room.NormalGauge;
			long full = gauge / room.GaugeMax;
			if (full > MaxBoundRolls)
			{
				count = MaxBoundRolls;
				gaugeAfter = 0;
				return;
			}

			count = (int)full;
			gaugeAfter = (int)(gauge - full * room.GaugeMax);
		}

		private static int toInt(long value)
		{
			if (value > int.MaxValue)
			{
				return int.MaxValue;
			}

			return value < 0 ? 0 : (int)value;
		}
	}
}
