using System.Collections.Generic;
using UnityEngine;
using EDT;
using ProjectOne.Skill;
using ProjectOne.Map;

namespace ProjectOne.Unit.AI
{
	// 우선순위 스킬 셀렉터 — 보유 순서대로, 스킬의 실제 ScanType 범위(facing 기준) 안에 적이 있고
	// 쿨다운이 아니면 시전. 첫 성공에서 멈추고, 모두 실패하면 기본공격으로 폴백.
	// 쿨/차단/생존 가드는 SkillContainer.TryCast 에 위임.
	public static class SkillSelector
	{
		public static void Select(UnitBase self, bool castSpecial)
		{
			SkillContainer sc = self.SkillContainer;
			if (sc == null)
			{
				return;
			}

			// 히어로는 평타 사거리 안에 적이 있을 때만 스킬을 쓴다 — 사거리 긴 스킬이 평타 없이 혼자 나가지 않게
			// 단, 접근 스킬(돌진 등)은 평타 사거리 밖에서도 자기 사거리 안에 적이 있으면 쓴다
			bool approachOnly = self.GetUnitType() == UnitType.Hero && HasEnemyInBasicRange(self, sc) == false;

			// 플레이어가 직접 이동 중이면 접근 스킬(이동기)은 쓰지 않는다 — 조작 방향과 충돌하지 않게
			Hero hero = self as Hero;
			bool manualMoving = hero != null && hero.IsManualMoving == true;

			IReadOnlyList<EDT.Skill> all = sc.GetAll();
			for (int i = 0; i < all.Count; i++)
			{
				bool isApproach = SkillBehaviorRegistry.IsApproachSkill(all[i]);
				if (approachOnly == true && isApproach == false)
				{
					continue;
				}

				if (manualMoving == true && isApproach == true)
				{
					continue;
				}

				if (CanCastNow(self, sc, all[i], castSpecial) == true && sc.TryCast(all[i]) == true)
				{
					return;
				}
			}

			TryBasicAttack(self, sc);
		}

		// HUD 버튼에 올라가는 스킬 — 각인했으면 각인 액티브, 아니면 장비 스킬. 없으면 None.
		// 각인한 뒤의 장비 스킬은 버튼에서 내려와 다른 스킬처럼 자동으로 나간다.
		public static EDT.Skill FindButtonSkill(UnitBase self)
		{
			Hero hero = self as Hero;
			if (hero == null || hero.SkillContainer == null)
			{
				return EDT.Skill.None;
			}

			if (hero.Engrave.Skill != EDT.Skill.None)
			{
				return hero.Engrave.Skill;
			}

			IReadOnlyList<EDT.Skill> all = hero.SkillContainer.GetAll();
			for (int i = 0; i < all.Count; i++)
			{
				Table_Skill.Row row = Table_Skill.Get(all[i]);
				if (row != null && row.SkillCategory == SkillCategoryTypes.Ultimate)
				{
					return all[i];
				}
			}

			return EDT.Skill.None;
		}

		// 궁극기 자동 시전 — 자동 사용이 켜진 히어로 AI 가 부른다. 시전했으면 true.
		// 다른 스킬과 같은 전투 판정(평타 사거리 안에 적)을 쓰고, 탐색 범위가 있는 궁극기는 그 범위 안에도 적이 있어야 쓴다.
		// 탐색 범위가 없는 궁극기(ScanType None — 자기 강화·소환 등)는 전투 판정만 본다.
		public static bool TryCastUltimate(UnitBase self)
		{
			SkillContainer sc = self.SkillContainer;
			if (sc == null || HasEnemyInBasicRange(self, sc) == false)
			{
				return false;
			}

			EDT.Skill id = FindButtonSkill(self);
			ResolvedSkill resolved = self.Resolve(id);
			if (resolved == null || resolved.IsValid == false
				|| SkillContainer.IsDirectCastable(resolved.Row.CastingType) == false || sc.IsOnCooldown(id) == true)
			{
				return false;
			}

			if (resolved.Row.ScanType != SkillScanTypes.None && HasEnemyInRange(self, resolved.Row) == false)
			{
				return false;
			}

			return sc.TryCast(id);
		}

		// 순서가 정해진 행동 1개를 시도한다 — 보스가 페이즈 행동 순서를 쓸 때 이 경로를 탄다.
		// SelectFrom 과 달리 평타도 순서의 한 칸이고, 차례가 아닌 스킬로 폴백하지 않는다(쿨다운이면 기다린다).
		// invalid 는 이 스킬을 영영 쓸 수 없다는 뜻이다(미등록·조건 발동형 등) — 호출자가 건너뛰어 교착을 막는다.
		public static bool TryCastExact(UnitBase self, EDT.Skill id, out bool invalid)
		{
			invalid = false;

			SkillContainer sc = self.SkillContainer;
			if (sc == null)
			{
				return false;
			}

			ResolvedSkill resolved = self.Resolve(id);
			if (resolved == null || resolved.IsValid == false || sc.GetRuntime(id) == null)
			{
				invalid = true;
				return false;
			}

			Table_Skill.Row row = resolved.Row;
			if (SkillContainer.IsDirectCastable(row.CastingType) == false)
			{
				invalid = true;
				return false;
			}

			if (sc.IsOnCooldown(id) == true || HasEnemyInRange(self, row) == false)
			{
				return false;
			}

			return sc.TryCast(id);
		}

