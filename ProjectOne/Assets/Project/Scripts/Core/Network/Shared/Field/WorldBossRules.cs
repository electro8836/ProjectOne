using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 월드보스 규칙 (월드진행 설계 6장). 클라 표시와 서버 판정이 같은 규칙을 쓴다.
	//
	//   입장   : 보스마다 하루 1회 무료(소환석 1개 몫), 그 뒤로는 배수만큼 소환석. 재소환도 같다.
	//   개방   : 그 월드의 마지막 층 보스를 처치하면 월드보스가 열린다.
	//   정산   : 확정 그룹은 수량 × 배수, 확률 그룹(대량 · 완제품)은 배수만큼 굴린다. 첫 처치 보상은 배수와 무관하게 한 번.
	//   첫 처치: 그 월드의 월드보스 중 아무나 처음 잡으면 다음 월드가 열린다.
	public static class WorldBossRules
	{
		// 무료 입장 1회가 대신하는 소환석 수 (6.2).
		public const int FreeStoneValue = 1;

		// 서버가 처치로 인정하는 최소 경과 시간(초) — 입장 직후 정산을 막는다.
		public const int MinClearSeconds = 30;

		// 제한 시간에 더해 주는 여유(초) — 로딩 · 결과 연출 · 통신 지연 몫.
		public const int SettleSlackSeconds = 30;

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

		// 오늘(today = ResetDay) 무료 입장이 남았는가.
		public static bool IsFreeAvailable(FieldSessionDto dto, int bossId, int today)
		{
			WorldBossDto boss = GetBoss(dto, bossId, false);
			return boss == null || boss.freeDay != today;
		}

		// 그 배수로 들어갈 때 드는 소환석 수 — 무료 입장이 남았으면 1개를 뺀다.
		public static int GetStoneCost(Table_WorldBossMultiplier.Row multiplier, bool free)
		{
			if (multiplier == null)
			{
				return 0;
			}

			int cost = multiplier.StoneCost - ((free == true) ? FreeStoneValue : 0);
			return (cost > 0) ? cost : 0;
		}

		// 도전할 수 있는가 — 그 월드를 완료했다.
		public static bool IsOpen(FieldSessionDto dto, Table_WorldBoss.Row boss)
		{
			return boss != null && FieldRoomRules.IsWorldCleared(dto, boss.WorldID);
		}

		// 처치로 인정하는가 — 승리했고, 경과 시간이 최소 시간 이상 · 제한 시간(+여유) 이하다.
		public static bool IsSuccess(Table_WorldBossMultiplier.Row multiplier, bool victory, long elapsedMs)
		{
			if (victory == false || multiplier == null)
			{
				return false;
			}

			if (elapsedMs < MinClearSeconds * 1000L)
			{
				return false;
			}

			return multiplier.TimeLimit <= 0 || elapsedMs <= (multiplier.TimeLimit + SettleSlackSeconds) * 1000L;
		}

		// 한 판의 보상을 굴려 buffer 에 누적한다.
		// 확정 그룹은 한 번 굴려 수량에 배수를 곱한다 — 장비는 인스턴스라 곱하지 않는다(확정 그룹에 장비를 넣지 않는다).
		public static void RollRewards(Table_WorldBoss.Row boss, int multiplier, bool firstKill, IRandomSource rng, List<RolledReward> buffer)
		{
			if (boss == null || buffer == null)
			{
				return;
			}

			int start = buffer.Count;
			RewardRoller.Roll(boss.FixedRewardGroupID, 0, rng, buffer, null);
			for (int i = start; i < buffer.Count; i++)
			{
				RolledReward rolled = buffer[i];
				if (rolled.isEquipment == false)
				{
					rolled.count *= multiplier;
					buffer[i] = rolled;
				}
			}

			for (int i = 0; i < multiplier; i++)
			{
				RewardRoller.Roll(boss.BulkRewardGroupID, 0, rng, buffer, null);
				RewardRoller.Roll(boss.ProductRewardGroupID, 0, rng, buffer, null);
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
