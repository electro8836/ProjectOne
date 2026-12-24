using EDT;
using UnityEngine;
using ProjectOne.Unit;
using ProjectOne.Unit.Stats;
using ProjectOne.Skill;

namespace ProjectOne.Combat
{
	// 데미지 계산식 (설계 10.1). 순서를 바꾸면 결과가 달라지므로 단계 번호를 주석으로 고정한다.
	//
	// [0] 회피  [1] 기본피해  [2] 치명타 · 2배  [3] 피해 보너스  [4] 피해 증폭(특수공격 · 정예·보스)
	// [5] 방어율  [6] 받는 피해  [7] 최종 증폭  [8] 흡혈
	public static class DamageCalculator
	{
		// 실제 방어율 상한 — 체력 조건 방어율까지 더해도 완전 무효화가 되지 않게 한다 (무적 방지)
		const float MAX_DEF_RATE = 0.8f;

		// 공격의 종류 — 무기 공격(평타 · 특수기)인지 정한다.
		// 근접 · 원거리 피해는 무기 공격에만, 특수기 피해는 특수기에만 붙는다 (지침 3.2).
		public enum AttackKind
		{
			None,		// 무기 공격이 아닌 피해 (룬 · 장비 효과 · 소환물 등)
			Normal,		// 평타 — 몬스터는 기본 공격
			Special,	// 특수기 — 장착 무기의 특수기와 그것이 부여한 스킬
		}

		// 계산 결과 — 흡혈은 호출자가 시전자에게 적용해야 하므로 함께 돌려준다.
		public struct Result
		{
			public int Damage;
			public bool IsCritical;
			public bool IsAvoided;		// 회피로 무효화
			public float LifeOnHit;
		}

