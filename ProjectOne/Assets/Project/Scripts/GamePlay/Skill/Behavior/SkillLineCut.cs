using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using EDT;
using ProjectOne.Unit;
using ProjectOne.Utils;

namespace ProjectOne.Skill
{
	// 적 위치를 가로지르는 직선 베기 공용 — 환영참(X자) · 공간참(1 · 2 · 3줄) · 차원 가르기 · 바람 칼날이 쓴다 (지침 4.6).
	// 직선은 길이 ScanRange · 폭 ScanParam 이고, center 를 가운데에 두고 angle 방향으로 긋는다.
	public static class SkillLineCut
	{
		// 직선 안의 적 (재사용 버퍼 — 할당 방지)
		private static readonly List<UnitBase> _hitList = new List<UnitBase>(8);

		// 특수공격을 일으킨 적 자리 — 발동시킨 타격이 있으면 그 자리, 없으면 시전자에게서 가장 가까운 적(직선 길이의 2배 안).
		public static bool TryGetCenter(UnitBase caster, Table_Skill.Row row, bool hasOrigin, Vector2 origin, out Vector2 center)
		{
			if (hasOrigin == true)
			{
				center = origin;
				return true;
			}

			List<UnitBase> nearest = TargetResolver.ScanByType(SkillScanTypes.Target, row.ApplyTarget, row.ScanRange * 2f, 1f, caster);
			if (nearest.Count == 0)
			{
				center = Vector2.zero;
				return false;
			}

			center = nearest[0].HitCenter;
			return true;
		}

		// center 를 가운데에 둔 직선 하나 — 안의 적에게 스킬 효과(EffectID_01/02)와 룬 모듈을 내고 SkillVFX 를 직선 시작점에서 그 각도로 낸다.
		// waveFired 는 발동 한 번 동안 이어서 넘긴다 — 여러 줄을 그어도 룬 검기는 한 번만 나간다.
		// 룬 잔상 · 메아리는 damageScale(공간참 3단계 등)을 따르지 않고 기본 배율로 나간다.
		public static void Cut(UnitBase caster, ResolvedSkill resolved, EDT.Skill skillId, Vector2 center, float angle, float length, float width, float damageScale, UnitBase exclude, ref bool waveFired)
		{
			Table_Skill.Row row = resolved.Row;
			Vector2 dir = new Vector2(Mathf.Cos(angle * Mathf.Deg2Rad), Mathf.Sin(angle * Mathf.Deg2Rad));
			Vector2 start = center - dir * (length * 0.5f);

			_hitList.Clear();
			_hitList.AddRange(TargetResolver.ScanByType(SkillScanTypes.Line, row.ApplyTarget, length, width, caster,
				useOverride: true, centerOverride: start, facingOverride: dir));
			if (exclude != null)
			{
				_hitList.Remove(exclude);
			}

			PlayVfx(caster, row, start, angle);

			// 코드 스킬은 EffectTime 지연 없이 즉시 적용한다. 룬 모듈(잔상 · 메아리 · 검기)도 같은 대상에게 붙인다.
			for (int i = 0; i < resolved.Effects.Count; i++)
			{
				SkillEffectApplier.Apply(resolved.Effects[i].ID, caster, skillId, _hitList, 0, damageScale: damageScale);
				SkillExecutor.ScheduleStrikeModules(resolved, caster, resolved.Effects[i], _hitList, ref waveFired);
			}
		}

		public static void PlayVfx(UnitBase caster, Table_Skill.Row row, Vector2 at, float angle)
		{
			if (string.IsNullOrEmpty(row.SkillVFX) == true)
			{
				return;
			}

			VFXManager.Instance.PlayOneShot(row.SkillVFX, new Vector3(at.x, at.y, caster.transform.position.z), Quaternion.Euler(0f, 0f, angle));
		}

		// 시전자가 center 를 바라보게 한다
		public static void Face(UnitBase caster, Vector2 center)
		{
			Vector2 toCenter = center - caster.HitCenter;
			if (toCenter.sqrMagnitude > 1e-6f && caster.Mover != null)
			{
				caster.Mover.SetFacing(toCenter);
			}
		}
	}

	// 환영참 — 맞은 적 위치에 X자 참격 (두 직선이 그 자리에서 직각으로 교차한다).
	public sealed class SkillCrossSlash : ISkillBehavior, ISkillTriggered
	{
		private UnitBase _caster;
		private EDT.Skill _skillId;
		private bool _hasOrigin;
		private Vector2 _origin;

		public void SetContext(UnitBase caster, EDT.Skill skillId)
		{
			_caster = caster;
			_skillId = skillId;
		}

		public void SetTrigger(bool hasOrigin, Vector2 origin)
		{
			_hasOrigin = hasOrigin;
			_origin = origin;
		}

