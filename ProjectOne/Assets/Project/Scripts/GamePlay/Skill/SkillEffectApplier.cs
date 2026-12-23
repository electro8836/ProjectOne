using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;
using ProjectOne.Summons;
using ProjectOne.Audio;
using ProjectOne.Combat;
using ProjectOne.Buff;
using ProjectOne.Event;
using ProjectOne.Projectile;
using ProjectOne.Unit;
using ProjectOne.Unit.Stats;
using ProjectOne.Utils;
using ProjectOne.RuneBooks;

namespace ProjectOne.Skill
{
	// SkillEffect 행 한 개를 대상 목록에 적용한다. 9종 EffectType 분기가 전부 여기 모여 있다.
	//
	// - 탐색은 이미 SkillExecutor 가 마쳤다. 여기서는 EffectOrigin 으로 "누구에게" 만 정한다.
	// - ChainEffectIDs 는 이 효과가 적중/성공했을 때만 연쇄한다 (설계 5.6).
	// - OnHitTrigger 가 TRUE 인 효과만 OnHit/OnCrit/흡혈을 발동시킨다 (설계 5.7).
	public static class SkillEffectApplier
	{
		// EffectOrigin 해석 결과를 담는 버퍼 — 재진입 시 덮어쓰지 않도록 Apply 중첩 깊이별로 나눠 쓴다.
		//
		// 연쇄(ChainEffectIDs)뿐 아니라 트리거 재진입도 중첩이다. OnCombo/OnHit/OnKill 스킬은 평타의
		// 데미지 처리 콜스택 안에서 동기로 Apply 까지 내려오는데, 이때 ChainEffectIDs 깊이는 다시 0 이다.
		// 슬롯을 연쇄 깊이로 잡으면 그 재진입이 상위 프레임의 대상 목록을 지워 버린다.
		static readonly List<List<UnitBase>> _originBuffers = new List<List<UnitBase>>();

		// 현재 실행 중인 Apply 의 중첩 깊이. Apply 진입에서 올리고 빠져나가면서 내린다.
		static int _originDepth;

		static List<UnitBase> rentOriginBuffer(int slot)
		{
			while (_originBuffers.Count <= slot)
			{
				_originBuffers.Add(new List<UnitBase>(8));
			}

			List<UnitBase> buffer = _originBuffers[slot];
			buffer.Clear();

			return buffer;
		}

		// depth 는 ChainEffectIDs 재귀 깊이다. 0에서 시작한다.
		// hasCenter/center 는 좌표 고정형(EffectOrigin=Location) 전용 — 연출을 대상마다가 아니라 그 좌표에서 1회 낸다.
		// buffOwner 는 버프가 부여한 효과일 때만 넘어온다 — StatChange 모디파이어 회수를 버프 수명에 맡긴다.
		// valueScale 은 버프가 전달하는 수치 배율이다 — StatChange 의 Value 에만 곱한다.
		// centerScale 은 좌표 고정형 연출의 크기 배율이다 — 룬이 범위를 키우면 폭발 그림도 함께 커진다.
		// centerAngle 은 좌표 고정형 연출의 방향(도)이다 — 직선을 따라 터지는 그림을 그 직선에 맞춘다.
		// damageScale 은 평타 재타격(NormalAttack)이 전달하는 피해 배율이다 — Damage 의 Ratio·FlatValue 에만 곱한다.
		public static void Apply(SkillEffect effectId, UnitBase caster, EDT.Skill skillId, List<UnitBase> scanned, int depth,
			bool hasCenter = false, Vector2 center = default(Vector2), BuffRuntime buffOwner = null, float valueScale = 1f, float damageScale = 1f,
			float centerScale = 1f, float centerAngle = 0f)
		{
			if (effectId == SkillEffect.None || caster == null)
			{
				return;
			}

			if (depth > SkillConstants.CHAIN_DEPTH_LIMIT)
			{
				Debug.LogError($"[SkillEffectApplier] 연쇄 깊이 초과 — Effect:{effectId} (순환 참조 의심)");
				return;
			}

			Table_SkillEffect.Row row = resolveRow(effectId, caster, skillId);
			if (row == null)
			{
				return;
			}

			// 한 칸 밀려 적은 데이터를 잡는 유일한 장치
			SkillParamCatalog.WarnUndefinedSlots(row);

			int slot = _originDepth;
			_originDepth++;
			try
			{
				List<UnitBase> targets = resolveOrigin(row.EffectOrigin, caster, scanned, slot);

				bool succeeded = false;
				switch (row.EffectType)
				{
					case SkillEffectTypes.Damage:
						succeeded = applyDamage(row, caster, skillId, targets, damageScale);
						break;
					case SkillEffectTypes.Heal:
						succeeded = applyHeal(row, caster, skillId, targets);
						break;
					case SkillEffectTypes.Buff:
						succeeded = applyBuff(row, caster, skillId, targets, damageScale);
						break;
					case SkillEffectTypes.StatChange:
						succeeded = applyStatChange(row, caster, skillId, targets, buffOwner, valueScale);
						break;
					case SkillEffectTypes.Projectile:
						// 발사체는 언제나 시전자 자리에서 나가고(EffectOrigin=Caster), 조준·유도 대상은 스킬이 탐색한 적이다.
						// 해석된 목록(Caster 면 시전자 자신)을 넘기면 유도탄이 시전자를 쫓아간다.
						succeeded = applyProjectile(row, caster, skillId, scanned);
						break;
					case SkillEffectTypes.Summon:
						succeeded = applySummon(row, caster, targets);
						break;
					case SkillEffectTypes.Force:
						succeeded = applyForce(row, caster, targets);
						break;
					case SkillEffectTypes.CooldownReduce:
						succeeded = applyCooldownReduce(row, caster);
						break;
					case SkillEffectTypes.BuffConsume:
						succeeded = applyBuffConsume(row, caster, skillId, targets, scanned);
						break;
					case SkillEffectTypes.Execute:
						succeeded = applyExecute(row, caster, skillId, targets);
						break;
					case SkillEffectTypes.BuffStack:
						succeeded = applyBuffStack(row, caster, skillId, targets);
						break;
					case SkillEffectTypes.NormalAttack:
						// 연쇄는 이 효과가 실제로 때린 대상에게 걸어야 해서 applyNormalAttack 이 직접 처리한다.
						// 여기서 succeeded 를 세우면 시전 시점 탐색 결과로 연쇄가 한 번 더 나간다.
						applyNormalAttack(row, caster, skillId, targets, depth, damageScale);
						break;
					case SkillEffectTypes.SkillGrant:
						succeeded = applySkillGrant(row, caster, skillId);
						break;
					case SkillEffectTypes.BuffCheck:
						succeeded = applyBuffCheck(row, caster);
						break;
					case SkillEffectTypes.Shield:
						succeeded = applyShield(row, targets);
						break;
					case SkillEffectTypes.SelfHurt:
						succeeded = applySelfHurt(row, caster, skillId, damageScale);
						break;
					case SkillEffectTypes.RepeatHit:
						succeeded = applyRepeatHit(caster, skillId, targets);
						break;
					case SkillEffectTypes.ManaRestore:
						succeeded = applyManaRestore(row, caster);
						break;
					case SkillEffectTypes.SpecialBoost:
						succeeded = applySpecialBoost(row, caster);
						break;
					case SkillEffectTypes.SwingArea:
						// 범위는 스윙을 시작할 때 SkillContainer 가 이미 걸었다 — 적용 시점에는 할 일이 없다.
						succeeded = true;
						break;
					case SkillEffectTypes.Cleanse:
						succeeded = applyCleanse(targets);
						break;
					default:
						Debug.LogError($"[SkillEffectApplier] 알 수 없는 EffectType — Effect:{row.ID} Type:{row.EffectType}");
						break;
				}

				// 타격 연출은 실제로 효과가 적용된 대상에만 나가야 한다.
				// applyDamage/applyForce 는 시전자를 건너뛰므로 연출도 같은 규칙을 따른다.
				// 반대로 자힐·자버프는 시전자가 정당한 대상이라 제외하면 안 된다.
				UnitBase vfxExcluded = null;
				if (row.EffectType == SkillEffectTypes.Damage || row.EffectType == SkillEffectTypes.Force)
				{
					vfxExcluded = caster;
				}

				playEffectPresentation(row, targets, vfxExcluded, hasCenter, center, centerScale, centerAngle);

				// 적중 개념이 없는 효과는 "성공"을 적중으로 간주한다 (설계 5.6).
				if (succeeded == true)
				{
					applyChain(row, caster, skillId, scanned, depth);
				}
			}
			finally
			{
				// 연쇄 자식은 스스로 다음 슬롯을 잡으므로, 반납은 연쇄까지 끝난 맨 마지막이어야 한다.
				// catch 는 두지 않는다 — 예외는 그대로 전파시키고 슬롯 반납만 보장한다.
				_originDepth--;
			}
		}

		// 지정한 위치를 중심으로 반경 안의 대상을 새로 탐색해 효과를 적용한다.
		// 투사체 착탄 폭발(Projectile.ExplodeRadius)이 쓰는 경로다 — 스킬의 탐색 결과와 무관하다.
		// 폭발 그림은 맞은 대상마다가 아니라 착탄점에서 한 번 낸다. sizeScale 은 커진 탄의 크기 배율로, 반경과 그림이 함께 커진다.
		public static void ApplyAtPosition(SkillEffect effectId, UnitBase caster, EDT.Skill skillId, Vector3 center, float radius,
			float damageScale = 1f, float sizeScale = 1f)
		{
			if (effectId == SkillEffect.None || caster == null)
			{
				return;
			}

			// 착탄은 적에게만 적용한다 — 탐색이 진영을 걸러 준다.
			List<UnitBase> scanned = TargetResolver.ScanByType(SkillScanTypes.Circle, SkillApplyTarget.Enemy, radius * sizeScale, 0f, caster,
				useOverride: true, centerOverride: new Vector2(center.x, center.y), facingOverride: Vector2.right);

			Apply(effectId, caster, skillId, scanned, 0, hasCenter: true, center: center, damageScale: damageScale, centerScale: sizeScale);
		}

