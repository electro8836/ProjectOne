using System.Collections.Generic;
using UnityEngine;
using EDT;
using ProjectOne.Audio;
using ProjectOne.Unit;

namespace ProjectOne.Skill
{
	// 보스 패턴 공용 뼈대 (월드진행 설계 6.4 · 6.5) — 예고 장판(BossTelegraphField)을 깔고 시간에 맞춰 터뜨리는 코드 스킬.
	//
	// 스킬 행의 값 해석
	//   CastingParam — 예고 시간(초). 페이즈마다 행을 따로 두어 1페이즈 1.0초 · 2페이즈 0.7초처럼 다르게 준다
	//   ScanRange · ScanParam — 패턴별 크기(각 패턴 주석)
	//   EffectID_01 · EffectID_02 — 장판이 터질 때 거는 효과
	//   AnimName · SkillSFX — 장판이 터지는 순간 내는 모션 · 소리
	// 패턴 동안 보스는 제자리에서 다른 행동을 하지 않는다(이동 · 스킬 차단).
	public abstract class BossPatternBehavior : ISkillBehavior
	{
		private const float FallbackTelegraph = 1f;

		// 대상을 찾는 거리 — 아레나 전체를 덮는다.
		private const float TargetSearchRange = 40f;

		protected UnitBase _caster;
		protected EDT.Skill _skillId;
		protected Table_Skill.Row _row;
		protected float _telegraph;
		protected float _elapsed;

		private readonly List<UnitBase> _selfBuffer = new List<UnitBase>(1);
		private string _blockKey;
		private bool _casting;

		public void SetContext(UnitBase caster, EDT.Skill skillId)
		{
			_caster = caster;
			_skillId = skillId;
		}

		public void OnStart()
		{
			_row = Table_Skill.Get(_skillId);
			_telegraph = (_row != null && _row.CastingParam > 0f) ? _row.CastingParam : FallbackTelegraph;
			_elapsed = 0f;
			_blockKey = GetType().Name;

			if (_caster == null || _row == null)
			{
				return;
			}

			_caster.BlockMove(_blockKey);
			_caster.BlockSkill(_blockKey);
			if (_caster.Mover != null)
			{
				_caster.Mover.Stop();
			}

			setCasting(true);
			OnPatternStart();
		}

		public bool Tick(float dt)
		{
			if (_caster == null || _row == null || _caster.IsDead == true)
			{
				return true;
			}

			_elapsed += dt;
			return OnPatternTick(dt);
		}

		public void OnEnd()
		{
			if (_caster == null)
			{
				return;
			}

			OnPatternEnd();
			setCasting(false);
			_caster.UnblockMove(_blockKey);
			_caster.UnblockSkill(_blockKey);
		}

		// 패턴 시작 — 장판을 깔거나 첫 준비를 한다.
		protected abstract void OnPatternStart();

		// 매 프레임 — true 면 패턴 종료.
		protected abstract bool OnPatternTick(float dt);

		// 종료 · 취소 정리. 필요한 패턴만 덮어쓴다.
		protected virtual void OnPatternEnd()
		{
		}

		// 장판을 깐다 — 효과가 None 이면 그리기만 한다.
		protected void SpawnTelegraph(SkillEffect effectId, BossTelegraphField.Shape shape, Vector2 center, Vector2 dir, float size1, float size2, float duration)
		{
			BossTelegraphField.Spawn(_caster, _skillId, effectId, shape, center, dir, size1, size2, duration);
		}

		// 가장 가까운 적 — 없으면 null.
		protected UnitBase FindTarget()
		{
			return TargetResolver.FindNearestEnemy(_caster, _caster.HitCenter, TargetSearchRange, null);
		}

		// 대상 쪽 방향 — 대상이 없으면 지금 바라보는 방향.
		protected Vector2 DirectionTo(UnitBase target)
		{
			Vector2 dir = (target != null) ? target.HitCenter - _caster.HitCenter : Vector2.zero;
			if (dir.sqrMagnitude < 1e-6f)
			{
				dir = (_caster.Mover != null) ? _caster.Mover.Facing : Vector2.right;
			}

			return dir.normalized;
		}

		// 장판이 터지는 순간의 모션. 시전 자세를 풀고 공격 모션을 낸다.
		protected void PlayImpactMotion()
		{
			setCasting(false);
			UnitAnimator anim = _caster.GetComponent<UnitAnimator>();
			if (anim != null && string.IsNullOrEmpty(_row.AnimName) == false)
			{
				anim.PlayMotion(_row.AnimName);
			}

			if (string.IsNullOrEmpty(_row.SkillSFX) == false)
			{
				AudioManager.Instance.PlaySFX(_row.SkillSFX);
			}
		}

		// 시전자 자신에게 효과를 건다.
		protected void ApplyToSelf(SkillEffect effectId)
		{
			_selfBuffer.Clear();
			_selfBuffer.Add(_caster);
			SkillEffectApplier.Apply(effectId, _caster, _skillId, _selfBuffer, 0);
			_selfBuffer.Clear();
		}

		private void setCasting(bool casting)
		{
			if (_casting == casting)
			{
				return;
			}

			_casting = casting;
			UnitAnimator anim = _caster.GetComponent<UnitAnimator>();
			if (anim != null)
			{
				anim.SetCasting(casting);
			}
		}
	}
}
