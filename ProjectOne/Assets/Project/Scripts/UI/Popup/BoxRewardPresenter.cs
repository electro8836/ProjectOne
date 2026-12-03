using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using EDT;
using ProjectOne.Reward;
using ProjectOne.Shared;
using UnityEngine;

namespace ProjectOne.UI
{
	// 상자 확률표 Presenter — 보상 그룹의 확률과 실제로 나올 수 있는 등급을 모아 View 에 넘긴다.
	// 스킬 소환 확률도 같은 표로 보여준다 — 등급 구역 = 소환 등급, 칸 = 그 시작 등급의 공용 스킬(SkillSummonRules).
	//
	// 확률은 전체 기준 절대값이다(모든 등급을 합치면 1). 등급 구역은 "그 등급 것만 모아 보여주는" 묶음일 뿐,
	// 등급 안에서 다시 정규화하지 않는다.
	public sealed class BoxRewardPresenter : Presenter<BoxRewardPopup>
	{
		private readonly List<RewardChance> _all = new List<RewardChance>();
		private readonly List<ItemGradeType> _grades = new List<ItemGradeType>();

		protected override void OnInitialize()
		{
		}

		protected override void OnDispose()
		{
		}

		public async UniTask ShowAsync(int rewardGroupId, CancellationToken ct)
		{
			_all.Clear();
			_grades.Clear();

			RewardProbability.Build(rewardGroupId, _all);
			collectGrades();

			if (_grades.Count == 0)
			{
				Debug.LogWarning($"[Shop] 보상 그룹 {rewardGroupId} 에 보여줄 확률이 없다 — Reward 테이블을 확인한다.");
				view.Reveal();
				return;
			}

			await view.RenderAsync(_grades, _all, ct);

			view.Reveal();
		}

		// 스킬 소환 1회 기준 스킬별 확률. 실제 추첨과 같은 공유 규칙으로 계산한다.
		public async UniTask ShowSkillSummonAsync(CancellationToken ct)
		{
			_all.Clear();
			_grades.Clear();

			for (int g = 0; g < SkillSummonRules.GradeCount; g++)
			{
				float chance = (float)SkillSummonRules.GetSkillChance(g);
				IReadOnlyList<int> skills = SkillSummonRules.GetSkills(g);
				for (int i = 0; i < skills.Count; i++)
				{
					RewardChance entry = new RewardChance();
					entry.itemId = skills[i];
					entry.grade = SkillSummonRules.GetGrade(g);
					entry.chance = chance;
					_all.Add(entry);
				}
			}

			collectGrades();

			if (_grades.Count == 0)
			{
				Debug.LogWarning("[Shop] 스킬 소환 후보가 없다 — CommonSkillSummon · CommonSkill 테이블을 확인한다.");
				view.Reveal();
				return;
			}

			await view.RenderAsync(_grades, _all, ct);

			view.Reveal();
		}

		// 실제로 나올 수 있는 등급만 낮은 순으로 모은다.
		private void collectGrades()
		{
			for (int g = (int)ItemGradeType.Normal; g <= (int)ItemGradeType.Mythic; g++)
			{
				ItemGradeType grade = (ItemGradeType)g;
				for (int i = 0; i < _all.Count; i++)
				{
					if (_all[i].grade != grade)
					{
						continue;
					}

					_grades.Add(grade);
					break;
				}
			}
		}
	}
}