		// 리졸브 사본에서 먼저 찾는다 — 모디파이어가 반영된 값을 써야 한다 (설계 11.1).
		// 연쇄(ChainEffectIDs)로 딸려온 효과는 스킬의 효과 목록에 없으므로 테이블로 폴백한다.
		static Table_SkillEffect.Row resolveRow(SkillEffect effectId, UnitBase caster, EDT.Skill skillId)
		{
			Table_SkillEffect.Row row = null;
			ResolvedSkill resolved = caster.Resolve(skillId);
			if (resolved != null)
			{
				row = resolved.FindEffect(effectId);
			}

			if (row == null)
			{
				row = Table_SkillEffect.Get(effectId);
			}

			if (row == null)
			{
				Debug.LogError($"[SkillEffectApplier] SkillEffect 행 없음 — Effect:{effectId}");
			}

			return row;
		}

		// ── 반복 예약 진입점 (SkillContainer 의 예약 큐가 호출) ────────
		//
		// 효과 전체(Apply)를 다시 돌리지 않는 이유 — 탐색·연쇄(ChainEffectIDs)·연출까지 반복된다.
		// 반복해야 하는 것은 "때리기 / 회복하기 / 쏘기" 뿐이다.

		// 다단히트의 2타 이후. 타격마다 치명타를 개별 판정한다 (설계 10.6).
		public static void RunDamageHit(SkillEffect effectId, UnitBase caster, EDT.Skill skillId, List<UnitBase> targets)
		{
			if (caster == null || caster.IsDead == true || targets == null)
			{
				return;
			}

			Table_SkillEffect.Row row = resolveRow(effectId, caster, skillId);
			if (row == null)
			{
				return;
			}

			DamageParams p;
			if (SkillEffectParams.TryParseDamage(row, out p) == false)
			{
				return;
			}

			bool swingHit = false;
			Vector2 swingOrigin = Vector2.zero;
			float nearestSqr = float.MaxValue;
			List<UnitBase> victims = rentVictimList();

			for (int i = 0; i < targets.Count; i++)
			{
				UnitBase target = targets[i];

				// 이미 죽은 대상의 남은 타격은 버린다 — 사망 판정이 중복된다.
				if (target == null || target.IsDead == true || target == caster)
				{
					continue;
				}

				if (dealDamage(caster, target, skillId, row, p) == true)
				{
					swingHit = true;
					victims.Add(target);
					Vector2 hitCenter = target.HitCenter;
					float sqr = (hitCenter - caster.HitCenter).sqrMagnitude;
					if (sqr < nearestSqr)
					{
						nearestSqr = sqr;
						swingOrigin = hitCenter;
					}
				}
			}

			// 루프 뒤로 targets 를 더 쓰지 않으므로 여기서 바로 통지해도 안전하다.
			if (swingHit == true)
			{
				notifyNormalHit(caster, skillId, swingOrigin, victims);
			}

			returnVictimList(victims);
		}

		// 지속 회복의 2틱 이후. 회복량은 매 틱 재계산한다(시전자 스탯이 변할 수 있다).
		public static void RunHealTick(SkillEffect effectId, UnitBase caster, EDT.Skill skillId, List<UnitBase> targets)
		{
			if (caster == null || caster.IsDead == true || targets == null)
			{
				return;
			}

			Table_SkillEffect.Row row = resolveRow(effectId, caster, skillId);
			if (row == null)
			{
				return;
			}

			HealParams p;
			if (SkillEffectParams.TryParseHeal(row, out p) == false)
			{
				return;
			}

			healOnce(caster, targets, p);
		}

		// 연속 발사의 2발 이후. shotIndex 는 부채꼴 각도를 유지하기 위한 회차다.
		// angleOffset · damageScale 은 사방 발사 방향과 메아리 배율이다 — 첫 발과 같은 값을 예약에 실어 보낸다.
		public static void RunProjectileShot(SkillEffect effectId, UnitBase caster, EDT.Skill skillId, List<UnitBase> targets, int shotIndex,
			float angleOffset, float damageScale, int swing)
		{
			if (caster == null || caster.IsDead == true)
			{
				return;
			}

			Table_SkillEffect.Row row = resolveRow(effectId, caster, skillId);
			if (row == null)
			{
				return;
			}

			ProjectileParams p;
			if (SkillEffectParams.TryParseProjectile(row, out p) == false)
			{
				return;
			}

			Table_Projectile.Row projectile = Table_Projectile.Get(p.RefID);
			if (projectile == null)
			{
				return;
			}

			// 첫 발과 같은 부채꼴을 유지해야 한다 — 발 수·각도를 첫 발과 똑같이 맞춘다.
			addModuleShots(getProjectileModule(caster, skillId, p.RefID), ref p);
			launchShot(caster, targets, skillId, projectile, p, shotIndex, angleOffset, damageScale, swing);
		}

		// ── EffectOrigin 해석 (설계 2.6) ──────────────────────────────

		static List<UnitBase> resolveOrigin(SkillEffectOrigin origin, UnitBase caster, List<UnitBase> scanned, int slot)
		{
			List<UnitBase> buffer = rentOriginBuffer(slot);

			switch (origin)
			{
				case SkillEffectOrigin.Caster:
					buffer.Add(caster);
					break;

				case SkillEffectOrigin.Owner:
					// 소환물이 쓰면 주인, 그 외에는 시전자 자신이다 (설계 2.6).
					buffer.Add((caster.Owner != null) ? caster.Owner : caster);
					break;

				case SkillEffectOrigin.Target:
				case SkillEffectOrigin.Victim:
				case SkillEffectOrigin.Attacker:
				case SkillEffectOrigin.Location:
					// 탐색 결과를 그대로 쓴다. Attacker/Victim 의 구분은 트리거 경로가 이미 대상을 좁혀 넘긴다.
					//
					// IsTargetable 로 거르는 이유 — 시전 시점 스냅샷이라 그 사이에 대상이
					// 무적이 됐을 수 있다. Caster/Owner 분기는 이 필터를 타지 않으므로
					// 무적인 유닛도 자기 버프와 시전은 그대로 한다.
					if (scanned != null)
					{
						for (int i = 0; i < scanned.Count; i++)
						{
							if (scanned[i] != null && scanned[i].IsTargetable == true)
							{
								buffer.Add(scanned[i]);
							}
						}
					}

					break;

				default:
					Debug.LogError($"[SkillEffectApplier] EffectOrigin 이 None 입니다 — 효과가 아무에게도 적용되지 않습니다.");
					break;
			}

			return buffer;
		}

		// ── 타입별 적용 ───────────────────────────────────────────────

		static bool applyDamage(Table_SkillEffect.Row row, UnitBase caster, EDT.Skill skillId, List<UnitBase> targets, float damageScale)
		{
			DamageParams p;
			if (SkillEffectParams.TryParseDamage(row, out p) == false || targets.Count == 0)
			{
				return false;
			}

			// 다단히트 2타 이후(RunDamageHit)는 배율을 모른다 — 평타 재타격은 평타가 1타짜리라 해당이 없다.
			p.Ratio *= damageScale;
			p.FlatValue *= damageScale;

			// 스윙(타격 1회) 단위로 집계한다 — 광역으로 여러 명을 맞춰도 콤보는 1만 올라야 한다.
			// 콤보 통지는 targets 사용이 모두 끝난 뒤로 미룬다 (아래 재진입 주석 참조).
			int hitSwings = 0;
			Vector2 swingOrigin = Vector2.zero;
			float nearestSqr = float.MaxValue;

			// 첫 타격에 실제로 맞은 대상 — 콤보 스킬이 "맞은 적"을 대상으로 쓴다 (강타).
			// dealDamage 안의 온히트 발동이 applyDamage 로 재진입하므로 정적 버퍼 하나를 공유하지 않고 빌려 쓴다.
			List<UnitBase> victims = rentVictimList();

			bool swingHit = false;
			for (int i = 0; i < targets.Count; i++)
			{
				UnitBase target = targets[i];
				if (target == null || target.IsDead == true || target == caster)
				{
					continue;
				}

				if (dealDamage(caster, target, skillId, row, p) == true)
				{
					swingHit = true;
					victims.Add(target);
					// 부채꼴·원형 탐색은 정렬돼 있지 않아 최근접을 여기서 직접 고른다.
					Vector2 hitCenter = target.HitCenter;
					float sqr = (hitCenter - caster.HitCenter).sqrMagnitude;
					if (sqr < nearestSqr)
					{
						nearestSqr = sqr;
						swingOrigin = hitCenter;
					}
				}
			}

			bool anyHit = swingHit;
			if (swingHit == true)
			{
				hitSwings++;
			}

			// 다단히트는 ①②의 예외 — 의도된 반복이다 (설계 5.8).
			// HitInterval 은 고정값이며 공속의 영향을 받지 않는다.
			// 2타 이후는 예약 큐가 대상 스냅샷을 그대로 물고 반복한다.
			// 좌표 고정형의 다단히트는 장판이라 SkillExecutor 가 틱마다 그 자리를 다시 탐색하게 예약한다 — 여기서 반복하지 않는다.
			bool repeats = p.HitCount > 1 && row.EffectOrigin != SkillEffectOrigin.Location;
			if (repeats == true && p.HitInterval > 0f && caster.SkillContainer != null)
			{
				caster.SkillContainer.ScheduleRepeat(SkillContainer.PendingKind.DamageHit,
					p.HitInterval, p.HitInterval, p.HitCount - 1, 1, skillId, row.ID, targets);
			}
			else if (repeats == true)
			{
				// 간격이 0이면 예약할 이유가 없다 — 같은 프레임에 마저 때린다.
				for (int hit = 1; hit < p.HitCount; hit++)
				{
					bool extraHit = false;
					for (int i = 0; i < targets.Count; i++)
					{
						UnitBase target = targets[i];
						if (target == null || target.IsDead == true || target == caster)
						{
							continue;
						}

						if (dealDamage(caster, target, skillId, row, p) == true)
						{
							extraHit = true;
							Vector2 hitCenter = target.HitCenter;
							float sqr = (hitCenter - caster.HitCenter).sqrMagnitude;
							if (sqr < nearestSqr)
							{
								nearestSqr = sqr;
								swingOrigin = hitCenter;
							}
						}
					}

					anyHit |= extraHit;
					if (extraHit == true)
					{
						hitSwings++;
					}
				}
			}

			// 콤보 통지는 targets 를 다 쓴 뒤에 몰아서 한다.
			//
			// 통지는 TriggerOnCombo → SkillExecutor.Execute 로 이어지고, 콤보 스킬의 지연이 0이면
			// 그 자리에서 SkillEffectApplier.Apply 까지 동기로 내려간다. 대상 버퍼는 중첩 깊이로
			// 분리돼 있어 이제 targets 가 파괴되지는 않지만, 스윙 도중에 통지하면 콤보 스킬의 피해가
			// 다단히트 2타보다 먼저 들어가 순서가 뒤집힌다. 스윙 집계를 끝낸 뒤 한 번에 알린다.
			for (int s = 0; s < hitSwings; s++)
			{
				notifyNormalHit(caster, skillId, swingOrigin, victims);
			}

			returnVictimList(victims);

			return anyHit;
		}

