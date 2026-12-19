using EDT;
using UnityEngine;
using ProjectOne.Items;
using ProjectOne.RuneBooks;
using ProjectOne.Shared;
using ProjectOne.Summons;
using ProjectOne.UserData;

namespace ProjectOne.Unit
{
	// 히어로의 보유 스킬과 무기 애니메이터를 굽는 Aspect (스킬성장 설계 8.1).
	//
	//   장착 무기의 NormalAttackSkill   평타
	//   장착 무기의 SpecialSkill        특수기 — 등록하지 않고 HeroStamina 가 평타 대신 · 조건 발동으로 쓴다
	//   룬 슬롯의 효과가 있는 룬 스킬  룬이 스스로 발동하는 스킬 (반응 · 주기, 특수기 계열 일부) (설계 12.1)
	//
	// 무기 · 특수기 계열 룬의 모듈 값과 강화도·성급 수치는 여기서 넣지 않는다 — SkillResolver 가 리졸브 사본에 반영한다 (설계 8.4·12.6).
	// 코드로 처리하는 룬 값(흡혈 · 거울)은 HeroRunes 에 넣는다.
	public sealed class SkillAspect : IHeroAspect
	{
		public const string Source = "RuneBook";

		// 회전 칼날이 부르는 소환물
		private const EDT.Summon RuneSummon = EDT.Summon.Summon_Rune_Blade;

		// 마지막으로 적용한 무기 — 무기를 바꿨을 때만 소환물을 버린다(강화·승급 재적용은 이어 간다).
		private long _weaponUid;

		public HeroAspectStage Stage => HeroAspectStage.Skill;

		public string SourceKey => Source;

		public void ApplyTo(Hero hero)
		{
			if (hero == null || hero.Stats == null)
			{
				return;
			}

			EquipmentInstance instance = getEquippedWeapon();
			Table_Equipment.Row weapon = (instance != null) ? instance.Equipment : null;

			// 애니메이터 오버라이드는 무기를 벗은 경우도 되돌려야 하므로 무기 판정보다 먼저 끝낸다.
			applyAnimController(hero, weapon);

			discardOldWeaponSummons(hero, instance);
			hero.Stamina.SetWeapon(weapon);

			if (weapon != null)
			{
				registerSkill(hero, weapon.NormalAttackSkill, Source);
			}

			registerSlots(hero, Account.Instance.Runes);
			hero.Runes.Set(Account.Instance.Runes);
		}

		public void RemoveFrom(Hero hero)
		{
			if (hero == null)
			{
				return;
			}

			// 스탯과 스킬을 함께 지운다.
			// SkillContainer.Unregister 는 Passive 가 남긴 StatChange 를 되돌리지 않으므로,
			// 스탯 쪽을 따로 지우지 않으면 슬롯을 바꿔도 이전 패시브 스탯이 남는다.
			if (hero.Stats != null)
			{
				hero.Stats.RemoveAllFromSource(Source);
			}

			if (hero.SkillContainer != null)
			{
				hero.SkillContainer.RemoveAllFromSource(Source);
			}

			// 룬이 부른 소환물(회전 칼날)은 스킬이 빠져도 남으므로 함께 거둔다 — 다시 등록되면 새로 부른다.
			if (SummonManager.HasInstance == true)
			{
				SummonManager.Instance.Release(hero, RuneSummon);
			}
		}

		// ── 내부 ──────────────────────────────────────────────────────

		// 무기를 바꿨으면 불러 둔 소환물을 버린다 (설계 3.2).
		private void discardOldWeaponSummons(Hero hero, EquipmentInstance weapon)
		{
			long uid = (weapon != null) ? weapon.uid : 0;
			if (uid != _weaponUid && SummonManager.HasInstance == true)
			{
				SummonManager.Instance.ReleaseAllOf(hero);
			}

			_weaponUid = uid;
		}

		// 무기별 애니메이터 오버라이드 교체.
		//
		// AC_Root 의 ATTACK/SKILL 은 빈 클립(EMPTY_*)이며, 실제 모션은 AOC 가 갈아끼운다.
		// 되돌리기를 RemoveFrom 이 아니라 여기서 하는 이유 — Reapply 는 RemoveFrom → ApplyTo 를
		// 연달아 부르므로, 양쪽에서 건드리면 한 사이클에 컨트롤러가 두 번 바뀌고 트리거 리셋도 중복된다.
		private void applyAnimController(Hero hero, Table_Equipment.Row weapon)
		{
			UnitAnimator animator = hero.GetComponent<UnitAnimator>();
			if (animator == null)
			{
				return;
			}

			if (weapon == null)
			{
				animator.RestoreBaseController();
				return;
			}

			RuntimeAnimatorController controller = WeaponCatalog.GetAnimController(weapon.AnimControllerName);
			if (controller == null)
			{
				// 이름이 비었거나 프리로드 누락 — GetAnimController 가 이미 로그를 남겼다.
				animator.RestoreBaseController();
				return;
			}

			animator.SetController(controller);
		}

		// 장착 무기. 미착용이거나 무기가 아니면 null.
		private EquipmentInstance getEquippedWeapon()
		{
			Loadout loadout = Account.Instance.Loadout;
			if (loadout == null)
			{
				return null;
			}

			EquipmentInstance weapon = loadout.GetEquipped(EquipSlotTypes.Weapon);
			if (weapon == null || weapon.Equipment == null || weapon.Equipment.WeaponType == WeaponType.None)
			{
				return null;
			}

			return weapon;
		}

		// 슬롯에 낀 룬 중 효과가 있는 스킬만 등록한다 — 룬이 스스로 발동하는 공격이다 (설계 12.1).
		// 효과가 없는 룬(무기 계열 · 모듈형 특수기 계열 · 코드 처리 룬)은 SkillResolver · HeroRunes 가 맡는다 (설계 12.6).
		private void registerSlots(Hero hero, RuneBook book)
		{
			for (int i = 0; i < RuneRules.SlotCount; i++)
			{
				int id = book.GetSlot(i);
				if (id == 0)
				{
					continue;
				}

				Table_Rune.Row row = RuneCatalog.Get(id);
				if (row == null)
				{
					Debug.LogWarning($"[SkillAspect] 테이블에 없는 룬이 슬롯에 있습니다 — 등록하지 않음: slot:{i} id:{id}");
					continue;
				}

				Table_Skill.Row skill = Table_Skill.Get(row.SkillID);
				if (skill == null || (skill.EffectID_01 == EDT.SkillEffect.None && skill.EffectID_02 == EDT.SkillEffect.None))
				{
					continue;
				}

				registerSkill(hero, row.SkillID, Source);
			}
		}

		private void registerSkill(Hero hero, EDT.Skill skill, string source)
		{
			if (skill == EDT.Skill.None || hero.SkillContainer == null)
			{
				return;
			}

			hero.SkillContainer.Register(skill, source);
		}
	}
}
