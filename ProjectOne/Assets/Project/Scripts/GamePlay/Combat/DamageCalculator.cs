using EDT;
using UnityEngine;
using ProjectOne.Unit;
using ProjectOne.Unit.Stats;
using ProjectOne.Skill;

namespace ProjectOne.Combat
{
	// 데미지 계산식 (설계 10.1). 순서를 바꾸면 결과가 달라지므로 단계 번호를 주석으로 고정한다.
	//
	// [0] 회피  [1] 막기  [2] 기본피해  [3] 치명타  [4] 피해 보너스
	// [5] 방어 감쇄  [6] 피해 감소  [7] 받는 피해  [8] 최종 증폭  [9] 흡혈
	public static class DamageCalculator
	{
		// 막기에 성공하면 받는 피해 배율 (지침 3.2 — 막기 = 피해 감소, 가안)
		const float BLOCK_DAMAGE_RATIO = 0.5f;

		// [6] 피해 감소 합계 상한 — 종류별 감소를 모두 더해도 완전 무효화가 되지 않게 한다 (무적 방지)
		const float MAX_DAMAGE_REDUCTION = 0.8f;

		// 공격의 종류 — 무기 공격(평타 · 특수기)인지 정한다.
		// 근접 · 원거리 피해는 무기 공격에만, 특수기 피해는 특수기에만 붙는다 (지침 3.2).
		public enum AttackKind
		{
			None,		// 무기 공격이 아닌 피해 (공용 스킬 · 장비 효과 · 소환물 등)
			Normal,		// 평타 — 몬스터는 기본 공격
			Special,	// 특수기 — 장착 무기의 특수기와 그것이 부여한 스킬
		}

		// 계산 결과 — 흡혈은 호출자가 시전자에게 적용해야 하므로 함께 돌려준다.
		public struct Result
		{
			public int Damage;
			public bool IsCritical;
			public bool IsAvoided;		// 회피로 무효화
			public bool IsBlocked;		// 막기 성공 — 피해는 줄어든 채 들어간다
			public float LifeOnHit;
		}

		// scaleStat: 비례 기준 스탯 (Damage 효과의 ScaleStat). 기준 주체는 항상 시전자다.
		// kind: 무기 공격 종류 — 평타 피해량/스킬 피해량, 근접/원거리 · 특수기 피해의 적용을 정한다.
		// attackRange: 공격의 사거리 태그 — 근접/원거리 피해 보너스 판정. None 이면 장착 무기 기준으로 판정한다.
		// isProjectile / isPeriodic: 투사체 적중 / 지속 피해 틱인가 — 맞는 쪽의 종류별 피해 감소에 쓴다.
		// extraBonus: 피해 보너스 레이어에 더할 값 (집속 등 공격 상황에 따른 보너스).
		public static Result Calculate(UnitBase attacker, UnitBase target, Stat scaleStat, float ratio, float flatValue, bool triggersOnHit, AttackKind kind,
			AttackRange attackRange, bool isProjectile, bool isPeriodic, float extraBonus)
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

			// [1] 막기 판정 — 무효화가 아니라 피해를 줄인다 (지침 3.2)
			r.IsBlocked = Random.value < t.GetStat(Stat.Stat_BlockRate);

			// [2] 기본 피해 — ScaleStat 의 기준 주체는 항상 시전자
			float scaleValue = (scaleStat != Stat.None) ? a.GetStat(scaleStat) : 0f;
			float damage = scaleValue * ratio + flatValue;
			if (r.IsBlocked == true)
			{
				damage *= BLOCK_DAMAGE_RATIO;
			}

			bool isNormalAttack = kind == AttackKind.Normal;

			// [3] 치명타
			if (Random.value < a.GetStat(Stat.Stat_CritRate))
			{
				r.IsCritical = true;
				damage *= a.GetStat(Stat.Stat_CritDamage);
			}

			// [3-1] 2배 피해 — 치명타와 독립된 판정이다. 스킬 피해는 스킬 전용 확률을 더해 한 번만 굴린다.
			float doubleRate = a.GetStat(Stat.Stat_DoubleDamageRate);
			if (isNormalAttack == false)
			{
				doubleRate += a.GetStat(Stat.Stat_SkillDoubleDamageRate);
			}

			if (Random.value < doubleRate)
			{
				damage *= 2f;

				// 패왕 패도 — 2배 중 일부가 4배가 된다
				Hero hero = attacker as Hero;
				if (hero != null && Random.value < hero.Engrave.QuadRate)
				{
					damage *= 2f;
				}
			}

			// [4] 피해 보너스 — 합연산 레이어.
			//
			// 근접/원거리는 무기 공격(평타 · 특수기)에만 붙는다 (지침 3.2).
			// 근접/원거리는 공격의 사거리 태그가 결정한다 (설계 10.4, 스킬성장 설계 12.2).
			// 태그가 없는 공격은 장착 무기 행의 Equipment.RangeType 을 따른다.
			// 몬스터는 두 스탯을 쓰지 않으므로 이 항이 0이다.
			float bonus = a.GetStat(Stat.Stat_DamageBonus) + extraBonus;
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