		// 피격 대상 목록 풀 — applyDamage 재진입마다 한 개씩 빌린다.
		static readonly Stack<List<UnitBase>> _victimPool = new Stack<List<UnitBase>>(4);

		static List<UnitBase> rentVictimList()
		{
			if (_victimPool.Count > 0)
			{
				return _victimPool.Pop();
			}

			return new List<UnitBase>(8);
		}

		static void returnVictimList(List<UnitBase> list)
		{
			list.Clear();
			_victimPool.Push(list);
		}

		// 평타 1타가 누군가에게 실제로 데미지를 넣었을 때만 콤보를 센다 (회피·막기는 제외).
		// 평타 여부 판정은 SkillContainer 가 한다 — 여기서는 스윙 단위로 알리기만 한다.
		// origin 은 그 스윙에서 가장 가까웠던 피격 대상의 위치다 (좌표 고정형 콤보 스킬의 중심).
		// victims 는 그 스윙에 실제로 맞은 대상이다 (탐색 없이 맞은 적을 대상으로 쓰는 콤보 스킬용).
		static void notifyNormalHit(UnitBase caster, EDT.Skill skillId, Vector2 origin, List<UnitBase> victims)
		{
			// 평타 재타격은 휘두른 평타가 아니다 — 콤보·OnSwingHit 를 다시 돌리면 추가 평타가 추가 평타를 낳는다.
			// 튕긴 적중도 같은 스윙의 연장이라 다시 알리지 않는다.
			if (caster.SkillContainer == null || _normalAttackDepth > 0 || _followUpHitDepth > 0)
			{
				return;
			}

			// 한 공격이 낸 투사체는 몇 발이 맞아도 1타다 (부채꼴 · 다중 발사 · 연사 · 관통).
			if (_currentSwing != 0 && tryCountSwing(_currentSwing) == false)
			{
				return;
			}

			int ownerSwing = (_currentSwing != 0) ? getSwingOwner(_currentSwing) : caster.SkillContainer.CurrentSwing;
			caster.SkillContainer.NotifyNormalAttackHit(skillId, origin, victims, ownerSwing);
		}

		// 공격 번호 → 그 공격을 낸 평타 스윙 번호. 날아가는 발이 늦게 맞아도 자기 스윙으로 센다.
		// 히어로의 공격만 기록한다 — 몬스터 투사체가 칸을 밀어내지 않게.
		static readonly int[] _swingOwnerKeys = new int[32];
		static readonly int[] _swingOwnerValues = new int[32];
		static int _swingOwnerIndex;

		static void recordSwingOwner(int swing, UnitBase caster)
		{
			_swingOwnerKeys[_swingOwnerIndex] = swing;
			_swingOwnerValues[_swingOwnerIndex] = (caster.SkillContainer != null) ? caster.SkillContainer.CurrentSwing : 0;
			_swingOwnerIndex = (_swingOwnerIndex + 1) % _swingOwnerKeys.Length;
		}

		static int getSwingOwner(int swing)
		{
			for (int i = 0; i < _swingOwnerKeys.Length; i++)
			{
				if (_swingOwnerKeys[i] == swing)
				{
					return _swingOwnerValues[i];
				}
			}

			return 0;
		}

		// 공격 번호 — 투사체를 내는 효과가 발동할 때마다 1씩 오른다. 그 공격의 모든 발(연사·메아리 포함)이 같은 번호를 갖는다.
		static int _swingSerial;

		// 지금 적중을 처리 중인 투사체의 공격 번호. 0 이면 투사체가 아니다.
		static int _currentSwing;

		// 최근에 1타로 센 공격 번호 — 날아가는 발이 이만큼 많은 공격에 걸쳐 있지는 않는다.
		static readonly int[] _countedSwings = new int[32];
		static int _countedIndex;

		static bool tryCountSwing(int swing)
		{
			for (int i = 0; i < _countedSwings.Length; i++)
			{
				if (_countedSwings[i] == swing)
				{
					return false;
				}
			}

			_countedSwings[_countedIndex] = swing;
			_countedIndex = (_countedIndex + 1) % _countedSwings.Length;
			return true;
		}

		// 투사체가 적중을 처리하는 앞뒤로 부른다. 반환값은 바깥 적중의 번호이며 Exit 에 그대로 돌려준다.
		public static int EnterSwing(int swing)
		{
			int outer = _currentSwing;
			_currentSwing = swing;
			return outer;
		}

		public static void ExitSwing(int outer)
		{
			_currentSwing = outer;
		}

		// 후속 적중 중첩 깊이 — 0 보다 크면 지금 나는 피해가 튕긴 투사체의 적중이다(notifyNormalHit 이 본다).
		static int _followUpHitDepth;

		// 투사체가 튕겨서 맞히는 적중의 앞뒤로 부른다. 평타 적중 통지(콤보·OnSwingHit)와
		// 온히트(적중 시 발동·흡혈)는 첫 적중에서만 일어난다.
		public static void EnterFollowUpHit()
		{
			_followUpHitDepth++;
		}

		public static void ExitFollowUpHit()
		{
			_followUpHitDepth--;
		}

		// 지속 피해 중첩 깊이 — 0 보다 크면 지금 나는 피해가 주기 발동 버프(DoT)의 틱이다.
		static int _periodicTickDepth;

		// 주기 발동 버프가 틱 효과를 적용하는 앞뒤로 부른다. 이 사이의 피해는 피격 연출(히트 플래시)을 내지 않는다.
		public static void EnterPeriodicTick()
		{
			_periodicTickDepth++;
		}

		public static void ExitPeriodicTick()
		{
			_periodicTickDepth--;
		}

		// 투사체 적중 중첩 깊이 — 0 보다 크면 지금 나는 피해가 투사체의 적중이다(투사체 피해 감소가 본다).
		static int _projectileHitDepth;

		// 마지막 피해 판정이 치명이었는가 — 타격마다 치명 여부로 모양이 바뀌는 코드 스킬(바람 칼날)이 본다.
		// 판정 전에 끝나는 경로(무효 대상 등)는 갱신하지 않으므로 읽는 쪽이 적용 전에 false 로 되돌린다.
		public static bool LastHitCritical { get; internal set; }

		// 투사체가 적중을 처리하는 앞뒤로 부른다.
		public static void EnterProjectileHit()
		{
			_projectileHitDepth++;
		}

		public static void ExitProjectileHit()
		{
			_projectileHitDepth--;
		}

