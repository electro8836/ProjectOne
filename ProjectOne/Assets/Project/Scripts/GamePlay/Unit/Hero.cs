using EDT;
using UnityEngine;
using ProjectOne.Combat;
using ProjectOne.Event;
using ProjectOne.Items;
using ProjectOne.Skill;
using ProjectOne.UserData;

namespace ProjectOne.Unit
{
	[RequireComponent(typeof(UnitMover), typeof(UnitAnimator))]
	public class Hero : UnitBase, IDamageable
	{
		// 스킬 리졸브 캐시 — 히어로만 모디파이어 출처(스킬 트리·장비)를 가진다 (스킬 설계 11.1).
		private readonly SkillResolver _skillResolver = new SkillResolver();

		public SkillResolver SkillResolver
		{
			get { return _skillResolver; }
		}

		// 각인 효과(투지 · 지배 · 위압 · 패도). 값은 TalentAspect 가 넣는다.
		private HeroEngrave _engrave;

		public HeroEngrave Engrave
		{
			get { return _engrave; }
		}

		// 코드로 처리하는 룬 효과(흡혈 · 거울 · 보호막). 값은 SkillAspect 가 넣는다.
		private HeroRunes _runes;

		public HeroRunes Runes
		{
			get { return _runes; }
		}

		// 스태미나와 특수기. 무기는 SkillAspect 가 넣는다.
		private HeroStamina _stamina;

		public HeroStamina Stamina
		{
			get { return _stamina; }
		}

		// 머리 위 체력바 — 아래 보조 게이지에 스태미나를 그린다.
		private UnitHealthBar _healthBar;

		// 무기 조준·배치 — 무기를 손에서 분리한 프리팹만 붙는다. 없으면 null.
		private HeroWeapon _weapon;

		public HeroWeapon Weapon
		{
			get { return _weapon; }
		}

		// 플레이어가 직접 이동하는 방향(조이스틱·키보드·문 화살표) — 자동전투 이동은 포함하지 않는다. HeroController 가 매 프레임 설정한다.
		private Vector2 _manualMove;

		public Vector2 ManualMove
		{
			get { return _manualMove; }
		}

		public bool IsManualMoving
		{
			get { return _manualMove.sqrMagnitude >= 0.01f; }
		}

		public void SetManualMove(Vector2 move)
		{
			_manualMove = move;
		}

		protected override void Awake()
		{
			base.Awake();
			_weapon = this.GetComponent<HeroWeapon>();
			_engrave = new HeroEngrave(this);
			_stamina = new HeroStamina(this);
			_runes = new HeroRunes(this);
			_healthBar = this.GetComponentInChildren<UnitHealthBar>(true);
		}

		// base 가 UnitAnimator 좌우 반전까지 끝낸 뒤에 무기를 돌린다 — 반전 결과로 조준각을 구한다.
		public override void ManualTick(float dt)
		{
			// 공격 모션이 도는 동안 몸 반전을 보류한다(지난 프레임 무기 상태 기준)
			if (_weapon != null && _animator != null)
			{
				_animator.SetFlipHeld(_weapon.HoldsFlip);
			}

			base.ManualTick(dt);

			if (IsDead == false)
			{
				_engrave.Tick(dt);
				_stamina.Tick(dt);
				_runes.Tick(dt);
				if (_healthBar != null)
				{
					_healthBar.SetBreakRatio(_stamina.DisplayRatio);
				}
			}

			if (_weapon != null && _mover != null && IsDead == false)
			{
				// 조준 잠금 중이거나, 잠그지 않는 행동(대상 지정 평타 — 소총·수리검) 중이면 무기가 facing 을 따른다
				bool aimFollows = _mover.IsFacingLocked == true || (SkillContainer != null && SkillContainer.IsInAction == true);
				_weapon.Tick(_mover.Facing, aimFollows, dt);
			}

			// 정렬은 사망 후에도 몸과 함께 따라가야 하므로 생존과 무관하게 맞춘다
			if (_weapon != null)
			{
				_weapon.SyncSorting();
			}
		}

		// 사망 모션은 쓰러지는데 무기는 공중에 남으므로 숨긴다
		protected override void Die()
		{
			base.Die();
			_engrave.OnDied();
			_stamina.OnDied();
			_runes.OnDied();

			if (_weapon != null)
			{
				_weapon.SetVisible(false);
			}
		}

		public override void OnSpawnReset(Vector3 pos)
		{
			base.OnSpawnReset(pos);

			if (_weapon != null)
			{
				_weapon.SetVisible(true);
			}
		}

		public override UnitType GetUnitType()
		{
			return UnitType.Hero;
		}

		// 장착 무기 행이 근접/원거리를 결정한다. 무기를 바꾸면 즉시 뒤집힌다 (스킬 설계 10.4).
		public override WeaponRangeType RangeType
		{
			get
			{
				EquipmentInstance weapon = Account.Instance.Loadout.GetEquipped(EquipSlotTypes.Weapon);
				return (weapon != null && weapon.Equipment != null) ? weapon.Equipment.RangeType : WeaponRangeType.None;
			}
		}

		public override ResolvedSkill Resolve(EDT.Skill id)
		{
			return _skillResolver.Resolve(id);
		}

		public void TakeDamage(in DamageInfo info)
		{
			// 보호막이 먼저 막는다 (룬 수호 결계석) — 피해 숫자는 실제로 깎인 체력으로 낸다
			int remaining = Mathf.RoundToInt(_runes.AbsorbShield(info.Damage));
			DamageInfo hit = info;
			hit.Damage = remaining;
			HandleHit(hit);
			float damage = remaining;

			if (_vitals != null)
			{
				bool revive = false;

				if (_vitals.IsHpZero == false && _vitals.Hp <= damage && _skillContainer != null && _skillContainer.CanTriggerFatal() == true)
				{
					// 기사회생(장비 효과) — 체력 1을 남긴 뒤 회복을 시전한다.
					damage = Mathf.Max(0f, _vitals.Hp - 1f);
					revive = true;
				}

				_vitals.ModifyHp(-damage);
				if (revive == true)
				{
					_skillContainer.TryTriggerFatal();
				}

				if (_vitals.IsHpZero)
				{
					Die();
				}
			}
		}

		// 자기 체력을 깎는다 (룬 피의 서약) — 보호막 · 막기 · 회피 · 넉백 없이 체력에서 바로 깎고 피해 숫자만 낸다.
		// 피격 발동은 호출자가 낸다. 죽을 만큼은 깎지 않는 것이 호출자의 책임이다.
		public void TakeSelfDamage(int damage, EDT.Skill skillId)
		{
			if (IsDead == true || _vitals == null || damage <= 0)
			{
				return;
			}

			EventManager.Instance.Publish(new DamageTakenEvent(this, this, damage, (int)skillId, false));
			_vitals.ModifyHp(-damage);
		}
	}
}
