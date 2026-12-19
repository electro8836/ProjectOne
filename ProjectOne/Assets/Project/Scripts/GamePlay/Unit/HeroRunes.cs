using EDT;
using UnityEngine;
using ProjectOne.RuneBooks;
using ProjectOne.Shared;

namespace ProjectOne.Unit
{
	// 룬 효과 중 테이블 스킬로 만들 수 없는 것 (빌드 지침 7.2). Hero 가 하나를 가지고 매 틱 돌린다.
	//
	//   흡혈 송곳니   적중 시 준 피해의 일부만큼 회복 — 1초마다 최대 체력의 FangCapPerSecond 까지
	//   거울 파편     반응 · 주기 룬이 발동하면 확률로 한 번 더 — SkillContainer 가 MirrorChance 를 본다
	//   보호막        수호 결계석의 Shield 효과 — 받는 피해를 체력보다 먼저 막는다
	//
	// 값은 모디파이어가 없는 강화도 행(RuneCatalog.GetHookValue)이고, 공명의 성배 계열 배율을 함께 받는다.
	public sealed class HeroRunes
	{
		// 흡혈 송곳니 — 1초 동안 회복할 수 있는 최대 체력 비율 (가안)
		private const float FangCapPerSecond = 0.03f;

		private const EDT.Skill FangSkill = EDT.Skill.Skill_Rune_Fang;
		private const EDT.Skill MirrorSkill = EDT.Skill.Skill_Rune_Mirror;

		private readonly Hero _hero;

		private float _fangRate;
		private float _fangHealed;
		private float _fangWindow;
		private float _mirrorChance;

		private float _shield;
		private float _shieldRemaining;
		private EDT.Buff _shieldBuff;

		// 반응 · 주기 룬이 한 번 더 발동할 확률 (거울 파편)
		public float MirrorChance
		{
			get { return _mirrorChance; }
		}

		public HeroRunes(Hero hero)
		{
			_hero = hero;
		}

		// 슬롯이 바뀔 때마다 SkillAspect 가 부른다.
		public void Set(RuneBook book)
		{
			_fangRate = 0f;
			_mirrorChance = 0f;
			for (int slot = 0; slot < RuneRules.SlotCount; slot++)
			{
				OwnedRuneDto owned = book.Find(book.GetSlot(slot));
				Table_Rune.Row row = (owned != null) ? RuneCatalog.Get(owned.runeId) : null;
				if (row == null)
				{
					continue;
				}

				if (row.SkillID == FangSkill)
				{
					_fangRate = RuneCatalog.GetHookValue(owned.runeId, owned.level, owned.star, RuneCatalog.GetCategoryScale(book, row.Category));
				}
				else if (row.SkillID == MirrorSkill)
				{
					_mirrorChance = RuneCatalog.GetHookValue(owned.runeId, owned.level, owned.star);
				}
			}
		}

		public void Tick(float dt)
		{
			if (_fangRate > 0f)
			{
				_fangWindow += dt;
				if (_fangWindow >= 1f)
				{
					_fangWindow = 0f;
					_fangHealed = 0f;
				}
			}

			if (_shieldRemaining > 0f)
			{
				_shieldRemaining -= dt;
				if (_shieldRemaining <= 0f)
				{
					clearShield();
				}
			}
		}

		public void OnDied()
		{
			clearShield();
			_fangHealed = 0f;
			_fangWindow = 0f;
		}

		// 흡혈 송곳니 — 히어로가 적에게 피해를 줄 때마다 SkillEffectApplier 가 부른다.
		public void OnDamageDealt(int damage)
		{
			if (_fangRate <= 0f || damage <= 0 || _hero.Vitals == null || _hero.Stats == null)
			{
				return;
			}

			float room = _hero.Stats.GetStat(Stat.Stat_MaxHp) * FangCapPerSecond - _fangHealed;
			float heal = Mathf.Min(damage * _fangRate, room);
			if (heal <= 0f)
			{
				return;
			}

			_fangHealed += heal;
			_hero.Vitals.ModifyHp(heal);
		}

		// 보호막을 새로 두른다 — 남은 보호막은 버리고 새 값으로 바꾼다. 버프는 막는 동안 보이는 표시다.
		public void SetShield(float amount, float duration, EDT.Buff buff)
		{
			if (amount <= 0f || duration <= 0f)
			{
				return;
			}

			_shield = amount;
			_shieldRemaining = duration;
			_shieldBuff = buff;
			if (buff != EDT.Buff.None && _hero.BuffContainer != null)
			{
				_hero.BuffContainer.Apply(buff, duration, 1, _hero, EDT.Skill.None);
			}
		}

		// 받는 피해를 보호막이 먼저 막는다 — 남은 피해를 돌려준다.
		public float AbsorbShield(float damage)
		{
			if (_shield <= 0f || damage <= 0f)
			{
				return damage;
			}

			float absorbed = Mathf.Min(_shield, damage);
			_shield -= absorbed;
			if (_shield <= 0f)
			{
				clearShield();
			}

			return damage - absorbed;
		}

		private void clearShield()
		{
			_shield = 0f;
			_shieldRemaining = 0f;
			if (_shieldBuff != EDT.Buff.None && _hero.BuffContainer != null)
			{
				_hero.BuffContainer.Remove(_shieldBuff);
			}

			_shieldBuff = EDT.Buff.None;
		}
	}
}