		public void OnStart()
		{
			if (_caster == null || _caster.IsDead == true)
			{
				return;
			}

			ResolvedSkill resolved = _caster.Resolve(_skillId);
			if (resolved == null || resolved.IsValid == false)
			{
				return;
			}

			Vector2 center;
			if (SkillLineCut.TryGetCenter(_caster, resolved.Row, _hasOrigin, _origin, out center) == false)
			{
				return;
			}

			SkillLineCut.Face(_caster, center);
			float length = resolved.Row.ScanRange;
			float width = resolved.Row.ScanParam;
			float angle = Random.Range(0f, 180f);
			bool waveFired = false;
			SkillLineCut.Cut(_caster, resolved, _skillId, center, angle, length, width, 1f, null, ref waveFired);
			SkillLineCut.Cut(_caster, resolved, _skillId, center, angle + 90f, length, width, 1f, null, ref waveFired);
		}

		public bool Tick(float dt)
		{
			return true;
		}

		public void OnEnd()
		{
		}
	}

	// 공간참 — 적 위치에 무작위 방향 직선. 3초 안에 다시 발동하면 2줄, 이어서 3줄 십자(가장 강함), 그 뒤 다시 1줄.
	public sealed class SkillSpaceCut : ISkillBehavior, ISkillTriggered
	{
		// 다음 단계로 이어지는 시간 (지침 4.6)
		private const float ChainWindow = 3f;

		// 3단계(3줄)의 피해 배율 `가안`
		private const float FinalDamageScale = 1.5f;

		// 히어로 한 명만 쓰므로 마지막 시전자 기준으로 단계를 잇는다. 파괴된 히어로를 붙잡지 않게 참조 대신 인스턴스 ID 를 둔다.
		private static EntityId _lastCasterId;
		private static int _stage;
		private static float _lastTime;

		private UnitBase _caster;
		private EDT.Skill _skillId;
		private bool _hasOrigin;
		private Vector2 _origin;

		public void SetContext(UnitBase caster, EDT.Skill skillId)
		{
			_caster = caster;
			_skillId = skillId;
		}

		public void SetTrigger(bool hasOrigin, Vector2 origin)
		{
			_hasOrigin = hasOrigin;
			_origin = origin;
		}

		public void OnStart()
		{
			if (_caster == null || _caster.IsDead == true)
			{
				return;
			}

			ResolvedSkill resolved = _caster.Resolve(_skillId);
			if (resolved == null || resolved.IsValid == false)
			{
				return;
			}

			Vector2 center;
			if (SkillLineCut.TryGetCenter(_caster, resolved.Row, _hasOrigin, _origin, out center) == false)
			{
				return;
			}

			// 플레이를 새로 시작하면 Time.time 이 0부터 다시 흐르므로 지난 시각보다 앞서면 끊는다.
			float elapsed = Time.time - _lastTime;
			if (_lastCasterId == _caster.GetEntityId() && elapsed >= 0f && elapsed <= ChainWindow)
			{
				_stage = (_stage % 3) + 1;
			}
			else
			{
				_stage = 1;
			}

			_lastCasterId = _caster.GetEntityId();
			_lastTime = Time.time;

			SkillLineCut.Face(_caster, center);
			float angle = Random.Range(0f, 180f);
			float step = 180f / _stage;
			float damageScale = (_stage == 3) ? FinalDamageScale : 1f;
			bool waveFired = false;
			for (int i = 0; i < _stage; i++)
			{
				SkillLineCut.Cut(_caster, resolved, _skillId, center, angle + step * i, resolved.Row.ScanRange, resolved.Row.ScanParam, damageScale, null, ref waveFired);
			}
		}

		public bool Tick(float dt)
		{
			return true;
		}

		public void OnEnd()
		{
		}
	}

	// 차원 가르기 — 적 위치에 히어로→적 방향과 직각인 띠를 남긴다.
	// 띠는 좌표 고정 피해 효과의 틱(HitCount · HitInterval, 3초 · 0.5초마다)을 따른다. 띠끼리 겹치는 것은 허용한다.
	public sealed class SkillRiftBand : ISkillBehavior, ISkillTriggered
	{
		private UnitBase _caster;
		private EDT.Skill _skillId;
		private bool _hasOrigin;
		private Vector2 _origin;

		public void SetContext(UnitBase caster, EDT.Skill skillId)
		{
			_caster = caster;
			_skillId = skillId;
		}

		public void SetTrigger(bool hasOrigin, Vector2 origin)
		{
			_hasOrigin = hasOrigin;
			_origin = origin;
		}

		public void OnStart()
		{
			if (_caster == null || _caster.IsDead == true)
			{
				return;
			}

			ResolvedSkill resolved = _caster.Resolve(_skillId);
			if (resolved == null || resolved.IsValid == false)
			{
				return;
			}

			Vector2 center;
			if (SkillLineCut.TryGetCenter(_caster, resolved.Row, _hasOrigin, _origin, out center) == false)
			{
				return;
			}

			SkillLineCut.Face(_caster, center);
			Vector2 toCenter = center - _caster.HitCenter;
			if (toCenter.sqrMagnitude < 1e-6f)
			{
				toCenter = Vector2.right;
			}

			Vector2 band = new Vector2(-toCenter.y, toCenter.x).normalized;
			Vector2 start = center - band * (resolved.Row.ScanRange * 0.5f);
			SkillExecutor.ScheduleGroundAt(_skillId, _caster, start, band, 1f);
			SkillLineCut.PlayVfx(_caster, resolved.Row, start, Mathf.Atan2(band.y, band.x) * Mathf.Rad2Deg);
		}

