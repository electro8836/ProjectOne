using System.Collections.Generic;
using UnityEngine;
using EDT;
using ProjectOne.Audio;
using ProjectOne.Event;
using ProjectOne.Unit;
using ProjectOne.Utils;

namespace ProjectOne.Skill
{
	// Table_Skill 행 한 개를 받아 CastingType 별로 발동 흐름을 분기하는 정적 디스패처.
	//
	// 탐색은 스킬이 한 번만 한다 (설계 5.1). 그 결과를 효과별 지연 예약에 스냅샷으로 실어 보낸다.
	// 지연은 코루틴이 아니라 SkillContainer.Tick 의 예약 큐로 처리한다 (동시 다수 스킬 부하 회피).
	public static class SkillExecutor
	{
		// useSpeed 는 호출자가 계산해 넘긴다 — 평타만 공속을 받고 나머지는 1.0 이다.
		public static void Execute(EDT.Skill id, UnitBase caster, float useSpeed)
		{
			Execute(id, caster, useSpeed, false, Vector2.zero);
		}

		// origin 은 이 시전을 유발한 대상의 위치다 (조건 발동형 전용).
		// 좌표 고정형(Location) 효과의 중심으로 쓴다 — 유발한 대상이 이미 죽었어도 좌표는 유효하다.
		// victims 는 이 시전을 유발한 타격에 맞은 대상이다 (콤보 발동 전용).
		// ScanType=None · ApplyTarget=Enemy 인 스킬은 탐색 대신 이 대상들에게 효과를 건다 (강타).
		public static void Execute(EDT.Skill id, UnitBase caster, float useSpeed, bool hasOrigin, Vector2 origin, List<UnitBase> victims = null)
		{
			if (caster == null || caster.IsDead == true)
			{
				return;
			}

			// 리졸브를 거친 사본을 쓴다 — 테이블 원본은 절대 읽고 쓰지 않는다 (설계 11.2).
			ResolvedSkill resolved = caster.Resolve(id);
			if (resolved == null || resolved.IsValid == false)
			{
				Debug.LogError($"[SkillExecutor] EDT.Skill 행 없음 — EDT.Skill:{id}");
				return;
			}

			// Replace 모디파이어가 스킬 자체를 교체했을 수 있다. 이후 경로는 교체된 ID 를 쓴다.
			id = resolved.Id;
			Table_Skill.Row row = resolved.Row;

			// 스킬 실행 시작 알림 — 모든 실행 경로의 단일 지점
			EventManager.Instance.Publish(new SkillCastEvent(caster, id));

			// 코드 스킬(behavior) 우선 — 등록된 스킬이면 SkillContainer 에 위임하고 테이블 효과는 읽지 않는다.
			// 단 캐스팅형은 즉시 시작하지 않고 캐스팅 흐름(선딜·취소)을 거친 뒤 시작한다.
			if (caster.SkillContainer != null && row.CastingType != SkillCastingTypes.Casting)
			{
				ISkillBehavior behavior = SkillBehaviorRegistry.Create(id);
				if (behavior != null)
				{
					caster.SkillContainer.BeginBehavior(id, behavior);
					return;
				}
			}

			if (row.CastingType == SkillCastingTypes.Casting)
			{
				// 캐스팅 — CastingParam(초) 만큼 차단한 뒤 효과가 나간다.
				// 캐스팅 시간은 공속의 영향을 받지 않는다 (설계 4.7).
				// 모션은 시전을 마친 뒤에 낸다 (SkillContainer.EndCasting) — 캐스팅 동안 시전 자세를
				// 유지하다가 종료 순간에 공격 모션이 나가야 하고, 취소되면 모션이 나가면 안 된다.
				caster.SkillContainer.BeginCasting(row.CastingParam, id, useSpeed);
				playSkillVfx(row, caster);
				scheduleEffects(resolved, caster, useSpeed, row.CastingParam, hasOrigin, origin, null);
				return;
			}

			playSkillPresentation(row, caster, useSpeed);
			scheduleEffects(resolved, caster, useSpeed, 0f, hasOrigin, origin, victims);
		}

