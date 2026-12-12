using UnityEngine;
using ProjectOne.Unit;

namespace ProjectOne.Skill
{
	// 그림자 태세의 대시 이동 — 정한 방향으로 적을 통과하며 짧게 움직이고, 벽에 닿으면 멈춘다.
	// 피해는 시작할 때 HeroEngrave 가 길 전체에 준다. 여기서는 이동과 그동안의 무피해만 맡는다.
	public sealed class EngraveDash : ISkillBehavior
	{
		private const float Duration = 0.15f;

		private readonly Vector2 _dir;
		private readonly float _length;

		private Hero _hero;
		private float _elapsed;

		public EngraveDash(Vector2 dir, float length)
		{
			_dir = dir;
			_length = length;
		}

		public void SetContext(UnitBase caster, EDT.Skill skillId)
		{
			_hero = caster as Hero;
		}

		public void OnStart()
		{
			_hero.Engrave.SetDashing(true);
			_hero.BlockMove(nameof(EngraveDash));
			_hero.BlockSkill(nameof(EngraveDash));
			_hero.Mover.SetOverride(_dir * (_length / Duration), pierceUnits: true);
		}

		public bool Tick(float dt)
		{
			_elapsed += dt;
			return _elapsed >= Duration || _hero.Mover.OverrideBlocked == true;
		}

		public void OnEnd()
		{
			_hero.Mover.ClearOverride();
			_hero.UnblockMove(nameof(EngraveDash));
			_hero.UnblockSkill(nameof(EngraveDash));
			_hero.Engrave.SetDashing(false);
		}
	}
}
