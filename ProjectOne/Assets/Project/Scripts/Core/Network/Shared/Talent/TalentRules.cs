using System.Collections.Generic;
using EDT;

namespace ProjectOne.Shared
{
	// 특성 규칙 — 포인트 계산 · 단계 조건 · 최종 상태 검증. 클라·서버 공용 (특성 설계).
	//
	// 특성은 레벨 = 포인트이고, 점수마다 스탯이 오르고 정해진 점수에서 단계 효과(TalentStep)가 켜진다.
	public static class TalentRules
	{
		// ── 포인트 ────────────────────────────────────────────────────

		// 남은 특성 포인트 = 캐릭터 레벨 − 넣은 점수 합 (2장)
		public static int GetRemainPoint(TalentDto dto, int characterLevel)
		{
			return characterLevel - GetSpentTrait(dto);
		}

		public static int GetSpentTrait(TalentDto dto)
		{
			int sum = 0;
			int count = getTraitCount(dto);
			for (int i = 0; i < count; i++)
			{
				sum += dto.traits[i].point;
			}

			return sum;
		}

		// ── 특성 ──────────────────────────────────────────────────────

		public static int GetTraitPoint(TalentDto dto, int traitId)
		{
			int count = getTraitCount(dto);
			for (int i = 0; i < count; i++)
			{
				if (dto.traits[i].id == traitId)
				{
					return dto.traits[i].point;
				}
			}

			return 0;
		}

		// 그 점수가 올려 주는 스탯 값
		public static float GetTraitValue(Table_TalentTrait.Row row, int point)
		{
			return row.Opt_ValPerPoint * point;
		}

		public static bool IsStepActive(TalentDto dto, Table_TalentStep.Row step)
		{
			return GetTraitPoint(dto, step.TraitID) >= step.Point;
		}

		// 켜진 단계 중 그 규칙을 가진 단계의 수치. 없으면 0.
		public static float GetStepRuleValue(TalentDto dto, TalentRuleType rule)
		{
			Dictionary<int, Table_TalentStep.Row>.Enumerator e = Table_TalentStep.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_TalentStep.Row step = e.Current.Value;
				if (step.RuleType == rule && IsStepActive(dto, step) == true)
				{
					return step.RuleVal_1;
				}
			}

			return 0f;
		}

		// ── 효과 ──────────────────────────────────────────────────────

		// 특성 단계의 정액 전투력 합. 특성 점수가 올린 스탯은 스탯 점수로 들어간다.
		public static int SumBattlePower(TalentDto dto)
		{
			if (dto == null)
			{
				return 0;
			}

			int sum = 0;
			Dictionary<int, Table_TalentStep.Row>.Enumerator e = Table_TalentStep.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				if (IsStepActive(dto, e.Current.Value) == true)
				{
					sum += e.Current.Value.BattlePower;
				}
			}

			return sum;
		}

		// ── 최종 상태 검증 (7장) ──────────────────────────────────────

		// 저장하려는 최종 상태가 규칙에 맞는가. 어긋나면 이유를 error 에 담는다 — 서버가 거절 응답에 그대로 쓴다.
		public static bool Validate(TalentDto dto, int characterLevel, out string error)
		{
			if (dto == null)
			{
				error = "talent empty";
				return false;
			}

			return validateTraits(dto, characterLevel, out error);
		}

		// 특성마다 1 ~ MaxPoint 점, 합은 레벨 이하.
		private static bool validateTraits(TalentDto dto, int characterLevel, out string error)
		{
			int count = getTraitCount(dto);
			for (int i = 0; i < count; i++)
			{
				TraitPointDto entry = dto.traits[i];
				Table_TalentTrait.Row row = (entry != null) ? Table_TalentTrait.Get(entry.id) : null;
				if (row == null || entry.point <= 0 || entry.point > row.MaxPoint)
				{
					error = "talent trait invalid " + ((entry != null) ? entry.id : 0);
					return false;
				}

				for (int k = 0; k < i; k++)
				{
					if (dto.traits[k].id == entry.id)
					{
						error = "talent trait duplicated " + entry.id;
						return false;
					}
				}
			}

			if (GetSpentTrait(dto) > characterLevel)
			{
				error = "talent point lack";
				return false;
			}

			error = string.Empty;
			return true;
		}

		// ── 내부 ──────────────────────────────────────────────────────

		private static int getTraitCount(TalentDto dto)
		{
			return (dto != null && dto.traits != null) ? dto.traits.Count : 0;
		}
	}
}