			// 평타/스킬 보너스 — 평타는 평타 스킬과 그 평타를 다시 치는 효과, 그 외는 전부 스킬 피해다.
			// 몬스터는 두 스탯을 쓰지 않으므로 이 항이 0이다.
			if (isNormalAttack == true)
			{
				bonus += a.GetStat(Stat.Stat_NormalAttackDamageBonus);

				// 출혈 중첩 비례 — 대상의 출혈 1중첩마다 평타 피해량을 더한다 (단검 상처 벌리기).
				float perBleed = a.GetStat(Stat.Stat_NormalDamagePerBleedStack);
				if (perBleed > 0f && target.BuffContainer != null)
				{
					bonus += perBleed * target.BuffContainer.GetStack(SkillConstants.BLEED_BUFF);
				}
			}
			else
			{
				bonus += a.GetStat(Stat.Stat_SkillDamageBonus);

				// 공격 속도 초과분 전환 — 100%를 넘는 공속에 전환율을 곱해 스킬 피해량에 더한다 (수리검 질풍).
				float toSkill = a.GetStat(Stat.Stat_AtkSpeedToSkillDamage);
				if (toSkill > 0f)
				{
					float overSpeed = a.GetStat(Stat.Stat_AtkSpeed) - 1f;
					if (overSpeed > 0f)
					{
						bonus += overSpeed * toSkill;
					}
				}
			}

			// 정예 · 보스 / 일반 몬스터 보너스 — 대상 몬스터 등급에 따라 하나만 붙는다 (지침 6.3).
			if (target.MonsterType == MonsterType.Elite || target.MonsterType == MonsterType.Boss)
			{
				bonus += a.GetStat(Stat.Stat_BossDamageBonus);
			}
			else if (target.MonsterType == MonsterType.Normal)
			{
				bonus += a.GetStat(Stat.Stat_NormalMonsterDamageBonus);
			}

			// 저체력 대상 보너스 — 대상 체력 비율이 LOW_HP_TARGET_RATIO 이하일 때만 (단검 처형자).
			float lowHpBonus = a.GetStat(Stat.Stat_LowHpTargetDamageBonus);
			if (lowHpBonus > 0f && GetHpRatio(target) <= SkillConstants.LOW_HP_TARGET_RATIO)
			{
				bonus += lowHpBonus;
			}

			damage *= 1f + bonus;

			// [5] 방어 감쇄 — 제산식. K 의 기준은 전투에 낀 몬스터의 레벨이다 (스킬 설계 10.3).
			// 몬스터가 때리면 그 몬스터, 히어로·소환물이 때리면 맞는 몬스터 — 플레이어 쪽에는 레벨이 없다.
			float effectiveDef = t.GetStat(Stat.Stat_Def) * (1f - a.GetStat(Stat.Stat_DefPen));
			if (effectiveDef < 0f)
			{
				effectiveDef = 0f;
			}

			int monsterLevel = (attacker.GetUnitType() == UnitType.Monster) ? attacker.Level : target.Level;
			float k = 50f + monsterLevel * 20f;
			float reduction = effectiveDef / (effectiveDef + k);
			damage *= 1f - reduction;

			// [6] 피해 감소 — 받는 피해 감소에 공격 종류 · 공격자 등급별 감소를 더하고 상한을 건다.
			float damageReduction = t.GetStat(Stat.Stat_DamageReduction);
			if (attacker.MonsterType == MonsterType.Elite || attacker.MonsterType == MonsterType.Boss)
			{
				damageReduction += t.GetStat(Stat.Stat_EliteBossDamageReduction);
			}
			else if (attacker.MonsterType == MonsterType.Normal)
			{
				damageReduction += t.GetStat(Stat.Stat_NormalMonsterDamageReduction);
			}

			if (isProjectile == true)
			{
				damageReduction += t.GetStat(Stat.Stat_ProjectileDamageReduction);
			}

			if (isPeriodic == true)
			{
				damageReduction += t.GetStat(Stat.Stat_PeriodicDamageReduction);
			}

			if (damageReduction > MAX_DAMAGE_REDUCTION)
			{
				damageReduction = MAX_DAMAGE_REDUCTION;
			}

			damage *= 1f - damageReduction;

			// [7] 받는 피해량
			damage *= 1f + t.GetStat(Stat.Stat_DamageTakenAmp);

			// [8] 최종 증폭 — 보너스와 독립된 곱연산 레이어
			damage *= 1f + a.GetStat(Stat.Stat_FinalDamageAmp);

			if (damage < 0f)
			{
				damage = 0f;
			}

			r.Damage = Mathf.RoundToInt(damage);

			// [9] 흡혈 — OnHitTrigger 가 TRUE 인 효과만
			if (triggersOnHit == true)
			{
				r.LifeOnHit = a.GetStat(Stat.Stat_LifeOnHit);
			}

			return r;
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
