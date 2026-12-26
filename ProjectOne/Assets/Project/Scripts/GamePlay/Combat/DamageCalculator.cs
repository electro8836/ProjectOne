using EDT;
using UnityEngine;
using ProjectOne.Unit;
using ProjectOne.Unit.Stats;
using ProjectOne.Skill;

namespace ProjectOne.Combat
{
	// 데미지 계산식 (설계 10.1). 순서를 바꾸면 결과가 달라지므로 단계 번호를 주석으로 고정한다.
	//
	// [0] 회피  [1] 기본피해  [2] 치명타  [3] 피해 보너스  [4] 특성 능력(강타 · 특수공격 증폭 · 정예·보스 증폭)
	// [5] 방어력  [6] 받는 피해 증가  [7] 최종 피해  [8] 막기  [9] 피해 감소
	// [10] 기술 공격 방호는 장비 효과라 SkillEffectApplier 가 이 결과에 곱한다.
	public static class DamageCalculator
	{
		// 피해 감소 합계 상한 — 체력 조건 피해 감소까지 더해도 넘지 않는다
		const float MAX_DAMAGE_REDUCTION = 0.5f;

		// 맞은 공격의 최소 피해 — 방어력 · 감소로 0 이 되지 않게 한다 (회피 · 보호막 흡수는 0 그대로다)
		public const int MIN_DAMAGE = 1;

		// 공격의 종류 — 무기 공격(평타 · 특수기)인지 정한다.
		// 특수공격 피해는 특수공격에만 붙는다 (지침 3.2).
		public enum AttackKind
		{
			None,		// 무기 공격이 아닌 피해 (룬 · 장비 효과 · 소환물 등)
			Normal,		// 평타 — 몬스터는 기본 공격
			Special,	// 특수기 — 장착 무기의 특수기와 그것이 부여한 스킬
		}

		public struct Result
		{
			public int Damage;
			public bool IsCritical;
			public bool IsAvoided;		// 회피로 무효화
			public bool IsBlocked;		// 막기로 줄임
		}

		// scaleStat: 비례 기준 스탯 (Damage 효과의 ScaleStat). 기준 주체는 항상 시전자다.
		// kind: 무기 공격 종류 — 특수공격 피해의 적용을 정한다.
		// avoidable: 회피 · 막기로 넘길 수 있는 공격인가. 지속 피해와 보스의 기술 공격은 false 다 (스킬 설계 10.5).
		public static Result Calculate(UnitBase attacker, UnitBase target, Stat scaleStat, float ratio, float flatValue, AttackKind kind, bool avoidable)
		{
			Result r = default(Result);
			if (attacker == null || target == null || attacker.Stats == null || target.Stats == null)
			{
				return r;
			}

			StatContainer a = attacker.Stats;
			StatContainer t = target.Stats;

			// [0] 회피 판정
			if (avoidable == true && Random.value < t.GetStat(Stat.Stat_EvasionRate))
			{
				r.IsAvoided = true;
				return r;
			}

			Hero hero = attacker as Hero;

			// [1] 기본 피해 — ScaleStat 의 기준 주체는 항상 시전자
			float scaleValue = (scaleStat != Stat.None) ? a.GetStat(scaleStat) : 0f;
			float damage = scaleValue * ratio + flatValue;
			if (damage <= 0f)
			{
				return r;
			}

			// [2] 치명타
			float critRate = a.GetStat(Stat.Stat_CritRate);
			float critDamage = a.GetStat(Stat.Stat_CritDamage);
			if (hero != null)
			{
				// 룬 치명 묶음 — 급소 사냥꾼의 중첩을 더한 뒤 한 점 집중의 배율을 곱한다 (지침 7.2)
				critRate = (critRate + hero.Runes.CritStack) * hero.Runes.CritRateScale;
				critDamage *= hero.Runes.CritDamageScale;
			}

			if (rollCritical(hero, critRate) == true)
			{
				r.IsCritical = true;
				damage *= critDamage;
			}

			// [3] 피해 보너스 — 합연산 레이어.
			float bonus = a.GetStat(Stat.Stat_DamageBonus);
			// 특수기 피해 — 특수기에만 붙는다 (지침 3.2)
			if (kind == AttackKind.Special)
			{
				bonus += a.GetStat(Stat.Stat_SpecialDamageBonus);
			}

			// 정예 · 보스 보너스 (지침 6.3)
			bool isBossTarget = target.MonsterType == MonsterType.Elite || target.MonsterType == MonsterType.Boss;
			if (isBossTarget == true)
			{
				bonus += a.GetStat(Stat.Stat_BossDamageBonus);
			}

			damage *= 1f + bonus;

			// [4] 특성 능력 — 스탯이 아니라 특성이 히어로에게 직접 주는 배율이다 (지침 6장)
			if (hero != null)
			{
				// 격노 강타 — 치명타와 독립된 판정이다
				if (Random.value < hero.Traits.DoubleDamageChance)
				{
					damage *= 2f;
				}

				if (kind == AttackKind.Special)
				{
					damage *= 1f + hero.Traits.SpecialDamageAmp + hero.Traits.SpecialAmpPerMana * hero.Mana.Max;
				}

				if (isBossTarget == true)
				{
					damage *= 1f + hero.Traits.BossDamageAmp;
				}
			}

			// [5] 방어력
			damage *= getDefenseRatio(a, t);

			// [6] 받는 피해 증가 — 디버프 · 취약
			damage *= 1f + t.GetStat(Stat.Stat_DamageTakenAmp);

			// [7] 최종 피해 — 보너스와 독립된 곱연산 레이어
			damage *= 1f + a.GetStat(Stat.Stat_FinalDamageAmp);

			// [8] 막기
			if (avoidable == true && Random.value < t.GetStat(Stat.Stat_BlockRate))
			{
				r.IsBlocked = true;
				damage *= 1f - t.GetStat(Stat.Stat_BlockDamageReduction);
			}

			// [9] 피해 감소
			damage *= 1f - getDamageReduction(target, t);

			r.Damage = Mathf.Max(MIN_DAMAGE, Mathf.RoundToInt(damage));

			return r;
		}