		// scaleStat: 비례 기준 스탯 (Damage 효과의 ScaleStat). 기준 주체는 항상 시전자다.
		// kind: 무기 공격 종류 — 근접/원거리 · 특수기 피해의 적용을 정한다.
		// attackRange: 공격의 사거리 태그 — 근접/원거리 피해 보너스 판정. None 이면 장착 무기 기준으로 판정한다.
		public static Result Calculate(UnitBase attacker, UnitBase target, Stat scaleStat, float ratio, float flatValue, bool triggersOnHit, AttackKind kind,
			AttackRange attackRange)
		{
			Result r = default(Result);
			if (attacker == null || target == null || attacker.Stats == null || target.Stats == null)
			{
				return r;
			}

			StatContainer a = attacker.Stats;
			StatContainer t = target.Stats;

			// [0] 회피 판정
			if (Random.value < t.GetStat(Stat.Stat_EvasionRate))
			{
				r.IsAvoided = true;
				return r;
			}

			Hero hero = attacker as Hero;

			// [1] 기본 피해 — ScaleStat 의 기준 주체는 항상 시전자
			float scaleValue = (scaleStat != Stat.None) ? a.GetStat(scaleStat) : 0f;
			float damage = scaleValue * ratio + flatValue;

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

			// [2-1] 2배 피해 — 치명타와 독립된 판정이다.
			if (Random.value < a.GetStat(Stat.Stat_DoubleDamageRate))
			{
				damage *= 2f;

				// 패왕 패도 — 2배 중 일부가 4배가 된다
				if (hero != null && Random.value < hero.Engrave.QuadRate)
				{
					damage *= 2f;
				}
			}

			// [3] 피해 보너스 — 합연산 레이어.
			//
			// 근접/원거리는 무기 공격(평타 · 특수기)에만 붙는다 (지침 3.2).
			// 근접/원거리는 공격의 사거리 태그가 결정한다 (설계 10.4, 스킬성장 설계 12.4).
			// 태그가 없는 공격은 장착 무기 행의 Equipment.RangeType 을 따른다.
			// 몬스터는 두 스탯을 쓰지 않으므로 이 항이 0이다.
			float bonus = a.GetStat(Stat.Stat_DamageBonus);
			if (kind != AttackKind.None)
			{
				bool melee = (attackRange == AttackRange.Melee) || (attackRange == AttackRange.None && attacker.RangeType == WeaponRangeType.Melee);
				bool ranged = (attackRange == AttackRange.Ranged) || (attackRange == AttackRange.None && attacker.RangeType == WeaponRangeType.Ranged);
				if (melee == true)
				{
					bonus += a.GetStat(Stat.Stat_MeleeDamageBonus);
				}
				else if (ranged == true)
				{
					bonus += a.GetStat(Stat.Stat_RangeDamageBonus);
				}
			}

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

			// 저체력 대상 보너스 — 대상 체력 비율이 LOW_HP_TARGET_RATIO 이하일 때만 (단검 처형자).
			float lowHpBonus = a.GetStat(Stat.Stat_LowHpTargetDamageBonus);
			if (lowHpBonus > 0f && GetHpRatio(target) <= SkillConstants.LOW_HP_TARGET_RATIO)
			{
				bonus += lowHpBonus;
			}

			damage *= 1f + bonus;

			// [4] 피해 증폭 — 보너스와 따로 곱하는 칸이다
			if (kind == AttackKind.Special)
			{
				float specialAmp = a.GetStat(Stat.Stat_SpecialDamageAmp);
				if (hero != null)
				{
					specialAmp += hero.Traits.SpecialAmpPerMana * hero.Mana.Max;
				}

				damage *= 1f + specialAmp;
			}

			if (isBossTarget == true)
			{
				damage *= 1f + a.GetStat(Stat.Stat_BossDamageAmp);
			}

			// [5] 방어율 — 방어 감소는 스탯의 Ratio 레이어에 이미 들어 있고, 방어력 관통은 남은 방어율에 곱한다 (지침 3.2)
			damage *= 1f - getDefRate(target, t) * (1f - Mathf.Clamp01(a.GetStat(Stat.Stat_DefPen)));

			// [6] 받는 피해량
			float takenAmp = t.GetStat(Stat.Stat_DamageTakenAmp);
			Hero targetHero = target as Hero;
			if (targetHero != null && targetHero.Runes.LowHpGuard > 0f && GetHpRatio(target) <= SkillConstants.LOW_HP_GUARD_RATIO)
			{
				takenAmp -= targetHero.Runes.LowHpGuard;
			}

			damage *= 1f + takenAmp;

			// [7] 최종 증폭 — 보너스와 독립된 곱연산 레이어
			damage *= 1f + a.GetStat(Stat.Stat_FinalDamageAmp);

			if (damage < 0f)
			{
				damage = 0f;
			}

			r.Damage = Mathf.RoundToInt(damage);

			// [8] 흡혈 — OnHitTrigger 가 TRUE 인 효과만
			if (triggersOnHit == true)
			{
				r.LifeOnHit = a.GetStat(Stat.Stat_LifeOnHit);
			}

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

		// 관통 전 방어율 — 체력이 높을 때만 붙는 방어율(장비 성채 갑주)을 더하고 0 ~ 상한으로 자른다.
		static float getDefRate(UnitBase target, StatContainer t)
		{
			float defRate = t.GetStat(Stat.Stat_DefRate);
			float highHp = t.GetStat(Stat.Stat_HighHpDefRate);
			if (highHp > 0f && GetHpRatio(target) >= SkillConstants.HIGH_HP_RATIO)
			{
				defRate += highHp;
			}

			return Mathf.Clamp(defRate, 0f, MAX_DEF_RATE);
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

		// 회복량 (설계 10.7) — 치명타·방어·감소를 적용하지 않는다.
		public static int CalculateHeal(UnitBase caster, Stat scaleStat, float ratio, float flatValue)
		{
			if (caster == null || caster.Stats == null)
			{
				return 0;
			}

			float scaleValue = (scaleStat != Stat.None) ? caster.Stats.GetStat(scaleStat) : 0f;
			float amount = scaleValue * ratio + flatValue;
			if (amount < 0f)
			{
				amount = 0f;
			}

			return Mathf.RoundToInt(amount);
		}
	}
}