		// 스킬의 사거리(리졸브 결과 ScanRange). 행이 없으면 -1.
		public static float GetRange(UnitBase self, EDT.Skill id)
		{
			ResolvedSkill resolved = self.Resolve(id);
			if (resolved == null || resolved.IsValid == false)
			{
				return -1f;
			}

			return resolved.Row.ScanRange;
		}

		// 스킬 1개가 지금 시전 가능한 상태인가 — 실제 시전(TryCast)은 호출자가 한다.
		// 쿨/차단/생존 가드는 TryCast 가 다시 보므로 여기서는 선별만 한다.
		private static bool CanCastNow(UnitBase self, SkillContainer sc, EDT.Skill id, bool castSpecial)
		{
			// 사거리·탐색 형태는 모디파이어 대상이므로 리졸브 결과로 판단해야 한다.
			ResolvedSkill resolved = self.Resolve(id);
			if (resolved == null || resolved.IsValid == false)
			{
				return false;
			}

			Table_Skill.Row row = resolved.Row;

			// 평타는 폴백용으로 보류, 조건 발동형·상시형은 직접 시전 대상 아님
			if (row.SkillCategory == SkillCategoryTypes.Normal)
			{
				return false;
			}

			if (SkillContainer.IsDirectCastable(row.CastingType) == false)
			{
				return false;
			}

			// 고유(Special) 스킬·HUD 버튼 스킬은 수동 (castSpecial=true 인 PVP 등만 자동)
			bool isUltimate = row.SkillCategory == SkillCategoryTypes.Ultimate;
			if ((sc.IsSpecial(id) == true || (isUltimate == true && id == FindButtonSkill(self))) && castSpecial == false)
			{
				return false;
			}

			if (sc.IsOnCooldown(id) == true)
			{
				return false;
			}

			// 버튼에서 내려온 장비 스킬 중 자기 강화형은 탐색 범위가 없다 — 전투 판정(평타 사거리 안에 적)은 Select 가 이미 했다.
			if (isUltimate == true && row.ScanType == SkillScanTypes.None)
			{
				return true;
			}

			return HasEnemyInRange(self, row);
		}

		// 폴백 — 기본 공격 (범위 내 적이 있을 때만). 시전했으면 true.
		private static bool TryBasicAttack(UnitBase self, SkillContainer sc)
		{
			EDT.Skill basic = sc.GetBasicAttack();
			if (basic == EDT.Skill.None)
			{
				return false;
			}

			ResolvedSkill basicResolved = self.Resolve(basic);
			if (basicResolved == null || basicResolved.IsValid == false || sc.IsOnCooldown(basic) == true)
			{
				return false;
			}

			if (HasEnemyInRange(self, basicResolved.Row) == false)
			{
				return false;
			}

			return sc.TryCast(basic);
		}

		// 평타 사거리 안에 적이 있는가 — 평타가 없으면 false
		private static bool HasEnemyInBasicRange(UnitBase self, SkillContainer sc)
		{
			EDT.Skill basic = sc.GetBasicAttack();
			if (basic == EDT.Skill.None)
			{
				return false;
			}

			ResolvedSkill basicResolved = self.Resolve(basic);
			if (basicResolved == null || basicResolved.IsValid == false)
			{
				return false;
			}

			return HasEnemyInRange(self, basicResolved.Row);
		}

		// 스킬의 실제 ScanType 범위(caster.Facing 기준) 안에 시전 가능한 적이 1명 이상 있는지 — SkillExecutor 와 동일 경로.
		// 발사체 스킬이면 경로상 차단 벽이 없는(시야 확보된) 적이 1명이라도 있어야 한다(벽에 대고 헛스킬 방지).
		private static bool HasEnemyInRange(UnitBase self, Table_Skill.Row row)
		{
			// 적 존재 여부만 보므로 row.ApplyTarget 이 아니라 Enemy 고정이다 — 지원 스킬이 생기면 재검토한다.
			List<UnitBase> enemies = TargetResolver.ScanByType(row.ScanType, SkillApplyTarget.Enemy, row.ScanRange, row.ScanParam, self);
			if (enemies.Count == 0)
			{
				return false;
			}

			// 발사체 스킬이 아니거나 맵이 없으면 범위 내 적 존재만으로 시전 가능
			if (IsProjectileSkill(row) == false || MapManager.HasInstance == false)
			{
				return true;
			}

			// enemies 는 TargetResolver 내부 버퍼 직참조 — 이 루프 중 다른 ScanByType 호출 없음(HasLineOfSight 는 맵 질의)
			Vector2 from = self.HitCenter;
			for (int i = 0; i < enemies.Count; i++)
			{
				if (MapManager.Instance.HasLineOfSight(from, enemies[i].HitCenter) == true)
				{
					return true;
				}
			}

			return false;
		}

		// 효과 슬롯 중 하나라도 Projectile 이면 발사체 스킬 (MonsterApproachBehavior 의 정지/접근 판정에서도 사용)
		internal static bool IsProjectileSkill(Table_Skill.Row row)
		{
			return IsProjectileEffect(row.EffectID_01) || IsProjectileEffect(row.EffectID_02);
		}

		private static bool IsProjectileEffect(SkillEffect id)
		{
			if (id == SkillEffect.None)
			{
				return false;
			}

			Table_SkillEffect.Row row = Table_SkillEffect.Get(id);
			return row != null && row.EffectType == SkillEffectTypes.Projectile;
		}
	}
}