		static bool dealDamage(UnitBase caster, UnitBase target, EDT.Skill skillId, Table_SkillEffect.Row row, in DamageParams p)
		{
			// 무적 — 모든 피해가 이 함수를 지난다(단일·다단히트·투사체 착탄·연쇄).
			// 여기서 막으면 새는 경로가 없다. 연출도 내지 않는다 — 맞았다는 인상 자체를 주지 않는다.
			if (target.IsInvincible == true)
			{
				return false;
			}

			// 장비 주기 방호 — 몬스터 투사체 1발 무효 · 정화 직후 지속 피해 무시 (빌드 지침 8.2 형식 14)
			if (blocksByGearWard(caster, target) == true)
			{
				return false;
			}

			// 튕긴 투사체의 후속 적중은 온히트(적중 시 발동·흡혈)를 켜지 않는다 — 한 발이 연달아 발동을 일으키지 않게.
			bool triggersOnHit = row.OnHitTrigger == true && _followUpHitDepth == 0;

			// 공격의 사거리 태그(근접/원거리 보너스) — 스킬성장 설계 12.2
			bool isNormal = isNormalAttackDamage(caster, skillId);
			ResolvedSkill resolved = caster.Resolve(skillId);
			AttackRange range = (resolved != null && resolved.IsValid == true) ? resolved.Row.Range : AttackRange.None;

			// 히어로와 히어로의 소환물이 주는 피해 — 특수기 판정 · 각인 위압이 본다.
			Hero hero = ((caster.Owner != null) ? caster.Owner : caster) as Hero;

			// 특수기가 부른 소환물의 공격(형태 태그가 있다)은 주인이 낸 특수기로 본다 —
			// 주인의 스탯으로 계산하고, 처치·적중 발동과 흡혈도 주인의 것이다 (스킬성장 설계 3.2).
			UnitBase attacker = caster;
			if (caster.Owner != null && resolved != null && resolved.IsValid == true && resolved.Row.Form != AttackForm.None)
			{
				attacker = caster.Owner;
			}

			// 무기 공격 종류 — 히어로가 직접 낸 특수기(특수기가 부여한 스킬 포함), 그 밖의 평타
			bool isSpecial = caster == hero && hero.Mana.IsSpecialSkill(skillId) == true;
			DamageCalculator.AttackKind kind = DamageCalculator.AttackKind.None;
			if (isSpecial == true)
			{
				kind = DamageCalculator.AttackKind.Special;
			}
			else if (isNormal == true)
			{
				kind = DamageCalculator.AttackKind.Normal;
			}

			bool isPeriodic = _periodicTickDepth > 0;

			// 크기·개수 모듈의 대가 — 피해 배율 (스킬성장 설계 12.5)
			float moduleScale = (resolved != null) ? resolved.Module.DamageScale : 1f;

			// 출혈 중인 적에게 더 큰 피해 — 효과 행의 BleedBonus (무라마사 발도)
			if (row.BleedBonus > 0f && target.BuffContainer != null && target.BuffContainer.Has(SkillConstants.BLEED_BUFF) == true)
			{
				moduleScale *= 1f + row.BleedBonus;
			}

			// 지속 피해 증가 (재능 유틸) — 룬 · 장비 효과가 건 지속 피해 틱만
			if (isPeriodic == true && hero != null && hero.Stats != null && IsRuneOrGearSkill(caster, skillId) == true)
			{
				moduleScale *= 1f + hero.Stats.GetStat(Stat.Stat_PeriodicDamageBonus);
			}

			// 특수공격 — 발동 때 정한 피해 배율 (대검 마나 비례 · 장비 강화)
			if (isSpecial == true)
			{
				moduleScale *= hero.Mana.SpecialDamageScale;
			}

			DamageCalculator.Result result = DamageCalculator.Calculate(attacker, target, p.ScaleStat, p.Ratio * moduleScale, p.FlatValue * moduleScale, triggersOnHit,
				kind, range, _projectileHitDepth > 0, isPeriodic);
			bool isCriticalHit = result.IsAvoided == false && result.IsCritical == true;
			LastHitCritical = isCriticalHit;
			if (result.IsAvoided == true)
			{
				// 무효화는 TakeDamage 를 타지 않아 DamageTakenEvent 가 나가지 않는다 — 여기서 따로 알린다.
				EventManager.Instance.Publish(new DamageAvoidedEvent(target, caster, false));

				// 회피 성공 — 피한 쪽의 OnEvade 스킬.
				if (target.SkillContainer != null)
				{
					target.SkillContainer.TriggerOnEvade(caster.HitCenter);
				}

				return false;
			}

			// 막기 성공 — 피해는 줄어든 채 들어간다. BLOCK 표시와 막은 쪽의 OnBlock 스킬(좌표 고정형이면 공격자 자리)을 낸다.
			if (result.IsBlocked == true)
			{
				EventManager.Instance.Publish(new DamageAvoidedEvent(target, caster, true));
				if (target.SkillContainer != null)
				{
					target.SkillContainer.TriggerOnBlock(caster.HitCenter);
				}
			}

			int finalDamage = applySkillHitGuard(attacker, target, result.Damage, isNormal, isPeriodic);

			// 급소 표식 — 히어로의 치명이 표식을 소모하고 피해를 키운다. 표식은 발동이 끝난 뒤 거둔다 —
			// 이 치명이 부르는 표식 발동이 같은 자리에 다시 표식을 걸지 못하게 (버프는 이미 있으면 무시).
			bool consumedMark = false;
			if (isCriticalHit == true && hero != null && attacker == hero && isPeriodic == false)
			{
				float markBonus = getVitalMarkBonus(hero, target);
				if (markBonus > 0f)
				{
					finalDamage = Mathf.RoundToInt(finalDamage * (1f + markBonus));
					consumedMark = true;
					_consumingMarks.Add(target);
				}
			}

			DamageInfo info = default(DamageInfo);
			info.Attacker = attacker;
			info.Damage = finalDamage;
			info.HitPoint = target.HitCenter;
			info.IsCritical = result.IsCritical;
			info.SkillID = (int)skillId;
			info.TriggersOnHit = triggersOnHit;
			info.IsPeriodic = isPeriodic;
			info.IsNormalAttack = isNormal;
			info.IsProjectile = _projectileHitDepth > 0;

			IDamageable damageable = target as IDamageable;
			if (damageable != null)
			{
				damageable.TakeDamage(info);
			}

			// 피격 시 발동 — 맞은 쪽의 OnDamaged 스킬. 지속 피해 틱은 피격으로 보지 않는다.
			if (target.IsDead == false && target.SkillContainer != null && _periodicTickDepth == 0)
			{
				target.SkillContainer.TriggerOnDamaged(caster.HitCenter);
			}

			// 처치 시 발동 — 이 피해가 막타였을 때 한 번. 수단(평타·스킬·지속 피해·연쇄)과 무관하다.
			if (target.IsDead == true && attacker.SkillContainer != null && attacker.IsDead == false)
			{
				attacker.SkillContainer.TriggerOnKill(target.HitCenter);
			}

			// 흡혈 — OnHitTrigger 가 TRUE 인 효과만 (설계 10.1 [9])
			if (result.LifeOnHit > 0f && attacker.Vitals != null)
			{
				attacker.Vitals.ModifyHp(result.LifeOnHit);
			}

			// 룬 흡혈 송곳니 — 히어로의 적중이 준 피해의 일부 (흡혈과 같은 규칙으로 OnHitTrigger 가 TRUE 인 효과만)
			if (triggersOnHit == true && hero != null && attacker == hero)
			{
				hero.Runes.OnDamageDealt(finalDamage);
			}

			// 온히트 계열 발동 — 다단히트에는 TRUE 를 넣지 않는 것이 데이터 규약이다 (설계 5.7)
			if (triggersOnHit == true && attacker.SkillContainer != null)
			{
				// 발동될 스킬이 좌표 고정형이면 이 대상 자리에서 터진다.
				Vector2 hitOrigin = target.HitCenter;
				attacker.SkillContainer.TriggerOnHit(target);
				if (result.IsCritical == true)
				{
					attacker.SkillContainer.TriggerOnCrit(target, finalDamage);
				}

				// 각인 위압 — 히어로의 적중에만
				if (attacker == hero)
				{
					hero.Engrave.OnHit();

					// 룬 끓는 심장 — 대체평타 중 평타 · 대체평타가 맞힌 자리
					if (hero.Mana.IsReplacing == true && (isNormal == true || isSpecial == true))
					{
						attacker.SkillContainer.TriggerOnEmpoweredHit(hitOrigin);
					}
				}
			}

			// 특수공격 "치명 시" 발동 — 히어로가 직접 낸 평타의 치명만 (지침 4.4)
			if (result.IsCritical == true && caster == hero && isNormal == true && _normalAttackDepth == 0 && _periodicTickDepth == 0)
			{
				hero.Mana.OnNormalCrit(skillId, target);
			}

			// 장비 효과 "특수기 적중 시" — 히어로가 직접 낸 특수기만, 맞은 대상마다 (빌드 지침 8.5)
			if (isSpecial == true && hero.SkillContainer != null)
			{
				hero.SkillContainer.TriggerOnSpecialHit(target);
			}

			if (consumedMark == true)
			{
				_consumingMarks.Remove(target);
				if (target.BuffContainer != null)
				{
					target.BuffContainer.Remove(SkillConstants.VITAL_MARK_BUFF);
				}
			}

			// 위의 발동들이 낸 중첩 피해가 값을 덮어썼을 수 있다 — 이 피해의 결과로 되돌린다.
			LastHitCritical = isCriticalHit;
			return true;
		}

		// 장비 주기 방호 — 히어로가 받는 피해를 통째로 막는다.
		//   화살막이  몬스터 투사체 1발을 막고 버프를 거둔다
		//   정화      버프가 있는 동안 지속 피해를 무시한다
		static bool blocksByGearWard(UnitBase caster, UnitBase target)
		{
			if (target.BuffContainer == null || (target is Hero) == false)
			{
				return false;
			}

			if (_periodicTickDepth > 0)
			{
				return target.BuffContainer.Has(SkillConstants.DOT_IMMUNE_BUFF);
			}

			UnitBase attacker = (caster.Owner != null) ? caster.Owner : caster;
			if (_projectileHitDepth > 0 && attacker.GetUnitType() == UnitType.Monster && target.BuffContainer.Has(SkillConstants.ARROW_WARD_BUFF) == true)
			{
				target.BuffContainer.Remove(SkillConstants.ARROW_WARD_BUFF);
				EventManager.Instance.Publish(new DamageAvoidedEvent(target, caster, true));
				return true;
			}

			return false;
		}

		// 지금 소모 중인 급소 표식의 대상 — 표식을 거두기 전 발동이 같은 대상에게 다시 치명을 내도 배율을 한 번만 준다
		static readonly HashSet<UnitBase> _consumingMarks = new HashSet<UnitBase>();

		// 히어로가 건 급소 표식의 피해 증가 — 표식이 없으면 0. 증가량은 표식을 건 효과의 Ratio 다.
		static float getVitalMarkBonus(Hero hero, UnitBase target)
		{
			if (target.BuffContainer == null || _consumingMarks.Contains(target) == true)
			{
				return 0f;
			}

			BuffRuntime mark = target.BuffContainer.GetRuntime(SkillConstants.VITAL_MARK_BUFF);
			if (mark == null || mark.Source != hero)
			{
				return 0f;
			}

			return mark.ValueScale;
		}

		// 장비 효과 — 히어로 마나 고정량 회복
		static bool applyManaRestore(Table_SkillEffect.Row row, UnitBase caster)
		{
			Hero hero = caster as Hero;
			ManaRestoreParams p;
			if (hero == null || SkillEffectParams.TryParseManaRestore(row, out p) == false)
			{
				return false;
			}

			hero.Mana.Gain(p.FlatValue);
			return true;
		}

		// 장비 효과 — 지금 발동하는 특수공격을 강화한다 ("특수공격 발동 시" 발동 중에만 의미가 있다)
		static bool applySpecialBoost(Table_SkillEffect.Row row, UnitBase caster)
		{
			Hero hero = caster as Hero;
			SpecialBoostParams p;
			if (hero == null || SkillEffectParams.TryParseSpecialBoost(row, out p) == false)
			{
				return false;
			}

			hero.Mana.AddBoost(p.DamageRatio, p.AreaRatio, p.IdlePerSecond, p.IdleCap);
			return true;
		}

		// 정화가 지울 디버프를 모아 두는 버퍼 — 순회 중 제거를 피한다
		static readonly List<EDT.Buff> _cleanseBuffer = new List<EDT.Buff>(4);

