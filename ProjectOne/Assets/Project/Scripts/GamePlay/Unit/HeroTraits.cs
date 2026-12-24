using EDT;
using ProjectOne.Shared;

namespace ProjectOne.Unit
{
	// 특성 50점 정점 중 스탯으로 만들 수 없는 규칙의 수치 (특성 설계 3장). Hero 가 하나를 가진다.
	//
	//   신속 연타        평타가 확률로 한 번 더 나간다 (SkillContainer.tryRepeatSwing)
	//   급소 두 번 굴림  확률로 치명타 판정을 두 번 굴린다 (DamageCalculator)
	//   지혜 마력 개방   최대 마나 1마다 특수공격 피해 증폭이 붙는다 (DamageCalculator)
	public sealed class HeroTraits
	{
		public float RepeatChance { get; private set; }
		public float CritRerollChance { get; private set; }
		public float SpecialAmpPerMana { get; private set; }

		// 특성이 바뀔 때마다 TalentAspect 가 부른다.
		public void Set(TalentDto dto)
		{
			RepeatChance = TalentRules.GetStepRuleValue(dto, TalentRuleType.NormalRepeat);
			CritRerollChance = TalentRules.GetStepRuleValue(dto, TalentRuleType.CritReroll);
			SpecialAmpPerMana = TalentRules.GetStepRuleValue(dto, TalentRuleType.ManaToSpecialAmp);
		}
	}
}
