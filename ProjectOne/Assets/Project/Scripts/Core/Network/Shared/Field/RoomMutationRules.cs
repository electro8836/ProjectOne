using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 그날의 방 변이 하나 — 방 · 위험도 · 효과(RoomMutation ID).
	public sealed class RoomMutation
	{
		public int roomId;
		public int risk;
		public readonly List<int> effects = new List<int>(3);
	}

	// 방 변이 (월드진행 설계 4.7). 클라·서버 공용.
	//
	//   선정 : 갱신일(ResetDay) · 지역 ID 로 만든 시드 하나로 정한다. 저장하지 않으므로 모든 유저 · 클라 · 서버가 같은 결과를 본다.
	//          지역마다 방 수(#RoomMutationCount) → 방(일반 · 곁가지) → 위험도(#RoomMutationRisk) → 효과(겹치지 않게 위험도의 효과 수만큼).
	//   적용 : 그 유저가 클리어한 방에만 건다. 바인딩 보상 수량에만 배율을 건다(게이지 · 일반 드랍은 그대로).
	public static class RoomMutationRules
	{
		// 배율 없음(퍼밀)
		public const int NoMultiplier = 1000;

		private static readonly List<RoomMutation> _empty = new List<RoomMutation>();

		// 계산한 갱신일과 지역별 결과 — 하루가 넘어가면 통째로 버린다.
		private static int _cachedDay = int.MinValue;
		private static readonly Dictionary<int, List<RoomMutation>> _byField = new Dictionary<int, List<RoomMutation>>();

		// 정렬한 행 ID — 테이블 순서와 무관하게 같은 시드면 같은 결과가 나오게 한다.
		private static List<int> _effectIds;
		private static List<int> _riskIds;
		private static List<int> _countIds;

		private static readonly List<int> _weightBuffer = new List<int>(8);
		private static readonly List<int> _pickBuffer = new List<int>(16);

		// ── 선정 ──────────────────────────────────────────────────────

		// 그날 그 지역의 변이 방 목록. 없으면 빈 목록.
		public static IReadOnlyList<RoomMutation> GetFloor(int resetDay, int fieldId)
		{
			if (resetDay != _cachedDay)
			{
				_byField.Clear();
				_cachedDay = resetDay;
			}

			List<RoomMutation> list;
			if (_byField.TryGetValue(fieldId, out list) == false)
			{
				list = build(resetDay, fieldId);
				_byField[fieldId] = list;
			}

			return list;
		}

		// 그날 그 방의 변이. 변이 방이 아니면 null.
		public static RoomMutation Get(int resetDay, Table_FieldRoom.Row room)
		{
			if (room == null)
			{
				return null;
			}

			IReadOnlyList<RoomMutation> list = GetFloor(resetDay, room.FieldID);
			for (int i = 0; i < list.Count; i++)
			{
				if (list[i].roomId == room.ID)
				{
					return list[i];
				}
			}

			return null;
		}

		// 효과가 실제로 걸리는 변이 — 그 유저가 클리어한 방일 때만. 아니면 null.
		public static RoomMutation GetActive(FieldSessionDto dto, int resetDay, Table_FieldRoom.Row room)
		{
			if (dto == null || room == null || FieldRoomRules.GetState(dto, room.ID) != FieldRoomState.Cleared)
			{
				return null;
			}

			return Get(resetDay, room);
		}

		// 바인딩 보상 수량 배율(퍼밀). 변이가 없으면 1000.
		public static int GetRewardPermille(RoomMutation mutation)
		{
			if (mutation == null)
			{
				return NoMultiplier;
			}

			Table_RoomMutationRisk.Row risk = Table_RoomMutationRisk.Get(mutation.risk);
			return (risk != null && risk.RewardPermille > 0) ? risk.RewardPermille : NoMultiplier;
		}

		// 바인딩 보상 상자마다 한 번 더 굴리는 추가 보상 그룹(보호석 · 재련석). 배율을 곱하지 않는다. 변이가 없거나 그룹이 없으면 0.
		public static int GetBonusRewardGroupId(RoomMutation mutation)
		{
			if (mutation == null)
			{
				return 0;
			}

			Table_RoomMutationRisk.Row risk = Table_RoomMutationRisk.Get(mutation.risk);
			return (risk != null) ? risk.BonusRewardGroupID : 0;
		}

		// 그 종류의 효과가 붙었으면 그 효과 행. 없으면 null.
		public static Table_RoomMutation.Row FindEffect(RoomMutation mutation, RoomMutationEffect type)
		{
			if (mutation == null)
			{
				return null;
			}

			for (int i = 0; i < mutation.effects.Count; i++)
			{
				Table_RoomMutation.Row row = Table_RoomMutation.Get(mutation.effects[i]);
				if (row != null && row.EffectType == type)
				{
					return row;
				}
			}

			return null;
		}

		// 정예 출몰 — 정예 방이면 그 방의 정예 확률에 배율을 건다.
		// 정예 방이 아니면 같은 지역 정예 방(ID 가 가장 작은 방)의 정예 그룹 · 확률을 빌린다. 빌릴 방이 없으면 false.
		public static bool TryGetEliteSpawn(Table_FieldRoom.Row room, Table_RoomMutation.Row effect, out int[] groups, out int chance)
		{
			groups = null;
			chance = 0;
			if (room == null || effect == null)
			{
				return false;
			}

			if (room.EliteSpawnGroupIDs.Length > 0)
			{
				groups = room.EliteSpawnGroupIDs;
				chance = (int)System.Math.Round(room.EliteChance * (double)effect.Value);
				return true;
			}

			Table_FieldRoom.Row source = null;
			Dictionary<int, Table_FieldRoom.Row>.Enumerator e = Table_FieldRoom.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_FieldRoom.Row row = e.Current.Value;
				if (row.FieldID == room.FieldID && row.EliteSpawnGroupIDs.Length > 0 && (source == null || row.ID < source.ID))
				{
					source = row;
				}
			}

			if (source == null)
			{
				return false;
			}

			groups = source.EliteSpawnGroupIDs;
			chance = source.EliteChance;
			return true;
		}

		// 수량에 배율(퍼밀)을 건다. 남는 소수 몫은 그 확률로 1개를 더 준다 — ×1.5 에 1개면 1개 확정 + 50% 로 1개 더.
		public static int ScaleCount(int count, int permille, IRandomSource rng)
		{
			if (count <= 0 || permille == NoMultiplier || permille <= 0)
			{
				return count;
			}

			long scaled = (long)count * permille;
			int result = (int)(scaled / NoMultiplier);
			int remainder = (int)(scaled % NoMultiplier);
			if (remainder > 0 && rng != null && rng.Range(0, NoMultiplier) < remainder)
			{
				result++;
			}

			return result;
		}

		// ── 내부 ──────────────────────────────────────────────────────

		private static List<RoomMutation> build(int resetDay, int fieldId)
		{
			ensureIds();

			// 대상 방 — 일반 · 곁가지. 시작 · 최종 방에는 붙지 않는다.
			List<int> candidates = new List<int>();
			Dictionary<int, Table_FieldRoom.Row>.Enumerator e = Table_FieldRoom.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_FieldRoom.Row row = e.Current.Value;
				if (row.FieldID == fieldId && (row.RoomType == FieldRoomType.Normal || row.RoomType == FieldRoomType.Side))
				{
					candidates.Add(row.ID);
				}
			}

			if (candidates.Count == 0 || _countIds.Count == 0 || _riskIds.Count == 0)
			{
				return _empty;
			}

			candidates.Sort();
			DeterministicRandom rng = new DeterministicRandom(seed(resetDay, fieldId));

			int count = pickId(_countIds, countWeight, rng);
			if (count > candidates.Count)
			{
				count = candidates.Count;
			}

			List<RoomMutation> result = new List<RoomMutation>(count);
			for (int n = 0; n < count; n++)
			{
				int index = rng.Range(0, candidates.Count);
				RoomMutation mutation = new RoomMutation();
				mutation.roomId = candidates[index];
				candidates.RemoveAt(index);

				mutation.risk = pickId(_riskIds, riskWeight, rng);
				Table_RoomMutationRisk.Row risk = Table_RoomMutationRisk.Get(mutation.risk);
				int effectCount = (risk != null) ? risk.EffectCount : 0;

				_pickBuffer.Clear();
				_pickBuffer.AddRange(_effectIds);
				for (int k = 0; k < effectCount && _pickBuffer.Count > 0; k++)
				{
					int pick = rng.Range(0, _pickBuffer.Count);
					mutation.effects.Add(_pickBuffer[pick]);
					_pickBuffer.RemoveAt(pick);
				}

				result.Add(mutation);
			}

			return result;
		}

		private static ulong seed(int resetDay, int fieldId)
		{
			ulong h = DeterministicRandom.Mix((ulong)(uint)resetDay * 0x9E3779B97F4A7C15UL);
			return DeterministicRandom.Mix(h ^ ((ulong)(uint)fieldId * 0xC2B2AE3D27D4EB4FUL));
		}

		private delegate int WeightOf(int id);

		private static int countWeight(int id)
		{
			Table_RoomMutationCount.Row row = Table_RoomMutationCount.Get(id);
			return (row != null) ? row.Weight : 0;
		}

		private static int riskWeight(int id)
		{
			Table_RoomMutationRisk.Row row = Table_RoomMutationRisk.Get(id);
			return (row != null) ? row.Weight : 0;
		}

		// 정렬한 ID 목록에서 가중치로 하나를 뽑아 그 ID 를 돌려준다. 가중치 합이 0 이면 0.
		private static int pickId(List<int> ids, WeightOf weightOf, IRandomSource rng)
		{
			_weightBuffer.Clear();
			for (int i = 0; i < ids.Count; i++)
			{
				_weightBuffer.Add(weightOf(ids[i]));
			}

			int index = WeightedPick.PickIndex(_weightBuffer, rng);
			return (index >= 0) ? ids[index] : 0;
		}

		private static void ensureIds()
		{
			if (_effectIds != null)
			{
				return;
			}

			_effectIds = new List<int>(Table_RoomMutation.All().Keys);
			_effectIds.Sort();
			_riskIds = new List<int>(Table_RoomMutationRisk.All().Keys);
			_riskIds.Sort();
			_countIds = new List<int>(Table_RoomMutationCount.All().Keys);
			_countIds.Sort();
		}
	}
}