		// 정화 — 대상의 지속 피해 디버프(주기 발동 디버프)를 모두 지운다
		static bool applyCleanse(List<UnitBase> targets)
		{
			if (targets == null)
			{
				return false;
			}

			for (int i = 0; i < targets.Count; i++)
			{
				UnitBase target = targets[i];
				if (target == null || target.BuffContainer == null)
				{
					continue;
				}

				IReadOnlyList<EDT.Buff> debuffs = target.BuffContainer.GetDebuffs();
				for (int d = debuffs.Count - 1; d >= 0; d--)
				{
					_cleanseBuffer.Add(debuffs[d]);
				}

				for (int d = 0; d < _cleanseBuffer.Count; d++)
				{
					Table_Buff.Row buff = Table_Buff.Get(_cleanseBuffer[d]);
					if (buff != null && buff.TickInterval > 0f)
					{
						target.BuffContainer.Remove(_cleanseBuffer[d]);
					}
				}

				_cleanseBuffer.Clear();
			}

			return true;
		}

		// 장비 효과 "주기 방호" — 몬스터의 기술 공격(기본 공격 · 지속 피해 제외) 1회를 줄이고 방호 버프를 거둔다 (빌드 지침 8.4).
		static int applySkillHitGuard(UnitBase attacker, UnitBase target, int damage, bool isNormal, bool isPeriodic)
		{
			if (isNormal == true || isPeriodic == true || attacker.GetUnitType() != UnitType.Monster)
			{
				return damage;
			}

			if (target.Stats == null || target.BuffContainer == null || target.BuffContainer.Has(SkillConstants.EQUIP_GUARD_BUFF) == false)
			{
				return damage;
			}

			float guard = Mathf.Min(target.Stats.GetStat(Stat.Stat_SkillHitGuard), SkillConstants.MAX_SKILL_HIT_GUARD);
			target.BuffContainer.Remove(SkillConstants.EQUIP_GUARD_BUFF);
			return Mathf.RoundToInt(damage * (1f - guard));
		}

		// 보호막 — 대상 히어로에게 최대 체력 비례 보호막을 두른다 (룬 수호 결계석). 히어로가 아니면 무시한다.
		static bool applyShield(Table_SkillEffect.Row row, List<UnitBase> targets)
		{
			ShieldParams p;
			if (SkillEffectParams.TryParseShield(row, out p) == false)
			{
				return false;
			}

			bool applied = false;
			for (int i = 0; i < targets.Count; i++)
			{
				Hero hero = targets[i] as Hero;
				if (hero == null || hero.IsDead == true || hero.Stats == null)
				{
					continue;
				}

				hero.Runes.SetShield(hero.Stats.GetStat(Stat.Stat_MaxHp) * p.Ratio, p.Duration, p.RefID);
				applied = true;
			}

			return applied;
		}

		// 자기 체력을 깎고 피격으로 처리한다 (룬 피의 서약) — 막기 · 회피 판정 없이 들어간다.
		// MinHpRatio 아래로는 깎지 않는다. 깎을 것이 없으면 피격도 아니다.
		// damageScale 은 이 발동의 피해 배율(메아리 등) — 서약 각성 폭발이 받는다.
		static bool applySelfHurt(Table_SkillEffect.Row row, UnitBase caster, EDT.Skill skillId, float damageScale)
		{
			SelfHurtParams p;
			Hero hero = caster as Hero;
			if (SkillEffectParams.TryParseSelfHurt(row, out p) == false || hero == null || hero.IsDead == true
				|| hero.Vitals == null || hero.Stats == null)
			{
				return false;
			}

			float hp = hero.Vitals.Hp;
			float floor = hero.Stats.GetStat(Stat.Stat_MaxHp) * p.MinHpRatio;
			int damage = Mathf.FloorToInt(Mathf.Min(hp * p.Ratio, hp - floor));
			if (damage <= 0)
			{
				return false;
			}

			hero.TakeSelfDamage(damage, skillId);
			if (hero.SkillContainer != null)
			{
				hero.SkillContainer.TriggerOnDamaged(hero.HitCenter);
			}

			hero.Runes.OnSelfHurt(damage, damageScale);
			return true;
		}

		// 룬 · 장비 효과인가 — 재능 유틸 스탯 6종이 붙는 범위 (빌드 지침 6장). 히어로(와 그 소환물)의 것만.
		// 스탯은 각 호출 지점이 시전자 기준으로 읽는다 — 소환물은 유틸 스탯을 물려받지 않아 지속 피해 외에는 붙지 않는다.
		// 룬은 룬 공격 스킬(이름 접두), 장비 효과는 출처 Equipment 로 등록된 스킬이다.
		public static bool IsRuneOrGearSkill(UnitBase caster, EDT.Skill skillId)
		{
			if (caster == null)
			{
				return false;
			}

			Hero hero = ((caster.Owner != null) ? caster.Owner : caster) as Hero;
			if (hero == null)
			{
				return false;
			}

			if (RuneCatalog.IsRuneAttack(skillId) == true)
			{
				return true;
			}

			SkillRuntime rt = (hero.SkillContainer != null) ? hero.SkillContainer.GetRuntime(skillId) : null;
			return rt != null && rt.Source == EquipmentAspect.Source;
		}

		// 틱 간격 배율 (재능 유틸) — 룬 · 장비 효과의 지속 피해 · 장판 틱. 감소 상한은 스탯 테이블(MaxValue)이 막는다.
		public static float GetTickIntervalScale(UnitBase caster, EDT.Skill skillId)
		{
			if (caster == null || caster.Stats == null || IsRuneOrGearSkill(caster, skillId) == false)
			{
				return 1f;
			}

			return 1f - Mathf.Clamp01(caster.Stats.GetStat(Stat.Stat_TickIntervalReduction));
		}

		// 방금 치명 발동을 일으킨 피해를 같은 대상에게 한 번 더 (급소의 반지). 추가분은 다시 발동하지 않는다.
		static bool applyRepeatHit(UnitBase caster, EDT.Skill skillId, List<UnitBase> targets)
		{
			int damage = (caster.SkillContainer != null) ? caster.SkillContainer.LastTriggerDamage : 0;
			if (damage <= 0 || targets == null)
			{
				return false;
			}

			bool any = false;
			for (int i = 0; i < targets.Count; i++)
			{
				UnitBase target = targets[i];
				IDamageable damageable = target as IDamageable;
				if (target == null || target.IsDead == true || target.IsInvincible == true || damageable == null)
				{
					continue;
				}

				DamageInfo info = default(DamageInfo);
				info.Attacker = caster;
				info.Damage = damage;
				info.HitPoint = target.HitCenter;
				info.SkillID = (int)skillId;
				damageable.TakeDamage(info);
				any = true;

				// 처치 시 발동 — 이 추가 피해가 막타였을 때
				if (target.IsDead == true && caster.SkillContainer != null && caster.IsDead == false)
				{
					caster.SkillContainer.TriggerOnKill(target.HitCenter);
				}
			}

			return any;
		}

		// 시전자에게 버프가 있는지 — 있으면 성공으로 보고 연쇄를 실행한다 (조건 게이트).
		static bool applyBuffCheck(Table_SkillEffect.Row row, UnitBase caster)
		{
			BuffCheckParams p;
			if (SkillEffectParams.TryParseBuffCheck(row, out p) == false || caster.BuffContainer == null)
			{
				return false;
			}

			return caster.BuffContainer.Has(p.RefID);
		}

		// 평타 피해인가 — 평타 스킬(SkillCategory=Normal)이 낸 피해만 평타다.
		// 평타를 다시 치는 효과(NormalAttack)는 평타 스킬 ID 로 피해를 내므로 여기서 함께 평타로 잡힌다.
		// 소환물의 평타는 주인의 스킬이 만든 피해라 스킬 피해로 본다.
		// 룬 다중 발사 — 추가 갈래는 원래 발과 함께 부채꼴로 나간다 (스킬성장 설계 12.4).
		// 원래 부채꼴이 없는 공격(Angle 0)은 기본 간격으로 벌린다.
		static void addModuleShots(in AttackModule module, ref ProjectileParams p)
		{
			if (module.count <= 0)
			{
				return;
			}

			p.Count += module.count;
			if (p.Angle == 0f)
			{
				p.Angle = SkillConstants.MODULE_SPREAD_ANGLE;
			}
		}

		// 이 스킬 리졸브 사본에 실린 룬 모듈 값. 히어로의 평타·특수기가 아니면 빈 값.
		static AttackModule getModule(UnitBase caster, EDT.Skill skillId)
		{
			ResolvedSkill resolved = caster.Resolve(skillId);
			return (resolved != null) ? resolved.Module : default(AttackModule);
		}

		// 투사체에 붙는 모듈 — 검기 투사체는 타격이 아니라 같은 경로의 투사체 형태 모듈을 쓴다 (설계 12.3 태그 변경).
		static AttackModule getProjectileModule(UnitBase caster, EDT.Skill skillId, EDT.Projectile refId)
		{
			ResolvedSkill resolved = caster.Resolve(skillId);
			if (resolved == null)
			{
				return default(AttackModule);
			}

			return (refId == SkillConstants.WAVE_PROJECTILE) ? resolved.WaveModule : resolved.Module;
		}


		static bool isNormalAttackDamage(UnitBase caster, EDT.Skill skillId)
		{
			if (caster.Owner != null)
			{
				return false;
			}

			ResolvedSkill resolved = caster.Resolve(skillId);
			return resolved != null && resolved.IsValid == true && resolved.Row.SkillCategory == SkillCategoryTypes.Normal;
		}

		static bool applyHeal(Table_SkillEffect.Row row, UnitBase caster, EDT.Skill skillId, List<UnitBase> targets)
		{
			HealParams p;
			if (SkillEffectParams.TryParseHeal(row, out p) == false || targets.Count == 0)
			{
				return false;
			}

			if (healOnce(caster, targets, p) == false)
			{
				return false;
			}

			// 지속 회복 — 2틱 이후는 예약 큐가 반복한다. 회복량은 틱마다 다시 계산된다.
			if (p.TickCount > 1 && p.TickInterval > 0f && caster.SkillContainer != null)
			{
				caster.SkillContainer.ScheduleRepeat(SkillContainer.PendingKind.HealTick,
					p.TickInterval, p.TickInterval, p.TickCount - 1, 1, skillId, row.ID, targets);
			}

			return true;
		}

