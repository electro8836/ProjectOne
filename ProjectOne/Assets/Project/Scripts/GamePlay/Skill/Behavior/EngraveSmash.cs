using System.Collections.Generic;
using UnityEngine;
using EDT;
using ProjectOne.Unit;
using ProjectOne.Utils;

namespace ProjectOne.Skill
{
	// 대지 분쇄 — CastingParam 초 동안 제자리에서 모은 뒤 ScanRange 원형을 내려친다 (재능 설계 5.3 패왕).
	// 피해 · 밀어내기 · 기절은 스킬의 효과가, 노드가 바꾸는 부분은 HeroEngrave 가 맡는다.
	// 모으는 도중에 기절하면 취소된다. 쿨타임은 돌아오지 않는다.
	public sealed class EngraveSmash : ISkillBehavior
	{
		private readonly List<UnitBase> _targets = new List<UnitBase>(16);

		private Hero _hero;
		private EDT.Skill _skillId;
		private float _remaining;

		public void SetContext(UnitBase caster, EDT.Skill skillId)
		{
			_hero = caster as Hero;
			_skillId = skillId;
		}

		public void OnStart()
		{
			Table_Skill.Row row = _hero.Resolve(_skillId).Row;
			_remaining = row.CastingParam;
			_hero.BlockMove(nameof(EngraveSmash));
			_hero.BlockSkill(nameof(EngraveSmash));
			_hero.Engrave.BeginWindup();

			Vector2 center = _hero.HitCenter;
			VFXManager.Instance.PlayOneShot(row.SkillVFX, new Vector3(center.x, center.y, _hero.transform.position.z));
		}

		public bool Tick(float dt)
		{
			_remaining -= dt;
			if (_remaining > 0f)
			{
				return false;
			}

			smash();
			return true;
		}

		public void OnEnd()
		{
			_hero.Engrave.EndWindup();
			_hero.UnblockMove(nameof(EngraveSmash));
			_hero.UnblockSkill(nameof(EngraveSmash));
		}

		private void smash()
		{
			ResolvedSkill resolved = _hero.Resolve(_skillId);
			Table_Skill.Row row = resolved.Row;
			Vector2 center = _hero.HitCenter;

			// 탐색 버퍼는 효과 적용 중에 덮어써진다.
			_targets.AddRange(TargetResolver.ScanByType(row.ScanType, row.ApplyTarget, row.ScanRange, row.ScanParam, _hero,
				useOverride: true, centerOverride: center, facingOverride: Vector2.right));

			SkillExecutor.PlayBasicAttackMotion(_hero);
			for (int i = 0; i < resolved.Effects.Count; i++)
			{
				SkillEffectApplier.Apply(resolved.Effects[i].ID, _hero, _skillId, _targets, 0, hasCenter: true, center: center);
			}

			_hero.Engrave.OnSmashLanded(center, row.ScanRange, _targets);
		}
	}
}