		// 치명타 판정 — 급소 특성의 두 번 굴림이 켜지면 실패한 판정을 한 번 더 굴린다.
		static bool rollCritical(Hero hero, float rate)
		{
			if (Random.value < rate)
			{
				return true;
			}

			return hero != null && Random.value < hero.Traits.CritRerollChance && Random.value < rate;
		}

		// 방어력 비율 — 공격력 ÷ (공격력 + 실제 방어력). 방어 감소는 대상 스탯의 Ratio 레이어에 이미 들어 있고,
		// 방어력 관통은 남은 방어력에 곱한다 (스킬 설계 10.3).
		static float getDefenseRatio(StatContainer a, StatContainer t)
		{
			float atk = a.GetStat(Stat.Stat_Atk);
			float def = t.GetStat(Stat.Stat_Def) * (1f - a.GetStat(Stat.Stat_DefPen));
			if (atk <= 0f || def <= 0f)
			{
				return 1f;
			}

			return atk / (atk + def);
		}

		// 피해 감소 — 체력이 높을 때만 붙는 몫(성채 갑주)과 룬 피의 대가 각성을 더한 뒤 상한을 건다. 음수면 더 받는다.
		static float getDamageReduction(UnitBase target, StatContainer t)
		{
			float reduction = t.GetStat(Stat.Stat_DamageReduction);
			float highHp = t.GetStat(Stat.Stat_HighHpDamageReduction);
			if (highHp > 0f && GetHpRatio(target) >= SkillConstants.HIGH_HP_RATIO)
			{
				reduction += highHp;
			}

			Hero targetHero = target as Hero;
			if (targetHero != null && targetHero.Runes.LowHpGuard > 0f && GetHpRatio(target) <= SkillConstants.LOW_HP_GUARD_RATIO)
			{
				reduction += targetHero.Runes.LowHpGuard;
			}

			return Mathf.Min(reduction, MAX_DAMAGE_REDUCTION);
		}

		// 현재 체력 비율(0~1). 체력 정보가 없으면 1(만피)로 본다 — 처형 조건이 잘못 켜지지 않게.
		public static float GetHpRatio(UnitBase unit)
		{
			if (unit == null || unit.Vitals == null || unit.Stats == null)
			{
				return 1f;
			}

			float maxHp = unit.Stats.GetStat(Stat.Stat_MaxHp);
			if (maxHp <= 0f)
			{
				return 1f;
			}

			return unit.Vitals.Hp / maxHp;
		}

		// 회복량 (설계 10.7) — 치명타·방어·감소를 적용하지 않는다. 체력이 작아 % 회복이 1 미만일 수 있으므로 반올림하지 않는다.
		public static float CalculateHeal(UnitBase caster, Stat scaleStat, float ratio, float flatValue)
		{
			if (caster == null || caster.Stats == null)
			{
				return 0f;
			}

			float scaleValue = (scaleStat != Stat.None) ? caster.Stats.GetStat(scaleStat) : 0f;
			float amount = scaleValue * ratio + flatValue;
			if (amount < 0f)
			{
				amount = 0f;
			}

			return amount;
		}
	}
}