		static bool healOnce(UnitBase caster, List<UnitBase> targets, in HealParams p)
		{
			int amount = DamageCalculator.CalculateHeal(caster, p.ScaleStat, p.Ratio, p.FlatValue);
			if (amount <= 0)
			{
				return false;
			}

			for (int i = 0; i < targets.Count; i++)
			{
				UnitBase target = targets[i];
				if (target == null || target.IsDead == true || target.Vitals == null)
				{
					continue;
				}

				float before = target.Vitals.Hp;
				target.Vitals.ModifyHp(amount);

				// 풀피 클램프로 실제 회복이 0이면 알리지 않는다 — 0 이 뜨는 팝업을 막는다.
				int healed = Mathf.RoundToInt(target.Vitals.Hp - before);
				if (healed > 0)
				{
					EventManager.Instance.Publish(new HealAppliedEvent(target, healed));
				}
			}

			return true;
		}

		// damageScale 은 이 발동의 피해 배율 — 룬이 건 버프만 1 보다 큰 배율을 지속 피해에 싣는다.
		// 메아리처럼 1 보다 작은 배율은 싣지 않는다 — 지속 피해는 메아리로 약해지지 않는다.
		static bool applyBuff(Table_SkillEffect.Row row, UnitBase caster, EDT.Skill skillId, List<UnitBase> targets, float damageScale)
		{
			BuffParams p;
			if (SkillEffectParams.TryParseBuff(row, out p) == false || targets.Count == 0)
			{
				return false;
			}

			float tickScale = (RuneCatalog.IsRuneAttack(skillId) == true) ? Mathf.Max(1f, damageScale) : 1f;

			float buffEffectScale;
			float buffDurationScale;
			getBuffScales(caster, skillId, p.RefID, out buffEffectScale, out buffDurationScale);

			bool anyApplied = false;
			for (int i = 0; i < targets.Count; i++)
			{
				UnitBase target = targets[i];
				if (target == null || target.IsDead == true || target.BuffContainer == null)
				{
					continue;
				}

				// Chance 판정을 통과했을 때만 연쇄가 이어진다 (설계 5.6)
				if (Random.value >= p.Chance)
				{
					continue;
				}

				int stackMax = resolveStackMax(p.RefID, p.StackMax, caster);
				target.BuffContainer.Apply(p.RefID, p.Duration * buffDurationScale, stackMax, caster, skillId, p.Ratio * buffEffectScale, tickScale);
				anyApplied = true;

				// 룬 각성 — 피의 송곳은 최대 중첩에서 터진다
				if (caster is Hero hero)
				{
					hero.Runes.OnBuffApplied(target, p.RefID, stackMax, skillId);
				}
			}

			return anyApplied;
		}

		// 버프를 여러 중첩 한 번에 건다. Count 0 이면 최대 중첩까지 채운다(이미 꽉 찼으면 지속시간만 되돌린다).
		static bool applyBuffStack(Table_SkillEffect.Row row, UnitBase caster, EDT.Skill skillId, List<UnitBase> targets)
		{
			BuffStackParams p;
			if (SkillEffectParams.TryParseBuffStack(row, out p) == false || targets.Count == 0)
			{
				return false;
			}

			int stackMax = resolveStackMax(p.RefID, p.StackMax, caster);
			float buffEffectScale;
			float buffDurationScale;
			getBuffScales(caster, skillId, p.RefID, out buffEffectScale, out buffDurationScale);
			bool anyApplied = false;
			for (int i = 0; i < targets.Count; i++)
			{
				UnitBase target = targets[i];
				if (target == null || target.IsDead == true || target.BuffContainer == null)
				{
					continue;
				}

				int count = p.Count;
				if (count <= 0)
				{
					count = Mathf.Max(1, stackMax - target.BuffContainer.GetStack(p.RefID));
				}

				for (int n = 0; n < count; n++)
				{
					target.BuffContainer.Apply(p.RefID, p.Duration * buffDurationScale, stackMax, caster, skillId, buffEffectScale);
				}

				anyApplied = true;
			}

			return anyApplied;
		}

		// 버프 효과량 · 지속 시간 (재능 유틸) — 룬 · 장비 효과가 거는 이로운 버프만 (1 + 스탯), 그 밖은 1.
		static void getBuffScales(UnitBase caster, EDT.Skill skillId, EDT.Buff buffId, out float effectScale, out float durationScale)
		{
			effectScale = 1f;
			durationScale = 1f;
			Table_Buff.Row buffRow = Table_Buff.Get(buffId);
			if (buffRow == null || buffRow.IsDebuff == true || caster.Stats == null || IsRuneOrGearSkill(caster, skillId) == false)
			{
				return;
			}

			effectScale = 1f + caster.Stats.GetStat(Stat.Stat_BuffEffectBonus);
			durationScale = 1f + caster.Stats.GetStat(Stat.Stat_BuffDurationBonus);
		}

		// 출혈 최대 중첩은 시전자의 Stat_BleedStackMaxBonus 만큼 늘어난다 (단검 깊은 상처).
		static int resolveStackMax(EDT.Buff buffId, int stackMax, UnitBase caster)
		{
			if (buffId != SkillConstants.BLEED_BUFF || stackMax <= 0 || caster.Stats == null)
			{
				return stackMax;
			}

			return stackMax + Mathf.RoundToInt(caster.Stats.GetStat(Stat.Stat_BleedStackMaxBonus));
		}

		// 영구 StatChange(패시브)는 그 스킬을 등록한 출처로 태깅한다 — 출처가 스킬을 걷어낼 때
		// (SkillAspect.RemoveFrom → Stats.RemoveAllFromSource) 스탯도 함께 빠져야 한다.
		// 효과 ID 로 태깅하면 무기를 바꿔도 이전 패시브의 스탯이 남는다.
		// 시한부·버프 부여분은 각자 회수 경로가 있으므로 효과 ID 그대로 둔다.
		static string resolveStatSource(Table_SkillEffect.Row row, UnitBase caster, EDT.Skill skillId, BuffRuntime buffOwner, float duration)
		{
			if (buffOwner == null && duration <= 0f && caster.SkillContainer != null)
			{
				SkillRuntime rt = caster.SkillContainer.GetRuntime(skillId);
				if (rt != null && string.IsNullOrEmpty(rt.Source) == false)
				{
					return rt.Source;
				}
			}

			return row.ID.ToString();
		}

		static bool applyStatChange(Table_SkillEffect.Row row, UnitBase caster, EDT.Skill skillId, List<UnitBase> targets, BuffRuntime buffOwner, float valueScale)
		{
			StatChangeParams p;
			if (SkillEffectParams.TryParseStatChange(row, out p) == false || targets.Count == 0)
			{
				return false;
			}

			bool anyApplied = false;
			for (int i = 0; i < targets.Count; i++)
			{
				UnitBase target = targets[i];
				if (target == null || target.Stats == null)
				{
					continue;
				}

				// Base 레이어에는 장비·노드·버프가 값을 넣을 수 없다 (설계 3.4)
				if (target.Stats.CanAddModifier(p.StatDetailID) == false)
				{
					Debug.LogError($"[SkillEffectApplier] StatChange 대상이 Base 레이어이거나 정의가 없음 — Effect:{row.ID} {p.StatDetailID}");
					continue;
				}

				StatModifier mod = target.Stats.AddModifier(p.StatDetailID, p.Value * valueScale, resolveStatSource(row, caster, skillId, buffOwner, p.Duration));
				anyApplied = true;

				// 버프가 부여한 효과면 회수를 버프에 맡긴다 — 만료·중첩 갱신이 한 곳에서만 일어나야
				// 버프는 남았는데 스탯만 빠지는 어긋남이 생기지 않는다.
				if (buffOwner != null)
				{
					buffOwner.RegisterModifier(mod);
					continue;
				}

				// Duration > 0 이면 시한부다. 회수를 시전자의 예약 큐에 걸어
				// 시전자가 죽거나 씬이 바뀌면 예약도 함께 사라지게 한다.
				if (p.Duration > 0f && mod != null)
				{
					if (caster.SkillContainer != null)
					{
						caster.SkillContainer.ScheduleModifierRemoval(p.Duration, target, mod);
					}
					else
					{
						Debug.LogWarning($"[SkillEffectApplier] 한시 StatChange 회수 경로 없음 — 영구 적용됩니다. Effect:{row.ID}");
					}
				}
			}

			return anyApplied;
		}

		static bool applyProjectile(Table_SkillEffect.Row row, UnitBase caster, EDT.Skill skillId, List<UnitBase> targets)
		{
			ProjectileParams p;
			if (SkillEffectParams.TryParseProjectile(row, out p) == false)
			{
				return false;
			}

			Table_Projectile.Row projectile = Table_Projectile.Get(p.RefID);
			if (projectile == null)
			{
				Debug.LogError($"[SkillEffectApplier] Projectile 행 없음 — Effect:{row.ID} RefID:{p.RefID}");
				return false;
			}

			AttackModule module = getProjectileModule(caster, skillId, p.RefID);
			addModuleShots(module, ref p);

			// 룬 — 메아리는 그 묶음을 늦게 약하게 한 번 더 쏜다 (설계 12.4).
			int swing = ++_swingSerial;
			if (caster is Hero)
			{
				recordSwingOwner(swing, caster);
			}
			fireVolley(row, caster, skillId, targets, projectile, p, 0f, 0f, 1f, swing);
			for (int k = 1; k <= module.echo; k++)
			{
				fireVolley(row, caster, skillId, targets, projectile, p, 0f, k * SkillConstants.ECHO_DELAY, module.EchoRate, swing);
			}

			return true;
		}

