using System.Collections.Generic;

namespace ProjectOne.Shared
{
	// 처치 목록 ↔ 전송용 묶음(FieldKillBatchDto) 변환. 클라·서버 공용.
	//
	// 처치 내용은 대부분 같은 값의 반복이라(같은 방·같은 몬스터) 서로 다른 조합만 groups 에 한 번씩 적고
	// 처치마다는 그 번호와 획득 비트만 남긴다.
	public static class FieldKillBatch
	{
		// 한 번에 정산하는 최대 처치 수 — 펑션 실행 시간 제한(10초)에 걸리지 않게 나눈다.
		public const int MaxPerSettle = 10000;

		// kills 는 killIndex 가 연속이어야 한다. 비어 있으면 빈 묶음.
		public static FieldKillBatchDto Pack(List<FieldKillDto> kills)
		{
			FieldKillBatchDto batch = new FieldKillBatchDto();
			List<FieldKillGroupDto> groups = new List<FieldKillGroupDto>();
			List<FieldKillBoxDto> boxes = new List<FieldKillBoxDto>();
			batch.startIndex = (kills.Count > 0) ? kills[0].killIndex : 0;
			batch.groupIndexes = new int[kills.Count];
			batch.pickedMasks = new long[kills.Count];

			for (int i = 0; i < kills.Count; i++)
			{
				FieldKillDto kill = kills[i];
				int group = findGroup(groups, kill);
				if (group < 0)
				{
					group = groups.Count;
					groups.Add(toGroup(kill));
				}

				batch.groupIndexes[i] = group;
				batch.pickedMasks[i] = kill.pickedMask;

				if (kill.boxCount > 0)
				{
					FieldKillBoxDto box = new FieldKillBoxDto();
					box.killIndex = kill.killIndex;
					box.count = kill.boxCount;
					box.day = kill.boxDay;
					boxes.Add(box);
				}
			}

			batch.groups = groups.ToArray();
			batch.boxes = boxes.ToArray();
			return batch;
		}

		// 처치 목록으로 푼다. 비어 있으면 빈 목록, 번호가 맞지 않으면(조작·손상) null.
		public static List<FieldKillDto> Unpack(FieldKillBatchDto batch)
		{
			List<FieldKillDto> kills = new List<FieldKillDto>();
			if (batch == null || batch.groupIndexes == null || batch.groupIndexes.Length == 0)
			{
				return kills;
			}

			if (batch.groups == null || batch.pickedMasks == null || batch.pickedMasks.Length != batch.groupIndexes.Length || batch.startIndex < 0)
			{
				return null;
			}

			for (int i = 0; i < batch.groupIndexes.Length; i++)
			{
				int index = batch.groupIndexes[i];
				if (index < 0 || index >= batch.groups.Length || batch.groups[index] == null)
				{
					return null;
				}

				FieldKillGroupDto group = batch.groups[index];
				FieldKillDto kill = new FieldKillDto();
				kill.killIndex = batch.startIndex + i;
				kill.monsterId = group.monsterId;
				kill.level = group.level;
				kill.spawnRewardGroupId = group.spawnRewardGroupId;
				kill.expBonusPermille = group.expBonusPermille;
				kill.goldBonusPermille = group.goldBonusPermille;
				kill.roomId = group.roomId;
				kill.lootPermille = group.lootPermille;
				kill.pickedMask = batch.pickedMasks[i];
				kills.Add(kill);
			}

			if (batch.boxes == null)
			{
				return kills;
			}

			for (int i = 0; i < batch.boxes.Length; i++)
			{
				FieldKillBoxDto box = batch.boxes[i];
				int offset = (box != null) ? box.killIndex - batch.startIndex : -1;
				if (offset < 0 || offset >= kills.Count || box.count < 0)
				{
					return null;
				}

				kills[offset].boxCount = box.count;
				kills[offset].boxDay = box.day;
			}

			return kills;
		}

		private static int findGroup(List<FieldKillGroupDto> groups, FieldKillDto kill)
		{
			// 최근 조합이 다시 나올 때가 많아 뒤에서부터 찾는다.
			for (int i = groups.Count - 1; i >= 0; i--)
			{
				FieldKillGroupDto group = groups[i];
				if (group.monsterId == kill.monsterId && group.level == kill.level && group.roomId == kill.roomId
					&& group.spawnRewardGroupId == kill.spawnRewardGroupId && group.lootPermille == kill.lootPermille
					&& group.expBonusPermille == kill.expBonusPermille && group.goldBonusPermille == kill.goldBonusPermille)
				{
					return i;
				}
			}

			return -1;
		}

		private static FieldKillGroupDto toGroup(FieldKillDto kill)
		{
			FieldKillGroupDto group = new FieldKillGroupDto();
			group.monsterId = kill.monsterId;
			group.level = kill.level;
			group.spawnRewardGroupId = kill.spawnRewardGroupId;
			group.expBonusPermille = kill.expBonusPermille;
			group.goldBonusPermille = kill.goldBonusPermille;
			group.roomId = kill.roomId;
			group.lootPermille = kill.lootPermille;
			return group;
		}
	}
}
