using System.Collections.Generic;
using UnityEngine;
using EDT;
using ProjectOne.Unit;
using ProjectOne.Utils;

namespace ProjectOne.Skill
{
	// 빛기둥 — 원형 범위(ScanRange) 안 모든 적에게 발동 스킬의 효과를 낸다 (지침 4.4 성광 단검).
	// 정예 · 보스는 같은 효과를 5번 맞는다(5배를 5연타). 빛기둥(SkillVFX)은 덩치가 큰 정예 · 보스에게 굵은 판(SkillVFX + "_wide")을 쓴다.
	// 픽셀 이펙트는 배율로 키우면 픽셀 크기가 어긋나므로 굵기별로 따로 뽑아 둔다.
	public sealed class SkillRadiance : ISkillBehavior
	{
		private const int _bossHits = 5;                // 정예 · 보스가 맞는 횟수
		private const float _bossHitInterval = 0.15f;   // 정예 · 보스 연타 간격(초)
		private const string _widePillarSuffix = "_wide";

		private UnitBase _caster;
		private EDT.Skill _skillId;

		// 일반 몬스터 / 정예 · 보스 (재사용 버퍼 — 할당 방지)
		private readonly List<UnitBase> _normals = new List<UnitBase>(16);
		private readonly List<UnitBase> _bosses = new List<UnitBase>(4);

		public void SetContext(UnitBase caster, EDT.Skill skillId)
		{
			_caster = caster;
			_skillId = skillId;
		}

		public void OnStart()
		{
			if (_caster == null || _caster.IsDead == true || _caster.SkillContainer == null)
			{
				return;
			}

			ResolvedSkill resolved = _caster.Resolve(_skillId);
			if (resolved == null || resolved.IsValid == false)
			{
				return;
			}

			Table_Skill.Row row = resolved.Row;
			List<UnitBase> scanned = TargetResolver.ScanByType(SkillScanTypes.Circle, row.ApplyTarget, row.ScanRange, 0f, _caster);
			_normals.Clear();
			_bosses.Clear();
			for (int i = 0; i < scanned.Count; i++)
			{
				UnitBase u = scanned[i];
				bool isBoss = u.MonsterType == MonsterType.Elite || u.MonsterType == MonsterType.Boss;
				if (isBoss == true)
				{
					_bosses.Add(u);
				}
				else
				{
					_normals.Add(u);
				}

				playPillar(row, u, isBoss);
			}

			// 코드 스킬은 자체 타이밍으로 진행하므로 EffectTime 지연 없이 즉시 적용한다. 정예 · 보스의 2타 이후는 예약한다.
			// 룬 모듈(잔상 · 메아리 · 검기)은 첫 타에 붙인다. 검기는 한 번만 나가므로 정예 · 보스 쪽을 먼저 본다.
			bool waveFired = false;
			for (int i = 0; i < resolved.Effects.Count; i++)
			{
				SkillEffect effectId = resolved.Effects[i].ID;
				SkillEffectApplier.Apply(effectId, _caster, _skillId, _normals, 0);
				SkillEffectApplier.Apply(effectId, _caster, _skillId, _bosses, 0);
				if (_bosses.Count > 0)
				{
					SkillExecutor.ScheduleStrikeModules(resolved, _caster, resolved.Effects[i], _bosses, ref waveFired);
				}

				if (_normals.Count > 0)
				{
					SkillExecutor.ScheduleStrikeModules(resolved, _caster, resolved.Effects[i], _normals, ref waveFired);
				}

				if (_bosses.Count == 0)
				{
					continue;
				}

				for (int k = 1; k < _bossHits; k++)
				{
					_caster.SkillContainer.ScheduleEffect(k * _bossHitInterval, _skillId, effectId, _bosses);
				}
			}
		}

		// 대상 발밑에 빛기둥 — 정예 · 보스는 굵은 빛기둥
		private void playPillar(Table_Skill.Row row, UnitBase target, bool wide)
		{
			if (string.IsNullOrEmpty(row.SkillVFX) == true)
			{
				return;
			}

			string address = (wide == true) ? row.SkillVFX + _widePillarSuffix : row.SkillVFX;
			VFXManager.Instance.PlayOneShot(address, target.transform.position);
		}

		public bool Tick(float dt)
		{
			return true;
		}

		public void OnEnd()
		{
		}
	}
}