		// 한 묶음 — Interval 이 0이면 Count 개를 같은 순간에 부채꼴로, 있으면 한 발씩 순차로. delay 가 있으면 묶음째 예약한다.
		static void fireVolley(Table_SkillEffect.Row row, UnitBase caster, EDT.Skill skillId, List<UnitBase> targets,
			Table_Projectile.Row projectile, in ProjectileParams p, float angleOffset, float delay, float damageScale, int swing)
		{
			if (delay > 0f)
			{
				if (caster.SkillContainer == null)
				{
					return;
				}

				if (p.Interval <= 0f)
				{
					for (int i = 0; i < p.Count; i++)
					{
						caster.SkillContainer.ScheduleRepeat(SkillContainer.PendingKind.ProjectileShot,
							delay, 0f, 1, i, skillId, row.ID, targets, damageScale, angleOffset, swing);
					}

					return;
				}

				caster.SkillContainer.ScheduleRepeat(SkillContainer.PendingKind.ProjectileShot,
					delay, p.Interval, p.Count, 0, skillId, row.ID, targets, damageScale, angleOffset, swing);
				return;
			}

			if (p.Interval <= 0f)
			{
				for (int i = 0; i < p.Count; i++)
				{
					launchShot(caster, targets, skillId, projectile, p, i, angleOffset, damageScale, swing);
				}

				return;
			}

			// Interval 이 있으면 한 발씩 순차 발사한다. 2발 이후는 예약 큐가 맡는다.
			launchShot(caster, targets, skillId, projectile, p, 0, angleOffset, damageScale, swing);

			if (p.Count > 1 && caster.SkillContainer != null)
			{
				caster.SkillContainer.ScheduleRepeat(SkillContainer.PendingKind.ProjectileShot,
					p.Interval, p.Interval, p.Count - 1, 1, skillId, row.ID, targets, damageScale, angleOffset, swing);
			}
		}

		// shotIndex 로 부채꼴 각도를 계산한다 — 순차 발사에서도 각도가 유지되어야 한다.
		// 부채꼴의 기준 방향은 첫 대상이고, 유도 대상은 탐색된 적에게 발사 회차 순으로 나눠 준다.
		static void launchShot(UnitBase caster, List<UnitBase> targets, EDT.Skill skillId,
			Table_Projectile.Row projectile, in ProjectileParams p, int shotIndex, float angleOffset, float damageScale, int swing)
		{
			UnitBase aim = pickAliveTarget(targets);
			UnitBase target = pickAliveTargetAt(targets, shotIndex);

			Vector2 origin = caster.HitCenter;
			Vector2 baseDir = resolveFacing(caster, aim, origin);

			float half = (p.Count - 1) * 0.5f;
			float angle = ((p.Angle != 0f) ? (shotIndex - half) * p.Angle : 0f) + angleOffset;
			Vector2 dir = (angle != 0f) ? (Vector2)(Quaternion.Euler(0f, 0f, angle) * baseDir) : baseDir;

			ProjectileData data = default(ProjectileData);
			data.direction = new Vector3(dir.x, dir.y, 0f);
			data.startPos = new Vector3(origin.x, origin.y, caster.transform.position.z);
			data.caster = caster;
			data.skillId = skillId;
			data.hitEffect = projectile.HitEffectID_1;
			data.target = target;
			data.hitRadius = projectile.ExplodeRadius;
			data.speedRate = (p.SpeedRate > 0f) ? p.SpeedRate : 1f;
			data.pierce = projectile.Pierce;
			data.bounce = projectile.Bounce;
			data.damageScale = damageScale;
			data.swingId = swing;

			// 룬 모듈 — 거대화·관통·부메랑 (스킬성장 설계 12.4)
			AttackModule module = getProjectileModule(caster, skillId, p.RefID);
			data.sizeScale = module.SizeScale;
			data.rangeScale = 1f;	// 검기가 아래에서 곱한다

			// 투사체 속도 · 크기 (재능 유틸) — 룬 · 장비 효과의 투사체만
			if (caster.Stats != null && IsRuneOrGearSkill(caster, skillId) == true)
			{
				data.speedRate *= 1f + caster.Stats.GetStat(Stat.Stat_ProjectileSpeedBonus);
				data.sizeScale *= 1f + caster.Stats.GetStat(Stat.Stat_ProjectileSizeBonus);
			}

			data.pierce += module.pierce;
			data.returnCount = module.returnCount;
			data.pierceDamage = module.pierceDamage;
			data.returnDamage = module.returnDamage;

			// 검기 — 타격이 함께 내는 투사체. 피해는 공격력 × 검기 배율이고 후속 적중이라 온히트·콤보를 일으키지 않는다.
			if (p.RefID == SkillConstants.WAVE_PROJECTILE)
			{
				data.rangeScale *= SkillConstants.WAVE_RANGE_SCALE;
				AttackModule waveModule = getModule(caster, skillId);
				data.damageScale *= waveModule.wave;
				data.pierce += waveModule.wavePierce;
				data.followUp = true;
			}

			ProjectileManager.Instance.Launch(projectile.PrefabPath, data);
		}

		// 살아 있는 대상 중 index 번째(대상 수로 순환) — 여러 발을 주변 적에게 번갈아 배정한다.
		static UnitBase pickAliveTargetAt(List<UnitBase> targets, int index)
		{
			if (targets == null)
			{
				return null;
			}

			int alive = 0;
			for (int i = 0; i < targets.Count; i++)
			{
				if (targets[i] != null && targets[i].IsDead == false && targets[i].IsTargetable == true)
				{
					alive++;
				}
			}

			if (alive == 0)
			{
				return null;
			}

			int order = index % alive;
			for (int i = 0; i < targets.Count; i++)
			{
				if (targets[i] != null && targets[i].IsDead == false && targets[i].IsTargetable == true)
				{
					if (order == 0)
					{
						return targets[i];
					}

					order--;
				}
			}

			return null;
		}

		static UnitBase pickAliveTarget(List<UnitBase> targets)
		{
			if (targets == null)
			{
				return null;
			}

			for (int i = 0; i < targets.Count; i++)
			{
				if (targets[i] != null && targets[i].IsDead == false && targets[i].IsTargetable == true)
				{
					return targets[i];
				}
			}

			return null;
		}

		// 소환 (설계 7장). Radius 는 소환물이 쓸 스킬의 ScanRange=0 을 채우는 값으로도 상속된다 (설계 3.5).
		static bool applySummon(Table_SkillEffect.Row row, UnitBase caster, List<UnitBase> targets)
		{
			SummonParams p;
			if (SkillEffectParams.TryParseSummon(row, out p) == false)
			{
				return false;
			}

			if (p.RefID == EDT.Summon.None)
			{
				Debug.LogError($"[SkillEffectApplier] Summon 효과에 RefID 가 없습니다 — Effect:{row.ID}");
				return false;
			}

			if (Table_Summon.Get(p.RefID) == null)
			{
				Debug.LogError($"[SkillEffectApplier] Summon 행 없음 — Effect:{row.ID} RefID:{p.RefID}");
				return false;
			}

			// EffectOrigin 이 Target/Location 이면 그 자리에, Caster/Owner 면 시전자 자리에 놓인다.
			Vector3 center = caster.transform.position;
			if (targets.Count > 0 && targets[0] != null && targets[0] != caster)
			{
				center = targets[0].transform.position;
			}

			int count = (p.Count > 0) ? p.Count : 1;
			SummonManager.Instance.SpawnAsync(caster, p.RefID, count, p.Duration, p.Radius, (p.StatScale > 0f) ? p.StatScale : 1f, center).Forget();

			// 프리팹 로드가 남아 있어도 "소환을 걸었다"는 성공이다 — ChainEffectIDs 가 이어져야 한다.
			return true;
		}

		static bool applyForce(Table_SkillEffect.Row row, UnitBase caster, List<UnitBase> targets)
		{
			ForceParams p;
			if (SkillEffectParams.TryParseForce(row, out p) == false || targets.Count == 0)
			{
				return false;
			}

			bool anyApplied = false;
			for (int i = 0; i < targets.Count; i++)
			{
				UnitBase target = targets[i];
				if (target == null || target.IsDead == true || target.Mover == null || target == caster)
				{
					continue;
				}

				// 엘리트·보스는 밀려나지 않는다 — 피격 넉백(UnitBase.HandleHit)과 같은 규칙
				if (target.IsCrowdControlImmune == true)
				{
					continue;
				}

				Vector2 away = target.HitCenter - caster.HitCenter;
				if (away.sqrMagnitude < 1e-6f)
				{
					// 완전히 겹쳤으면 시전자가 보는 방향으로 민다
					away = (caster.Mover != null) ? caster.Mover.Facing : Vector2.right;
				}

				Vector2 dir = away.normalized;
				float distance = p.Distance;
				if (p.ForceType == ForceType.Pull)
				{
					dir = -dir;
					// 끌어당김은 시전자 앞에서 멈춘다 — 시전자를 지나쳐 반대편으로 넘어가지 않게
					distance = Mathf.Min(distance, Mathf.Max(0f, away.magnitude - target.Radius - caster.Radius));
				}

				// 벽 처리는 UnitMover 가 한다 — 벽에 닿으면 그 자리에서 멈춘다.
				target.Mover.Knockback(dir, distance, p.Duration);
				anyApplied = true;
			}

			return anyApplied;
		}

		static bool applyCooldownReduce(Table_SkillEffect.Row row, UnitBase caster)
		{
			CooldownReduceParams p;
			if (SkillEffectParams.TryParseCooldownReduce(row, out p) == false || caster.SkillContainer == null)
			{
				return false;
			}

			caster.SkillContainer.ReduceCooldown(p.TargetSkillID, p.Ratio, p.FlatValue);
			return true;
		}