		// Passive — 모션/딜레이/쿨타임 없이 효과만 상시 적용
		public static void ApplyPassive(EDT.Skill id, UnitBase caster)
		{
			if (caster == null || caster.IsDead == true)
			{
				return;
			}

			ResolvedSkill resolved = caster.Resolve(id);
			if (resolved == null || resolved.IsValid == false)
			{
				Debug.LogError($"[SkillExecutor] EDT.Skill 행 없음 — EDT.Skill:{id}");
				return;
			}

			scheduleEffects(resolved, caster, 1f, 0f, false, Vector2.zero, null);
		}

		// SkillContainer 예약 디스패치 진입점 — 효과 1개를 대상 스냅샷에 적용한다.
		public static void RunEffect(EDT.Skill skillId, SkillEffect effectId, UnitBase caster, List<UnitBase> targets)
		{
			if (caster == null || caster.IsDead == true)
			{
				return;
			}

			SkillEffectApplier.Apply(effectId, caster, skillId, targets, 0);
		}

		// 좌표 고정 효과의 발동 — 시전 시점 대상 스냅샷을 버리고, 지금 그 좌표 반경 안에 있는 적만 때린다.
		// 반경은 스킬의 ScanParam 이다 (좌표 고정형에서 ScanParam 은 대상 수가 아니라 피격 반경).
		public static void RunEffectAt(EDT.Skill skillId, SkillEffect effectId, UnitBase caster, Vector2 center)
		{
			if (caster == null || caster.IsDead == true)
			{
				return;
			}

			ResolvedSkill resolved = caster.Resolve(skillId);
			if (resolved == null || resolved.IsValid == false)
			{
				return;
			}

			Table_Skill.Row row = resolved.Row;
			List<UnitBase> hit = TargetResolver.ScanByType(SkillScanTypes.Circle, row.ApplyTarget, row.ScanParam, 0f, caster,
				useOverride: true, centerOverride: center, facingOverride: Vector2.right);

			SkillEffectApplier.Apply(effectId, caster, skillId, hit, 0, hasCenter: true, center: center);
		}

		// 발동 시점 재탐색 — 시전 시점의 대상 스냅샷을 버리고, 스킬의 ScanType/ScanRange/ScanParam 으로
		// 시전자 기준 범위를 다시 판정한다. 캐스팅 도중 벗어난 적은 빠지고 들어온 적은 포함된다.
		// 방향은 캐스팅 중 facing 잠금(BeginCasting)으로 시전 시작 시점 값이 그대로 유지된다.
		public static void RunEffectRescan(EDT.Skill skillId, SkillEffect effectId, UnitBase caster)
		{
			if (caster == null || caster.IsDead == true)
			{
				return;
			}

			ResolvedSkill resolved = caster.Resolve(skillId);
			if (resolved == null || resolved.IsValid == false)
			{
				return;
			}

			Table_Skill.Row row = resolved.Row;
			List<UnitBase> hit = TargetResolver.ScanByType(row.ScanType, row.ApplyTarget, row.ScanRange, row.ScanParam, caster);

			SkillEffectApplier.Apply(effectId, caster, skillId, hit, 0);
		}

		// ── 내부 ──────────────────────────────────────────────────────

