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
					ISkillTriggered triggered = behavior as ISkillTriggered;
					if (triggered != null)
					{
						triggered.SetTrigger(hasOrigin, origin);
					}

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
		public static void RunEffect(EDT.Skill skillId, SkillEffect effectId, UnitBase caster, List<UnitBase> targets, float damageScale)
		{
			if (caster == null || caster.IsDead == true)
			{
				return;
			}

			SkillEffectApplier.Apply(effectId, caster, skillId, targets, 0, damageScale: (damageScale > 0f) ? damageScale : 1f);
		}

		// 좌표 고정 효과의 발동 — 시전 시점 대상 스냅샷을 버리고, 지금 그 좌표 반경 안에 있는 적만 때린다.
		// 반경은 스킬의 ScanParam 이다 (좌표 고정형에서 ScanParam 은 대상 수가 아니라 피격 반경).
		// 직선 탐색 스킬은 lineDir 이 실려 온다 — center 에서 그 방향으로 시전 때와 같은 직선을 다시 친다.
		public static void RunEffectAt(EDT.Skill skillId, SkillEffect effectId, UnitBase caster, Vector2 center, Vector2 lineDir, float damageScale)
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
			bool isLine = lineDir != Vector2.zero;
			List<UnitBase> hit;
			if (isLine == true)
			{
				hit = TargetResolver.ScanByType(SkillScanTypes.Line, row.ApplyTarget, row.ScanRange, row.ScanParam, caster,
					useOverride: true, centerOverride: center, facingOverride: lineDir);
			}
			else
			{
				hit = TargetResolver.ScanByType(SkillScanTypes.Circle, row.ApplyTarget, row.ScanParam, 0f, caster,
					useOverride: true, centerOverride: center, facingOverride: Vector2.right);
			}

			SkillEffectApplier.Apply(effectId, caster, skillId, hit, 0, hasCenter: true, center: center,
				damageScale: (damageScale > 0f) ? damageScale : 1f,
				centerScale: (row.Form == AttackForm.Area || isLine == true) ? resolved.Module.SizeScale : 1f,
				centerAngle: (isLine == true) ? Mathf.Atan2(lineDir.y, lineDir.x) * Mathf.Rad2Deg : 0f);
		}

		// 코드 스킬이 고른 자리에 좌표 고정(Location) 효과를 예약한다 — 장판 틱(HitCount · HitInterval)도 그대로 따른다.
		// lineDir 이 있으면 center 에서 그 방향으로 스킬의 직선(길이 ScanRange · 폭 ScanParam)을, 없으면 반경 ScanParam 원형을 친다.
		public static void ScheduleGroundAt(EDT.Skill skillId, UnitBase caster, Vector2 center, Vector2 lineDir, float damageScale)
		{
			if (caster == null || caster.IsDead == true || caster.SkillContainer == null)
			{
				return;
			}

			ResolvedSkill resolved = caster.Resolve(skillId);
			if (resolved == null || resolved.IsValid == false)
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

				scheduleGroundTicks(resolved, caster, effect, 0f, center, lineDir, damageScale);
			}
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

			SkillRuntime rt = caster.SkillContainer.GetRuntime(resolved.Id);
			float actionTime = (rt != null) ? rt.GetActionTime(useSpeed) : 0f;

			// 광선 — 시전자에서 조준한 적 쪽으로 즉시 직선을 긋는다. 갈래·꺾임이 있어 탐색을 직접 한다 (스킬성장 설계 3.4·12.4).
			if (row.Form == AttackForm.Beam && row.ScanType == SkillScanTypes.Line)
			{
				fireBeams(resolved, caster, extraDelay, actionTime);
				return;
			}

			// scanned 는 TargetResolver 내부 버퍼(또는 호출자 버퍼) 직참조 — ScheduleEffect 가 즉시 복사해 스냅샷을 만든다.
			// 탐색 없이 적을 대상으로 하는 스킬은 유발한 타격에 맞은 적을 그대로 쓴다.
			List<UnitBase> found;
			bool isJump = row.ScanType == SkillScanTypes.Jump;
			if (isJump == true)
			{
				// 전이는 발동시킨 적이 있어야 튄다 — 조건 발동형 전용이다.
				if (hasOrigin == false)
				{
					return;
				}

				found = TargetResolver.ScanJump(row.ApplyTarget, row.ScanRange, row.ScanParam, caster, origin);
			}
			else if (victims != null && row.ScanType == SkillScanTypes.None && row.ApplyTarget == SkillApplyTarget.Enemy)
			{
				found = victims;
			}
			else
			{
				found = TargetResolver.ScanByType(row.ScanType, row.ApplyTarget, row.ScanRange, row.ScanParam, caster);
			}

			// 지연 0 예약은 그 자리에서 발동해 탐색 버퍼를 덮어쓸 수 있다 — 아래에서 여러 번 쓰므로 사본으로 옮긴다.
			List<UnitBase> scanned = rentScanList();
			scanned.AddRange(found);
			AttackModule module = resolved.Module;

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

			// 직선을 베는 스킬의 좌표 고정 효과는 시전한 그 직선 자리에서 터진다 (땅 갈라짐) — 한 점이 아니라 시전 자리와 방향을 못 박는다.
			Vector2 lineDir = Vector2.zero;
			if (row.ScanType == SkillScanTypes.Line)
			{
				hasCenter = true;
				center = caster.ScanOrigin;
				lineDir = getFacing(caster).normalized;
			}

			// 캐스팅형은 대상 스냅샷을 쓰지 않는다 — 선딜 동안 회피가 성립해야 한다 (발동 시점 재탐색).
			bool rescanAtFire = (row.CastingType == SkillCastingTypes.Casting);

			if (isJump == true)
			{
				playJump(origin, scanned, extraDelay, module.echo, LightningVfx.DEFAULT_COLOR);
			}
			else if (caster is SummonUnit summon && summon.LightningColor.a > 0f)
			{
				playJump(caster.HitCenter, scanned, extraDelay, module.echo, summon.LightningColor);
			}

			// 일반 효과를 먼저 예약한다. 좌표 고정·재탐색 예약은 지연이 0이면 그 자리에서 발동하면서
			// TargetResolver 를 다시 부른다.
			bool waveFired = false;
			for (int i = 0; i < resolved.Effects.Count; i++)
			{
				Table_SkillEffect.Row effect = resolved.Effects[i];
				if (effect.EffectOrigin == SkillEffectOrigin.Location || rescanAtFire == true)
				{
					continue;
				}

				float delay = extraDelay + actionTime * effect.EffectTime;
				caster.SkillContainer.ScheduleEffect(delay, resolved.Id, effect.ID, scanned);

				if (row.Form == AttackForm.Area)
				{
					scheduleEchoes(caster, resolved.Id, effect.ID, scanned, delay, module, 1f);
				}

				if (row.Form == AttackForm.Strike)
				{
					scheduleStrikeModules(resolved, caster, effect, scanned, delay, ref waveFired);
				}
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
			if (hasCenter == true)
			{
				for (int i = 0; i < resolved.Effects.Count; i++)
				{
					Table_SkillEffect.Row effect = resolved.Effects[i];
					if (effect.EffectOrigin != SkillEffectOrigin.Location)
					{
						continue;
					}

					float delay = extraDelay + actionTime * effect.EffectTime;
					caster.SkillContainer.SetCastCenter(center);
					scheduleGroundTicks(resolved, caster, effect, delay, center, lineDir, 1f);

					// 룬 메아리 — 같은 자리에서 늦게 약하게 한 번 더 터진다 (스킬성장 설계 12.4). 장판이면 장판째 한 번 더.
					for (int k = 1; k <= module.echo; k++)
					{
						scheduleGroundTicks(resolved, caster, effect, delay + k * SkillConstants.ECHO_DELAY, center, lineDir, module.EchoRate);
					}
				}
			}

			returnScanList(scanned);
		}

		// 번개 줄기 연출 — 맞은 적(번개 전이)이나 정령에서 맞을 적마다 긋는다. 메아리는 같은 줄을 늦게 다시 긋는다.
		static void playJump(Vector2 origin, List<UnitBase> targets, float delay, int echo, Color color)
		{
			for (int i = 0; i < targets.Count; i++)
			{
				for (int k = 0; k <= echo; k++)
				{
					LightningVfx.Instance.Play(origin, targets[i], delay + k * SkillConstants.ECHO_DELAY, color);
				}
			}
		}

		// 탐색 결과 사본 풀 — scheduleEffects 는 온히트 발동으로 재진입하므로 하나를 공유하지 않는다.
		static readonly Stack<List<UnitBase>> _scanPool = new Stack<List<UnitBase>>(4);

		// 타격 형태의 룬 모듈 — 같은 대상에게 잔상 타격이 뒤따르고, 메아리는 늦게 약하게 한 번 더, 검기는 첫 피해 효과와 같은 순간에 나간다 (스킬성장 설계 12.4).
		// 효과를 직접 내는 코드 스킬(절단 · 성광)도 효과를 낸 뒤 delay 0 으로 불러 같은 모듈을 받는다.
		public static void ScheduleStrikeModules(ResolvedSkill resolved, UnitBase caster, Table_SkillEffect.Row effect, List<UnitBase> targets, ref bool waveFired)
		{
			scheduleStrikeModules(resolved, caster, effect, targets, 0f, ref waveFired);
		}

		static void scheduleStrikeModules(ResolvedSkill resolved, UnitBase caster, Table_SkillEffect.Row effect, List<UnitBase> targets, float delay, ref bool waveFired)
		{
			AttackModule module = resolved.Module;
			for (int k = 1; k <= module.count; k++)
			{
				caster.SkillContainer.ScheduleEffect(delay + k * SkillConstants.AFTERIMAGE_INTERVAL, resolved.Id, effect.ID, targets);
			}

			scheduleEchoes(caster, resolved.Id, effect.ID, targets, delay, module, 1f);

			if (module.wave > 0f && effect.EffectType == SkillEffectTypes.Damage && waveFired == false)
			{
				waveFired = true;
				caster.SkillContainer.ScheduleEffect(delay, resolved.Id, SkillConstants.WAVE_EFFECT, targets);
			}
		}

		// 룬 메아리 — 같은 대상에게 늦게 약하게 한 번 더 (스킬성장 설계 12.4). 공명석 각성이면 맞은 적 주변으로 퍼진다.
		static void scheduleEchoes(UnitBase caster, EDT.Skill skillId, SkillEffect effectId, List<UnitBase> targets, float delay, in AttackModule module, float damageScale)
		{
			if (module.echo <= 0)
			{
				return;
			}

			List<UnitBase> echoTargets = (module.echoSpread > 0f) ? spreadTargets(targets, caster, module.echoSpread) : targets;
			for (int k = 1; k <= module.echo; k++)
			{
				caster.SkillContainer.ScheduleEffect(delay + k * SkillConstants.ECHO_DELAY, skillId, effectId, echoTargets, damageScale * module.EchoRate);
			}

			if (echoTargets != targets)
			{
				returnScanList(echoTargets);
			}
		}

		// 대상들과, 각 대상 주변 radius 안의 적 — 빌려 준 목록이므로 쓴 뒤 returnScanList 로 돌려준다.
		static List<UnitBase> spreadTargets(List<UnitBase> targets, UnitBase caster, float radius)
		{
			List<UnitBase> result = rentScanList();
			result.AddRange(targets);
			for (int i = 0; i < targets.Count; i++)
			{
				if (targets[i] == null)
				{
					continue;
				}

				List<UnitBase> near = TargetResolver.ScanByType(SkillScanTypes.Circle, SkillApplyTarget.Enemy, radius, 0f, caster,
					useOverride: true, centerOverride: targets[i].HitCenter, facingOverride: Vector2.right);
				for (int j = 0; j < near.Count; j++)
				{
					if (result.Contains(near[j]) == false)
					{
						result.Add(near[j]);
					}
				}
			}

			return result;
		}

		static List<UnitBase> rentScanList()
		{
			if (_scanPool.Count > 0)
			{
				return _scanPool.Pop();
			}

			return new List<UnitBase>(16);
		}

		static void returnScanList(List<UnitBase> list)
		{
			list.Clear();
			_scanPool.Push(list);
		}

		// ── 광선 ──────────────────────────────────────────────────────

		// 광선 한 줄의 대상 — TargetResolver 버퍼는 다음 탐색에 덮어써지므로 줄마다 옮겨 담는다.
		static List<UnitBase> _beamHits;

		// 갈래가 다시 맞히지 않을 대상 — 이 광선 다발이 이미 맞힌 적.
		static List<UnitBase> _beamHitAll;

		// 레이저 평타가 적중하는 도중에 특수기 광선이 끼어들 수 있다 — 발사마다 목록을 새로 빌리고 끝나면 되돌린다.
		static void fireBeams(ResolvedSkill resolved, UnitBase caster, float extraDelay, float actionTime)
		{
			List<UnitBase> outerHits = _beamHits;
			List<UnitBase> outerHitAll = _beamHitAll;
			_beamHits = rentScanList();
			_beamHitAll = rentScanList();

			fireBeamLines(resolved, caster, extraDelay, actionTime);

			returnScanList(_beamHits);
			returnScanList(_beamHitAll);
			_beamHits = outerHits;
			_beamHitAll = outerHitAll;
		}

		// 조준 → 본 줄 + 다중 발사 갈래. 모든 줄은 직선 위 적 전부를 1회씩 때린다.
		static void fireBeamLines(ResolvedSkill resolved, UnitBase caster, float extraDelay, float actionTime)
		{
			Table_Skill.Row row = resolved.Row;
			AttackModule module = resolved.Module;
			Vector2 origin = caster.ScanOrigin;

			// 사거리 안 가장 가까운 적을 조준한다. 없으면 바라보는 방향으로 쏜다.
			List<UnitBase> nearest = TargetResolver.ScanByType(SkillScanTypes.Target, row.ApplyTarget, row.ScanRange, 1f, caster);
			UnitBase aim = (nearest.Count > 0) ? nearest[0] : null;
			Vector2 dir = (aim != null) ? aim.HitCenter - origin : getFacing(caster);
			dir = (dir.sqrMagnitude > 1e-6f) ? dir.normalized : Vector2.right;

			// 시전자에게 거는 효과(버프 등)는 갈래·꺾임마다 반복하지 않는다 — 한 번만.
			for (int i = 0; i < resolved.Effects.Count; i++)
			{
				Table_SkillEffect.Row effect = resolved.Effects[i];
				if (isSelfEffect(effect) == true)
				{
					caster.SkillContainer.ScheduleEffect(extraDelay + actionTime * effect.EffectTime, resolved.Id, effect.ID, _beamHits);
				}
			}

			int lines = 1 + module.count;
			float half = (lines - 1) * 0.5f;
			for (int i = 0; i < lines; i++)
			{
				float angle = (i - half) * SkillConstants.MODULE_SPREAD_ANGLE;
				Vector2 lineDir = (angle != 0f) ? (Vector2)(Quaternion.Euler(0f, 0f, angle) * dir) : dir;
				fireLine(resolved, caster, origin, lineDir, row.ScanRange, extraDelay, actionTime, module);
			}
		}

		// 한 줄 — 직선 위 적 중 이 광선 다발이 아직 맞히지 않은 적에게 효과를 예약한다.
		static void fireLine(ResolvedSkill resolved, UnitBase caster, Vector2 start, Vector2 dir, float length, float extraDelay, float actionTime, in AttackModule module)
		{
			Table_Skill.Row row = resolved.Row;
			float z = caster.transform.position.z;
			List<UnitBase> scanned = TargetResolver.ScanByType(SkillScanTypes.Line, row.ApplyTarget, length, row.ScanParam, caster,
				useOverride: true, centerOverride: start, facingOverride: dir);

			_beamHits.Clear();
			for (int i = 0; i < scanned.Count; i++)
			{
				if (_beamHitAll.Contains(scanned[i]) == false)
				{
					_beamHits.Add(scanned[i]);
				}
			}

			playBeam(start, start + dir * length, row.ScanParam, z, module);
			scheduleBeamEffects(resolved, caster, extraDelay, actionTime, module, 1f);
			for (int i = 0; i < _beamHits.Count; i++)
			{
				_beamHitAll.Add(_beamHits[i]);
			}
		}

		// 한 줄의 연출 — 메아리가 있으면 같은 줄을 늦게 가늘게 다시 긋는다.
		static void playBeam(Vector2 start, Vector2 end, float width, float z, in AttackModule module)
		{
			BeamVfx.Instance.Play(start, end, width, z);
			for (int k = 1; k <= module.echo; k++)
			{
				BeamVfx.Instance.Play(start, end, width * SkillConstants.ECHO_DAMAGE_RATE, z, k * SkillConstants.ECHO_DELAY);
			}
		}

		// 맞힌 적에게 효과를 예약한다. 메아리는 약하게 늦게 한 번 더.
		static void scheduleBeamEffects(ResolvedSkill resolved, UnitBase caster, float extraDelay, float actionTime, in AttackModule module, float damageScale)
		{
			if (_beamHits.Count == 0)
			{
				return;
			}

			for (int i = 0; i < resolved.Effects.Count; i++)
			{
				Table_SkillEffect.Row effect = resolved.Effects[i];
				if (isSelfEffect(effect) == true)
				{
					continue;
				}

				float delay = extraDelay + actionTime * effect.EffectTime;
				caster.SkillContainer.ScheduleEffect(delay, resolved.Id, effect.ID, _beamHits, damageScale);
				scheduleEchoes(caster, resolved.Id, effect.ID, _beamHits, delay, module, damageScale);
			}
		}

		// 좌표 고정 효과를 예약한다. 다단히트 피해면 장판 — 틱마다 그 자리를 다시 탐색한다 (룬 잔향의 바닥).
		// 첫 틱은 delay 에, 이후는 HitInterval 간격으로 HitCount 번까지.
		// 피해가 아닌 좌표 고정 효과(장판 위 표식)는 같은 스킬의 장판 피해 틱을 따른다.
		// 유지 시간이 있는 평타 재타격은 균열 — 유지 시간 동안 시전 때 공속의 평타 주기마다 친다.
		static void scheduleGroundTicks(ResolvedSkill resolved, UnitBase caster, Table_SkillEffect.Row effect, float delay, Vector2 center, Vector2 lineDir, float damageScale)
		{
			int ticks = 1;
			float interval = 0f;
			NormalAttackParams np;
			if (effect.EffectType == SkillEffectTypes.NormalAttack && SkillEffectParams.TryParseNormalAttack(effect, out np) == true && np.Duration > 0f)
			{
				interval = caster.SkillContainer.GetBasicAttackCycle();
				if (interval > 0f)
				{
					ticks = Mathf.Max(1, Mathf.CeilToInt(np.Duration / interval));
				}
			}
			else
			{
				Table_SkillEffect.Row pattern = (effect.EffectType == SkillEffectTypes.Damage) ? effect : findGroundDamage(resolved);
				DamageParams p;
				if (pattern != null && SkillEffectParams.TryParseDamage(pattern, out p) == true && p.HitCount > 1 && p.HitInterval > 0f)
				{
					ticks = p.HitCount;
					interval = p.HitInterval * SkillEffectApplier.GetTickIntervalScale(caster, resolved.Id);
				}
			}

			for (int t = 0; t < ticks; t++)
			{
				caster.SkillContainer.ScheduleEffect(delay + t * interval, resolved.Id, effect.ID, null, center, lineDir, damageScale);
			}
		}

		// 스킬의 첫 좌표 고정 피해 효과 — 없으면 null.
		static Table_SkillEffect.Row findGroundDamage(ResolvedSkill resolved)
		{
			for (int i = 0; i < resolved.Effects.Count; i++)
			{
				Table_SkillEffect.Row effect = resolved.Effects[i];
				if (effect.EffectOrigin == SkillEffectOrigin.Location && effect.EffectType == SkillEffectTypes.Damage)
				{
					return effect;
				}
			}

			return null;
		}

		static bool isSelfEffect(Table_SkillEffect.Row effect)
		{
			return effect.EffectOrigin == SkillEffectOrigin.Caster || effect.EffectOrigin == SkillEffectOrigin.Owner;
		}

		static Vector2 getFacing(UnitBase caster)
		{
			if (caster.Mover != null && caster.Mover.Facing.sqrMagnitude > 1e-6f)
			{
				return caster.Mover.Facing;
			}

			return Vector2.right;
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
