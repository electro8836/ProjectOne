using EDT;
using UnityEngine;
using ProjectOne.Items;
using ProjectOne.SkillBooks;
using ProjectOne.Shared;
using ProjectOne.Summons;
using ProjectOne.UserData;

namespace ProjectOne.Unit
{
	// 히어로의 보유 스킬과 무기 애니메이터를 굽는 Aspect (스킬성장 설계 8.1).
	//
	//   장착 무기의 NormalAttackSkill   평타
	//   장착 무기의 EquipSkill          장비 스킬 (1티어 무기는 없다)
	//   공용 스킬 슬롯의 연쇄 모듈      연쇄 모듈이 만들어 내는 공격 (설계 8.1)
	//
	// 공용 스킬 모듈 값과 레벨·승급 수치는 여기서 넣지 않는다 — SkillResolver 가 리졸브 사본에 반영한다 (설계 8.4·12.6).
	public sealed class SkillAspect : IHeroAspect
	{
		public const string Source = "SkillBook";

		// 장비 스킬의 출처 — SkillContainer 가 "평타에만 반응하는 스킬"을 이 출처로 가린다 (설계 3.2 자기 발동 금지).
		public const string WeaponSource = "WeaponSkill";

		// 마지막으로 적용한 무기와 그 장비 스킬 — 무기를 바꿨을 때만 쿨타임을 버린다(강화·승급 재적용은 이어 간다).
		private long _weaponUid;
		private EDT.Skill _weaponSkill = EDT.Skill.None;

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

			discardOldWeaponCooldown(hero, instance);

			if (weapon != null)
			{
				registerSkill(hero, weapon.NormalAttackSkill, Source);
				registerSkill(hero, weapon.EquipSkill, WeaponSource);
			}

			registerSlots(hero, Account.Instance.Skills);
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
				hero.Stats.RemoveAllFromSource(WeaponSource);
			}

			if (hero.SkillContainer != null)
			{
				hero.SkillContainer.RemoveAllFromSource(Source);
				hero.SkillContainer.RemoveAllFromSource(WeaponSource);
			}
		}

		// ── 내부 ──────────────────────────────────────────────────────

		// 무기를 바꿨으면 이전 장비 스킬의 남은 쿨타임과 불러 둔 소환물을 버린다 (설계 3.2).
		private void discardOldWeaponCooldown(Hero hero, EquipmentInstance weapon)
		{
			long uid = (weapon != null) ? weapon.uid : 0;
			if (uid != _weaponUid && hero.SkillContainer != null)
			{
				hero.SkillContainer.DiscardRetainedCooldown(_weaponSkill);

				// 히어로의 소환물은 장비 스킬이 부른 것뿐이다.
				if (SummonManager.HasInstance == true)
				{
					SummonManager.Instance.ReleaseAllOf(hero);
				}
			}

			_weaponUid = uid;
			_weaponSkill = (weapon != null) ? weapon.Equipment.EquipSkill : EDT.Skill.None;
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

		// 슬롯 4칸에 낀 연쇄 모듈만 스킬로 등록한다 — 연쇄 모듈이 만들어 내는 공격이다 (설계 8.1).
		// 나머지 모듈은 스킬로 등록하지 않고 SkillResolver 가 평타·장비 스킬에 붙인다 (설계 12.6).
		private void registerSlots(Hero hero, SkillBook book)
		{
			for (int i = 0; i < SkillRules.SlotCount; i++)
			{
				int id = book.GetSlot(i);
				if (id == 0)
				{
					continue;
				}

				Table_CommonSkill.Row row = CommonSkillCatalog.Get(id);
				if (row == null)
				{
					Debug.LogWarning($"[SkillAspect] 테이블에 없는 공용 스킬이 슬롯에 있습니다 — 등록하지 않음: slot:{i} id:{id}");
					continue;
				}

				if (row.Category != ModuleCategory.Chain)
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