		// 탐색 1회 → 효과별 지연 예약. extraDelay 는 캐스팅 시간처럼 사이클 앞에 붙는 고정 지연이다.
		//
		// 효과 목록은 리졸브 결과가 소유한다 — 테이블은 2슬롯이지만 Append 모디파이어로 늘어날 수 있다.
		static void scheduleEffects(ResolvedSkill resolved, UnitBase caster, float useSpeed, float extraDelay, bool hasOrigin, Vector2 origin, List<UnitBase> victims)
		{
			if (caster.SkillContainer == null)
			{
				return;
			}

			Table_Skill.Row row = resolved.Row;

			// scanned 는 TargetResolver 내부 버퍼(또는 호출자 버퍼) 직참조 — ScheduleEffect 가 즉시 복사해 스냅샷을 만든다.
			// 탐색 없이 적을 대상으로 하는 스킬은 유발한 타격에 맞은 적을 그대로 쓴다.
			List<UnitBase> scanned;
			if (victims != null && row.ScanType == SkillScanTypes.None && row.ApplyTarget == SkillApplyTarget.Enemy)
			{
				scanned = victims;
			}
			else
			{
				scanned = TargetResolver.ScanByType(row.ScanType, row.ApplyTarget, row.ScanRange, row.ScanParam, caster);
			}

			SkillRuntime rt = caster.SkillContainer.GetRuntime(resolved.Id);
			float actionTime = (rt != null) ? rt.GetActionTime(useSpeed) : 0f;

			// 좌표 고정형(Location) 효과는 시전 시점의 대상 위치에 못 박는다.
			//
			// 유발 대상이 지정됐으면(조건 발동형) 그 좌표를 그대로 쓴다 — 여기서 재탐색하면
			// 방금 그 타격으로 죽은 대상이 빠져 엉뚱한 적 위치에 터진다.
			// 지정이 없으면 scanned[0] 이 최근접이다 (Target 탐색만 가까운 순으로 정렬해 둔다).
			bool hasCenter = (hasOrigin == true || scanned.Count > 0);
			Vector2 center = Vector2.zero;
			if (hasOrigin == true)
			{
				center = origin;
			}
			else if (scanned.Count > 0)
			{
				center = scanned[0].HitCenter;
			}

			// 캐스팅형은 대상 스냅샷을 쓰지 않는다 — 선딜 동안 회피가 성립해야 한다 (발동 시점 재탐색).
			bool rescanAtFire = (row.CastingType == SkillCastingTypes.Casting);

			// 일반 효과를 먼저 예약한다. 좌표 고정·재탐색 예약은 지연이 0이면 그 자리에서 발동하면서
			// TargetResolver 를 다시 부르는데, scanned 는 그 내부 버퍼 직참조라 이미 덮어써진 뒤가 된다.
			for (int i = 0; i < resolved.Effects.Count; i++)
			{
				Table_SkillEffect.Row effect = resolved.Effects[i];
				if (effect.EffectOrigin == SkillEffectOrigin.Location || rescanAtFire == true)
				{
					continue;
				}

				float delay = extraDelay + actionTime * effect.EffectTime;
				caster.SkillContainer.ScheduleEffect(delay, resolved.Id, effect.ID, scanned);
			}

			// 재탐색 예약 — 좌표 고정 효과는 자기 경로가 따로 있으므로 제외한다.
			// 대상이 없어 좌표를 못 잡는 경우에도 재탐색은 성립하므로 hasCenter 검사보다 앞에 둔다.
			if (rescanAtFire == true)
			{
				for (int i = 0; i < resolved.Effects.Count; i++)
				{
					Table_SkillEffect.Row effect = resolved.Effects[i];
					if (effect.EffectOrigin == SkillEffectOrigin.Location)
					{
						continue;
					}

					float delay = extraDelay + actionTime * effect.EffectTime;
					caster.SkillContainer.ScheduleRescanEffect(delay, resolved.Id, effect.ID);
				}
			}

			// 대상이 없으면 좌표를 잡을 수 없다 — 좌표 고정 효과는 통째로 건너뛴다(헛시전).
			if (hasCenter == false)
			{
				return;
			}

			for (int i = 0; i < resolved.Effects.Count; i++)
			{
				Table_SkillEffect.Row effect = resolved.Effects[i];
				if (effect.EffectOrigin != SkillEffectOrigin.Location)
				{
					continue;
				}

				float delay = extraDelay + actionTime * effect.EffectTime;
				caster.SkillContainer.SetCastCenter(center);
				caster.SkillContainer.ScheduleEffect(delay, resolved.Id, effect.ID, null, center);
			}
		}

