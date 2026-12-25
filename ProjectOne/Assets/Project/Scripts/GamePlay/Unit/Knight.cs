using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.Avatar;
using ProjectOne.Items;
using ProjectOne.Utils;

namespace ProjectOne.Unit
{
	// 승급 시험 기사 (작위 설계 3.3) — 히어로와 같은 몸체 · 무기를 쓰는 몬스터.
	//
	// 외형 · 무기 · 마나 · 특수공격은 Knight 표(ID = 몬스터 ID)가 정한다.
	// 마나는 평타가 히어로에게 피해를 줄 때만 차고(막기 · 회피 제외), 가득 차면 KnightBehavior 가 특수공격을 쓴다.
	// 오라 버프가 붙어 있는 동안은 마나가 차지 않는다.
	[RequireComponent(typeof(HeroAvatar), typeof(HeroWeapon))]
	public class Knight : Monster
	{
		private const float MaxMana = 100f;

		// 이 체력 비율 아래에서 마나 회복이 LowHpManaRate 배가 된다 (7 · 8번째 기사)
		private const float LowHpRatio = 0.5f;

		private const string ChargeVfx = "PixelFx_kn-charge";

		private Table_Knight.Row _profile;
		private HeroWeapon _weapon;
		private UnitHealthBar _healthBar;
		private VFXHandle _aura;
		private float _mana;

		// 다음에 쓸 특수공격 칸 — 두 개면 번갈아 쓴다
		private int _specialIndex;

		public bool IsManaFull
		{
			get { return _mana >= MaxMana; }
		}

		// 지금 차례의 특수공격
		public EDT.Skill NextSpecial
		{
			get
			{
				if (_profile == null)
				{
					return EDT.Skill.None;
				}

				bool useSecond = _specialIndex == 1 && _profile.Special_02 != EDT.Skill.None;
				return useSecond == true ? _profile.Special_02 : _profile.Special_01;
			}
		}

		public override bool IsStatusImmune
		{
			get { return true; }
		}

		// 오라가 붙어 있는가 — 기사에게 붙는 이로운 버프는 오라뿐이다.
		public bool HasAura
		{
			get
			{
				IReadOnlyList<EDT.Buff> active = _buffContainer.GetActive();
				for (int i = 0; i < active.Count; i++)
				{
					Table_Buff.Row row = Table_Buff.Get(active[i]);
					if (row != null && row.IsDebuff == false)
					{
						return true;
					}
				}

				return false;
			}
		}

		protected override void Awake()
		{
			base.Awake();
			_weapon = this.GetComponent<HeroWeapon>();
			_healthBar = this.GetComponentInChildren<UnitHealthBar>(true);
		}

		// 기사 행 설정 — 풀 생성 시 1회. 외형과 무기를 입힌다.
		public void SetProfile(Table_Knight.Row row)
		{
			_profile = row;
			if (row == null)
			{
				Debug.LogError($"[Knight] Knight 표에 없는 몬스터입니다 — {GetTableID()}");
				return;
			}

			HeroAvatar avatar = this.GetComponent<HeroAvatar>();
			avatar.ApplyBodySet(AvatarCatalog.GetBodySet(row.BodySet));
			avatar.ApplyWeaponModel(AvatarCatalog.GetWeaponModel(row.WeaponModel));
			_weapon.SetHoldData(AvatarCatalog.GetWeaponHold(row.WeaponHold));
			_weapon.SetFxSet(AvatarCatalog.GetWeaponFxSet(row.WeaponFX));
			_animator.SetController(WeaponCatalog.GetAnimController(row.AnimController));
		}

		// 평타가 히어로에게 피해를 줬다 — SkillEffectApplier 가 부른다.
		public void OnNormalHit()
		{
			if (_profile == null || HasAura == true)
			{
				return;
			}

			float gain = _profile.ManaOnHit;
			if (_vitals.Hp < _stats.GetStat(Stat.Stat_MaxHp) * LowHpRatio)
			{
				gain *= _profile.LowHpManaRate;
			}

			_mana = Mathf.Min(MaxMana, _mana + gain);
		}

		// 특수공격을 썼다 — 마나를 비우고 차례를 넘긴다. 몸이 번쩍여 특수공격임을 알린다.
		public void OnSpecialUsed()
		{
			_mana = 0f;
			_specialIndex = 1 - _specialIndex;
			_animator.TriggerHitFlash();
			VFXManager.Instance.PlayOneShot(ChargeVfx, new Vector3(HitCenter.x, HitCenter.y, transform.position.z));
		}

		// Hero.ManualTick 과 같은 순서 — base 가 좌우 반전까지 끝낸 뒤에 무기를 돌린다.
		public override void ManualTick(float dt)
		{
			_animator.SetFlipHeld(_weapon.HoldsFlip);
			base.ManualTick(dt);

			if (IsDead == false)
			{
				if (_healthBar != null)
				{
					_healthBar.SetManaRatio(_mana / MaxMana);
				}

				syncAura();
				bool aimFollows = _mover.IsFacingLocked == true || SkillContainer.IsInAction == true;
				_weapon.Tick(_mover.Facing, aimFollows, dt);
			}

			_weapon.SyncSorting();
		}

		protected override void Die()
		{
			base.Die();
			_weapon.SetVisible(false);
			releaseAura();
		}

		public override void OnSpawnReset(Vector3 pos)
		{
			base.OnSpawnReset(pos);
			_mana = 0f;
			_specialIndex = 0;
			_weapon.SetVisible(true);
			releaseAura();
		}

		protected override void OnDisable()
		{
			base.OnDisable();
			if (_aura != null && VFXManager.HasInstance == true)
			{
				VFXManager.Instance.ReleaseNextFrame(_aura);
			}

			_aura = null;
		}

		// 오라 이펙트를 버프가 붙어 있는 동안만 유지한다.
		private void syncAura()
		{
			bool active = HasAura;
			if (active == (_aura != null))
			{
				return;
			}

			if (active == false)
			{
				releaseAura();
				return;
			}

			_aura = VFXManager.Instance.Attach(_profile.AuraVFX, transform, ColliderOffset);
		}

		private void releaseAura()
		{
			if (_aura == null)
			{
				return;
			}

			if (VFXManager.HasInstance == true)
			{
				VFXManager.Instance.Release(_aura);
			}

			_aura = null;
		}
	}
}