		public bool Tick(float dt)
		{
			return true;
		}

		public void OnEnd()
		{
		}
	}

	// 바람 칼날 — 가까운 적 최대 N명(ScanParam, 반경 ScanRange)을 각각 3번 벤다.
	// 타격마다 일반이면 그 적만, 치명이면 그 베기가 짧은 선 범위가 되어 선 위의 다른 적도 맞는다. 대상이 죽으면 남은 타격은 사라진다.
	// 베기 간격은 시전자의 코루틴이 센다 — 코드 스킬 슬롯을 잡지 않아 평타 · 다른 코드 스킬을 막지 않는다.
	public sealed class SkillWindBlades : ISkillBehavior
	{
		private const int SlashCount = 3;

		// 치명 베기의 선 크기 `가안`
		private const float CritLineLength = 1.6f;
		private const float CritLineWidth = 0.5f;

		private static readonly WaitForSeconds _slashWait = new WaitForSeconds(0.12f);

		// 베기 한 번의 대상 (베기는 동기로 끝나므로 하나를 공유한다)
		private static readonly List<UnitBase> _single = new List<UnitBase>(1);

		// 발동마다 잡아 둘 대상 목록 풀 — 베기가 이어지는 동안 다음 발동이 겹칠 수 있다.
		private static readonly Stack<List<UnitBase>> _targetPool = new Stack<List<UnitBase>>(4);

		private UnitBase _caster;
		private EDT.Skill _skillId;

		public void SetContext(UnitBase caster, EDT.Skill skillId)
		{
			_caster = caster;
			_skillId = skillId;
		}

		public void OnStart()
		{
			if (_caster == null || _caster.IsDead == true)
			{
				return;
			}

			ResolvedSkill resolved = _caster.Resolve(_skillId);
			if (resolved == null || resolved.IsValid == false)
			{
				return;
			}

			Table_Skill.Row row = resolved.Row;
			List<UnitBase> found = TargetResolver.ScanByType(SkillScanTypes.Target, row.ApplyTarget, row.ScanRange, row.ScanParam, _caster);
			if (found.Count == 0)
			{
				return;
			}

			List<UnitBase> targets = (_targetPool.Count > 0) ? _targetPool.Pop() : new List<UnitBase>(4);
			targets.Clear();
			targets.AddRange(found);
			_caster.StartCoroutine(slashRoutine(resolved, targets));
		}

		public bool Tick(float dt)
		{
			return true;
		}

		public void OnEnd()
		{
		}

		private IEnumerator slashRoutine(ResolvedSkill resolved, List<UnitBase> targets)
		{
			// 룬 검기는 발동 한 번에 한 번
			bool waveFired = false;
			for (int k = 0; k < SlashCount; k++)
			{
				if (k > 0)
				{
					yield return _slashWait;
				}

				if (_caster == null || _caster.IsDead == true)
				{
					break;
				}

				for (int i = 0; i < targets.Count; i++)
				{
					UnitBase target = targets[i];
					if (target == null || target.IsDead == true)
					{
						continue;
					}

					slash(resolved, target, ref waveFired);

					// 죽은 대상은 목록에서 뺀다 — 풀에서 다시 나온 몬스터가 남은 베기를 맞지 않게.
					if (target.IsDead == true)
					{
						targets[i] = null;
					}
				}
			}

			targets.Clear();
			_targetPool.Push(targets);
		}

		// 베기 한 번 — 스킬 효과와 룬 모듈(잔상 · 메아리 · 검기)을 그 적에게 낸다.
		private void slash(ResolvedSkill resolved, UnitBase target, ref bool waveFired)
		{
			Vector2 center = target.HitCenter;
			_single.Clear();
			_single.Add(target);

			// 치명 여부는 피해 직후에 받아 둔다 — 룬 모듈 예약(지연 0)이 그 자리에서 발동하며 값을 바꿀 수 있다.
			bool critical = false;
			for (int i = 0; i < resolved.Effects.Count; i++)
			{
				SkillEffectApplier.LastHitCritical = false;
				SkillEffectApplier.Apply(resolved.Effects[i].ID, _caster, _skillId, _single, 0);
				critical |= SkillEffectApplier.LastHitCritical;
				SkillExecutor.ScheduleStrikeModules(resolved, _caster, resolved.Effects[i], _single, ref waveFired);
			}

			if (critical == true)
			{
				SkillLineCut.Cut(_caster, resolved, _skillId, center, Random.Range(0f, 180f), CritLineLength, CritLineWidth, 1f, target, ref waveFired);
			}
		}
	}
}