		// 장착한 평타의 휘두르기 모션만 낸다 — 평타 재타격을 쓰는 코드 스킬(돌진)이 공격 모양을 보이게 한다.
		public static void PlayBasicAttackMotion(UnitBase caster)
		{
			if (caster == null || caster.SkillContainer == null)
			{
				return;
			}

			EDT.Skill basic = caster.SkillContainer.GetBasicAttack();
			if (basic == EDT.Skill.None)
			{
				return;
			}

			ResolvedSkill resolved = caster.Resolve(basic);
			if (resolved == null || resolved.IsValid == false)
			{
				return;
			}

			float atkSpeed = (caster.Stats != null) ? caster.Stats.GetStat(Stat.Stat_AtkSpeed) : 1f;
			playAnim(resolved.Row, caster, atkSpeed);
		}

		// 시전 연출 — Replace 정책. 새 사이클이 시작되면 이전 것을 즉시 밀어낸다 (설계 4.8).
		static void playSkillPresentation(Table_Skill.Row row, UnitBase caster, float useSpeed)
		{
			playAnim(row, caster, useSpeed);
			playSkillVfx(row, caster);
		}

		// VFX/SFX 만 — 캐스팅형은 시전 시작에 이것만 내고 모션은 종료 시점으로 미룬다.
		static void playSkillVfx(Table_Skill.Row row, UnitBase caster)
		{
			if (string.IsNullOrEmpty(row.SkillVFX) == false)
			{
				// 충돌체 중심 기준 — 신규 스키마에 앵커 컬럼이 없어 항상 중심이다.
				Vector2 center = caster.HitCenter;
				Quaternion rotation = Quaternion.identity;

				if (row.SkillVFXFacing == true || row.SkillVFXOffset != 0f)
				{
					Vector2 facing = Vector2.right;
					if (caster.Mover != null && caster.Mover.Facing.sqrMagnitude > 1e-6f)
					{
						facing = caster.Mover.Facing;
					}

					if (row.SkillVFXFacing == true)
					{
						// 범위 판정(Scanner)·인디케이터와 같은 +X 기준 공식이다 — 셋의 방향이 어긋나지 않는다.
						float angle = Mathf.Atan2(facing.y, facing.x) * Mathf.Rad2Deg;
						rotation = Quaternion.Euler(0f, 0f, angle);
					}

					center += facing * row.SkillVFXOffset;
				}

				// 시전 위치에 한 번 터지고 끝난다 — 시전자에 부착하지 않아 따라다니지 않는다.
				Vector3 spawnPos = new Vector3(center.x, center.y, caster.transform.position.z);
				VFXManager.Instance.PlayOneShot(row.SkillVFX, spawnPos, rotation);
			}

			if (string.IsNullOrEmpty(row.SkillSFX) == false)
			{
				AudioManager.Instance.PlaySFX(row.SkillSFX);
			}
		}

		// AnimName 재생. 재생 속도는 공속에서 파생되며 클램프된다 (설계 4.2).
		static void playAnim(Table_Skill.Row row, UnitBase caster, float useSpeed)
		{
			if (string.IsNullOrEmpty(row.AnimName) == true)
			{
				return;
			}

			UnitAnimator anim = caster.GetComponent<UnitAnimator>();
			if (anim == null)
			{
				return;
			}

			// 무기 레이어(히어로)는 클립을 AnimLength 기준으로 만들고 공격 주기에 맞춰 늘이고 줄인다 —
			// 쿨타임 1초에 AnimLength 1초면 1배속, 쿨타임 0.5초면 2배속. 쿨타임이 바뀌어도 클립을 다시 만들 필요가 없다.
			// 몸·몬스터는 지금처럼 공속 배속(AttackSpeedMod)을 쓴다 — 무기 레이어가 없는 컨트롤러면 파라미터가 없어 무시된다.
			float weaponSpeed = useSpeed;
			if (row.Cooldown > 0f && row.AnimLength > 0f)
			{
				weaponSpeed = row.AnimLength / (row.Cooldown / useSpeed);
			}

			anim.SetWeaponAttackSpeed(weaponSpeed);
			anim.SetComboSteps(row.ComboSteps);
			anim.PlayMotion(row.AnimName);
		}
	}
}