		// 스택 소모에 성공했을 때만 연쇄가 이어진다 — 조건 분기의 게이트다 (설계 5.9).
		// Count 0 은 대상마다 걸린 중첩을 전부 소모한다.
		// DamagePerStack 이 있으면 대상마다 소모한 중첩 수 × 계수의 피해를 그 대상에게 준다 (단검 피의 폭발).
		// 시전자 자신의 중첩을 소모하면 피해는 스킬이 탐색한 적에게 간다 (반지 칼날 — 소모한 중첩 수에 비례).
		static bool applyBuffConsume(Table_SkillEffect.Row row, UnitBase caster, EDT.Skill skillId, List<UnitBase> targets, List<UnitBase> scanned)
		{
			BuffConsumeParams p;
			if (SkillEffectParams.TryParseBuffConsume(row, out p) == false || targets.Count == 0)
			{
				return false;
			}

			bool anyConsumed = false;
			for (int i = 0; i < targets.Count; i++)
			{
				UnitBase target = targets[i];
				if (target == null || target.BuffContainer == null)
				{
					continue;
				}

				int count = p.Count;
				if (count <= 0)
				{
					count = target.BuffContainer.GetStack(p.RefID);
				}

				if (target.BuffContainer.TryConsume(p.RefID, count) == false)
				{
					continue;
				}

				anyConsumed = true;
				if (p.DamagePerStack <= 0f)
				{
					continue;
				}

				DamageParams damage = default(DamageParams);
				damage.Ratio = p.DamagePerStack * count;
				damage.ScaleStat = p.ScaleStat;
				damage.HitCount = 1;
				if (target != caster)
				{
					if (target.IsDead == false)
					{
						dealDamage(caster, target, skillId, row, damage);
					}

					continue;
				}

				if (scanned == null)
				{
					continue;
				}

				// 피해 중 처치 발동이 탐색 버퍼를 다시 쓸 수 있어 복사본을 돈다 — 중첩 호출에도 안전하게 피격 목록 풀에서 빌린다.
				List<UnitBase> enemies = rentVictimList();
				enemies.AddRange(scanned);
				for (int j = 0; j < enemies.Count; j++)
				{
					UnitBase enemy = enemies[j];
					if (enemy != null && enemy != caster && enemy.IsDead == false)
					{
						dealDamage(caster, enemy, skillId, row, damage);
					}
				}

				returnVictimList(enemies);
			}

			return anyConsumed;
		}

		// 체력 비율이 HpThreshold 이하인 대상에게만 피해를 준다 (단검 마무리 일격의 추가 피해).
		// 앞 효과로 체력이 깎인 뒤의 비율을 본다 — 같은 스킬의 첫 타가 문턱 아래로 떨어뜨리면 추가 피해도 들어간다.
		static bool applyExecute(Table_SkillEffect.Row row, UnitBase caster, EDT.Skill skillId, List<UnitBase> targets)
		{
			ExecuteParams p;
			if (SkillEffectParams.TryParseExecute(row, out p) == false || targets.Count == 0)
			{
				return false;
			}

			DamageParams damage = default(DamageParams);
			damage.Ratio = p.Ratio;
			damage.ScaleStat = p.ScaleStat;
			damage.HitCount = 1;

			bool anyHit = false;
			for (int i = 0; i < targets.Count; i++)
			{
				UnitBase target = targets[i];
				if (target == null || target.IsDead == true || target == caster)
				{
					continue;
				}

				if (DamageCalculator.GetHpRatio(target) > p.HpThreshold)
				{
					continue;
				}

				if (dealDamage(caster, target, skillId, row, damage) == true)
				{
					anyHit = true;
				}
			}

			return anyHit;
		}

		// ── 연쇄 / 연출 ───────────────────────────────────────────────

		// 평타 재타격 — 시전자의 평타를 모션 없이 한 번 더 친다(추가 평타·강타·막고 치기).
		//
		// 피해는 평타 스킬 ID 로 내므로 평타로 판정된다(isNormalAttackDamage). 범위는 평타의 탐색 형태를
		// RangeRatio 만큼 키워 지금 다시 탐색하고, Circle 이면 같은 거리의 원형으로 바꾼다.
		// 연쇄(ChainEffectIDs)는 이 재탐색 대상에게 건다 — 시전 시점 탐색 결과는 평타 범위와 무관하다.
		// 좌표 고정(Location)이면 다시 탐색하지 않고 그 자리에서 탐색한 대상(균열 안의 적)에게 평타 판정을 낸다.
		// 들어온 배율(메아리 등)은 평타 피해 배율에 곱한다.
		static void applyNormalAttack(Table_SkillEffect.Row row, UnitBase caster, EDT.Skill skillId, List<UnitBase> targets, int depth, float damageScale)
		{
			NormalAttackParams p;
			if (SkillEffectParams.TryParseNormalAttack(row, out p) == false || caster.SkillContainer == null)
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

			Table_Skill.Row basicRow = resolved.Row;
			SkillScanTypes scanType = (p.Circle == true) ? SkillScanTypes.Circle : basicRow.ScanType;

			// TargetResolver 버퍼는 다음 탐색에 덮어써진다 — 효과마다 다시 쓰므로 깊이별 버퍼에 복사해 둔다.
			List<UnitBase> hits = rentNormalAttackBuffer(_normalAttackDepth);
			if (row.EffectOrigin == SkillEffectOrigin.Location)
			{
				hits.AddRange(targets);
			}
			else
			{
				hits.AddRange(TargetResolver.ScanByType(scanType, basicRow.ApplyTarget, basicRow.ScanRange * p.RangeRatio, basicRow.ScanParam, caster));
			}

			if (hits.Count == 0)
			{
				return;
			}

			_normalAttackDepth++;
			for (int i = 0; i < resolved.Effects.Count; i++)
			{
				Table_SkillEffect.Row effect = resolved.Effects[i];
				Apply(effect.ID, caster, basic, hits, depth + 1, damageScale: p.Ratio * damageScale);
			}

			_normalAttackDepth--;

			applyChain(row, caster, skillId, hits, depth);
		}

		// 평타 재타격 중첩 깊이 — 0 보다 크면 지금 나는 피해가 재타격이다(notifyNormalHit 이 본다).
		static int _normalAttackDepth;

		static readonly List<List<UnitBase>> _normalAttackBuffers = new List<List<UnitBase>>();

		static List<UnitBase> rentNormalAttackBuffer(int slot)
		{
			while (_normalAttackBuffers.Count <= slot)
			{
				_normalAttackBuffers.Add(new List<UnitBase>(8));
			}

			List<UnitBase> buffer = _normalAttackBuffers[slot];
			buffer.Clear();

			return buffer;
		}

		// 스킬 부여 — 시전자에게 다른 스킬을 등록한다. 부여한 스킬과 같은 출처로 등록해 함께 해제되게 한다.
		// Duration > 0 이면 그 시간 뒤에 회수한다(폭주처럼 한시적인 반응).
		static bool applySkillGrant(Table_SkillEffect.Row row, UnitBase caster, EDT.Skill skillId)
		{
			SkillGrantParams p;
			if (SkillEffectParams.TryParseSkillGrant(row, out p) == false || caster.SkillContainer == null)
			{
				return false;
			}

			SkillRuntime parent = caster.SkillContainer.GetRuntime(skillId);
			string source = (parent != null) ? parent.Source : string.Empty;

			caster.SkillContainer.Register(p.RefID, source);
			if (p.Duration > 0f)
			{
				caster.SkillContainer.ScheduleSkillRevoke(p.Duration, p.RefID);
			}

			return true;
		}

		static void applyChain(Table_SkillEffect.Row row, UnitBase caster, EDT.Skill skillId, List<UnitBase> scanned, int depth)
		{
			if (row.ChainEffectIDs == null || row.ChainEffectIDs.Length == 0)
			{
				return;
			}

			for (int i = 0; i < row.ChainEffectIDs.Length; i++)
			{
				SkillEffect chained = row.ChainEffectIDs[i];
				if (chained == SkillEffect.None)
				{
					continue;
				}

				// 연쇄 효과는 EffectTime 을 무시하고 부모 발동 시점에 즉시 실행된다 (설계 5.6).
				Apply(chained, caster, skillId, scanned, depth + 1);
			}
		}

		// 타격 연출 — Additive 정책. 누적을 허용하고 각자 수명대로 소멸한다 (설계 4.8).
		//
		// VFX 만 Additive 다. EffectSFX 는 PlaySFXThrottled 로 낸다 — 여러 유닛이 같은 프레임에
		// 같은 피격음을 내면 파형이 그대로 합쳐져 소리가 찢어진다. 상한은 AudioManager 인스펙터에서 조정한다.
		static void playEffectPresentation(Table_SkillEffect.Row row, List<UnitBase> targets, UnitBase excluded, bool hasCenter, Vector2 center, float centerScale,
			float centerAngle)
		{
			// 좌표 고정 효과는 대상이 아니라 고정 좌표에서 1회 터진다 —
			// 회피에 성공해(대상 0명) 데미지가 안 들어가도 장판이 터지는 것은 보여야 한다.
			if (hasCenter == true)
			{
				if (string.IsNullOrEmpty(row.EffectVFX) == false)
				{
					VFXManager.Instance.PlayOneShot(row.EffectVFX, new Vector3(center.x, center.y, 0f), Quaternion.Euler(0f, 0f, centerAngle), centerScale);
				}

				if (string.IsNullOrEmpty(row.EffectSFX) == false)
				{
					AudioManager.Instance.PlaySFXThrottled(row.EffectSFX);
				}

				return;
			}

			if (string.IsNullOrEmpty(row.EffectVFX) == false)
			{
				for (int i = 0; i < targets.Count; i++)
				{
					UnitBase target = targets[i];
					if (target == null || target == excluded)
					{
						continue;
					}

					Vector2 hitCenter = target.HitCenter;
					VFXManager.Instance.PlayOneShot(row.EffectVFX, new Vector3(hitCenter.x, hitCenter.y, target.transform.position.z));
				}
			}

			if (string.IsNullOrEmpty(row.EffectSFX) == false && targets.Count > 0)
			{
				AudioManager.Instance.PlaySFXThrottled(row.EffectSFX);
			}
		}

		static Vector2 resolveFacing(UnitBase caster, UnitBase target, Vector2 origin)
		{
			if (target != null)
			{
				Vector2 toTarget = target.HitCenter - origin;
				if (toTarget.sqrMagnitude > 1e-6f)
				{
					return toTarget.normalized;
				}
			}

			if (caster.Mover != null && caster.Mover.Facing.sqrMagnitude > 1e-6f)
			{
				return caster.Mover.Facing;
			}

			return Vector2.right;
		}
	}
}
