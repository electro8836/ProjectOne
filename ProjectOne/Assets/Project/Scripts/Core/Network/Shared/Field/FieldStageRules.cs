using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 지역 · 단계 · 게이지 · 관문 규칙 (월드진행 설계 2~5장). 클라 로컬 진행과 서버 정산이 같은 규칙을 쓴다.
	//
	//   단계 게이지 : 처치로 쌓인다. GaugeMax 가 되면 단계 보상 상자 1개로 바뀌고 0 부터 다시 돈다.
	//   승급        : 도달한 최고 단계에서 상자를 받으면 다음 단계가 열린다. 10단계면 관문이 열린다.
	//   관문        : 관문 보스 첫 처치 1회 — 다음 지역 1단계가 열린다.
	public static class FieldStageRules
	{
		public const int MaxStage = 10;

		// 보물상자 개봉 최소 간격 — 조각 하나를 지나는 시간보다 짧게 잡는다.
		public const long ChestIntervalMs = 8000;

		private static Dictionary<long, Table_FieldStage.Row> _byFieldStage;

		public static Table_FieldStage.Row FindStage(int fieldId, int stage)
		{
			ensureIndex();
			Table_FieldStage.Row row;
			return _byFieldStage.TryGetValue(key(fieldId, stage), out row) ? row : null;
		}

		// 같은 월드에서 Order 가 다음인 지역. 없으면 null.
		public static Table_Field.Row FindNextField(Table_Field.Row field)
		{
			if (field == null)
			{
				return null;
			}

			Dictionary<int, Table_Field.Row>.Enumerator e = Table_Field.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_Field.Row row = e.Current.Value;
				if (row.WorldID == field.WorldID && row.Order == field.Order + 1)
				{
					return row;
				}
			}

			return null;
		}

		// 월드 1의 첫 지역은 처음부터 1단계가 열려 있다.
		public static void EnsureDefaults(FieldSessionDto dto)
		{
			Dictionary<int, Table_Field.Row>.Enumerator e = Table_Field.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_Field.Row row = e.Current.Value;
				if (row.WorldID == 1 && row.Order == 1)
				{
					FieldRegionDto region = GetRegion(dto, row.ID, true);
					if (region.highestStage < 1)
					{
						region.highestStage = 1;
					}
				}
			}
		}

		public static FieldRegionDto GetRegion(FieldSessionDto dto, int fieldId, bool create)
		{
			for (int i = 0; i < dto.regions.Count; i++)
			{
				if (dto.regions[i].fieldId == fieldId)
				{
					return dto.regions[i];
				}
			}

			if (create == false)
			{
				return null;
			}

			FieldRegionDto region = new FieldRegionDto();
			region.fieldId = fieldId;
			dto.regions.Add(region);
			return region;
		}

		public static int GetHighestStage(FieldSessionDto dto, int fieldId)
		{
			FieldRegionDto region = GetRegion(dto, fieldId, false);
			return (region != null) ? region.highestStage : 0;
		}

		public static bool IsStageOpen(FieldSessionDto dto, Table_FieldStage.Row stage)
		{
			return stage != null && stage.Stage >= 1 && stage.Stage <= GetHighestStage(dto, stage.FieldID);
		}

		// 처치 1회의 게이지. 보스·기타 유형은 0 이다.
		public static int GaugeFor(Table_FieldStage.Row stage, MonsterType monsterType)
		{
			if (stage == null)
			{
				return 0;
			}

			if (monsterType == MonsterType.Normal)
			{
				return stage.NormalGauge;
			}

			if (monsterType == MonsterType.Elite)
			{
				return stage.EliteGauge;
			}

			return 0;
		}

		public static int GetGauge(FieldSessionDto dto, int stageId)
		{
			FieldGaugeDto gauge = findGauge(dto, stageId, false);
			return (gauge != null) ? gauge.points : 0;
		}

		public static FieldGaugeDto AddGauge(FieldSessionDto dto, int stageId, int points)
		{
			FieldGaugeDto gauge = findGauge(dto, stageId, true);
			if (points > 0)
			{
				gauge.points += points;
			}

			return gauge;
		}

		// 게이지 한 바퀴를 상자로 바꾼다. 도달한 최고 단계였으면 다음 단계(10단계면 관문)를 연다.
		public static bool TryClaimBox(FieldSessionDto dto, Table_FieldStage.Row stage)
		{
			if (stage == null || stage.GaugeMax <= 0 || IsStageOpen(dto, stage) == false)
			{
				return false;
			}

			FieldGaugeDto gauge = findGauge(dto, stage.ID, false);
			if (gauge == null || gauge.points < stage.GaugeMax)
			{
				return false;
			}

			gauge.points -= stage.GaugeMax;

			FieldRegionDto region = GetRegion(dto, stage.FieldID, true);
			if (stage.Stage == region.highestStage)
			{
				if (stage.Stage < MaxStage && FindStage(stage.FieldID, stage.Stage + 1) != null)
				{
					region.highestStage = stage.Stage + 1;
				}
				else
				{
					region.gateOpen = true;
				}
			}

			return true;
		}

		// 관문 보스 첫 처치 — 다음 지역 1단계를 연다. 이미 깼거나 관문이 닫혀 있으면 false.
		public static bool TryClearGate(FieldSessionDto dto, Table_Field.Row field)
		{
			if (field == null)
			{
				return false;
			}

			FieldRegionDto region = GetRegion(dto, field.ID, false);
			if (region == null || region.gateOpen == false || region.gateCleared == true)
			{
				return false;
			}

			region.gateCleared = true;

			Table_Field.Row next = FindNextField(field);
			if (next != null)
			{
				FieldRegionDto nextRegion = GetRegion(dto, next.ID, true);
				if (nextRegion.highestStage < 1)
				{
					nextRegion.highestStage = 1;
				}
			}

			return true;
		}

		private static FieldGaugeDto findGauge(FieldSessionDto dto, int stageId, bool create)
		{
			for (int i = 0; i < dto.gauges.Count; i++)
			{
				if (dto.gauges[i].stageId == stageId)
				{
					return dto.gauges[i];
				}
			}

			if (create == false)
			{
				return null;
			}

			FieldGaugeDto gauge = new FieldGaugeDto();
			gauge.stageId = stageId;
			dto.gauges.Add(gauge);
			return gauge;
		}

		private static long key(int fieldId, int stage)
		{
			return ((long)fieldId << 16) | (long)(stage & 0xFFFF);
		}

		private static void ensureIndex()
		{
			if (_byFieldStage != null)
			{
				return;
			}

			Dictionary<long, Table_FieldStage.Row> index = new Dictionary<long, Table_FieldStage.Row>();
			Dictionary<int, Table_FieldStage.Row>.Enumerator e = Table_FieldStage.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_FieldStage.Row row = e.Current.Value;
				index[key(row.FieldID, row.Stage)] = row;
			}

			_byFieldStage = index;
		}
	}
}
