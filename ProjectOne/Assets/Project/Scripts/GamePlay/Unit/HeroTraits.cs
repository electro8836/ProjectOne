using EDT;
using ProjectOne.Shared;

namespace ProjectOne.Unit
{
	// 특성 단계 중 스탯이 아닌 고유 능력의 수치 (특성 설계 3장). Hero 가 하나를 가진다.
	//
	//   격노 강타        확률로 피해가 2배가 된다 (DamageCalculator)
	//   신속 연타        평타가 확률로 한 번 더 나간다 (SkillContainer.tryRepeatSwing)
	//   급소 두 번 굴림  확률로 치명타 판정을 두 번 굴린다 (DamageCalculator)
	//   투쟁 15점        정예 · 보스 피해 증폭 (DamageCalculator)
	//   지혜 15점        마나 재생 · 적중 시 마나 증폭 (HeroMana)
	//   지혜 30점        특수공격 피해 증폭 (DamageCalculator)
	//   지혜 마력 개방   최대 마나 1마다 특수공격 피해 증폭이 붙는다 (DamageCalculator)
	public sealed class HeroTraits
	{
		public float DoubleDamageChance { get; private set; }
		public float BossDamageAmp { get; private set; }
		public float SpecialDamageAmp { get; private set; }
		public float ManaRecoveryAmp { get; private set; }
		public float RepeatChance { get; private set; }
		public float CritRerollChance { get; private set; }
		public float SpecialAmpPerMana { get; private set; }

		// 특성이 바뀔 때마다 TalentAspect 가 부른다.
		public void Set(TalentDto dto)
		{
			DoubleDamageChance = TalentRules.GetStepRuleValue(dto, TalentRuleType.DoubleDamage);
			BossDamageAmp = TalentRules.GetStepRuleValue(dto, TalentRuleType.BossDamageAmp);
			SpecialDamageAmp = TalentRules.GetStepRuleValue(dto, TalentRuleType.SpecialDamageAmp);
			ManaRecoveryAmp = TalentRules.GetStepRuleValue(dto, TalentRuleType.ManaRecoveryAmp);
			RepeatChance = TalentRules.GetStepRuleValue(dto, TalentRuleType.NormalRepeat);
			CritRerollChance = TalentRules.GetStepRuleValue(dto, TalentRuleType.CritReroll);
			SpecialAmpPerMana = TalentRules.GetStepRuleValue(dto, TalentRuleType.ManaToSpecialAmp);
		}
	}
}
