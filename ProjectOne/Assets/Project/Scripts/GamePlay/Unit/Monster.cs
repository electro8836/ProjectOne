using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.Combat;
using ProjectOne.Event;
using ProjectOne.Map;
using ProjectOne.Utils;

namespace ProjectOne.Unit
{
	[RequireComponent(typeof(UnitMover), typeof(UnitAnimator))]
	public class Monster : UnitBase, IDamageable, IPoolable
	{
		private const string BountySource = "Bounty";
		private const string MutationSource = "Mutation";

		// 방 변이가 걸린 개체인가 / 상태이상 면역 효과가 붙었는가 (월드진행 설계 4.7). 스폰마다 지운다.
		private bool _mutated;
		private bool _mutationStatusImmune;

		// 스폰 원점 — 리쉬(복귀) 판정과 필드 개체 리젠의 기준이다 (몬스터 설계 5장 · 8장).
		// 풀에서 재사용되므로 스폰마다 다시 찍힌다.
		public Vector3 SpawnOrigin { get; private set; }

		// 몬스터 등급. 보스 피해 보너스 판정과 HP바·이름표 표시 규칙이 이 값을 본다 (설계 2장).
		public override MonsterType MonsterType
		{
			get { return _monsterType; }
		}

		private MonsterType _monsterType = MonsterType.None;

		// 지역 드랍 그룹 — MonsterSpawn.RewardGroupID (보상 설계 9장).
		// 같은 몬스터라도 어느 스폰 조합에서 나왔느냐에 따라 드랍이 달라지므로 스폰 시점에 주입한다.
		// 고유 드랍(Monster.RewardGroupID)은 원형이 소유하므로 여기 두지 않는다.
		public int SpawnRewardGroupId { get; private set; }

		// 필드보스 표시 — DailyReset 스폰으로 나온 개체만 (필드, 스폰 행)을 갖는다. 0 이면 필드보스가 아니다.
		// 처치 보상은 배치 정산이 아니라 FieldBossKill 로 즉시 정산된다.
		public int FieldBossFieldId { get; private set; }
		public int FieldBossSpawnId { get; private set; }

		// 수배 몬스터 표시 — 수배 의뢰로 나온 개체만 true. 경험치 · 드랍 · 방 게이지 없이 수배 정산으로 간다(계급 설계 4.6).
		public bool IsBounty { get; private set; }

		// 필드보스 구역 — 히어로가 이 안에 있을 때만 싸울 수 있다. 밖이면 보스는 초기화되고 피해를 받지 않는다.
		// 필드보스만 갖는다. null 이면 구역 규칙이 없다(던전 보스·일반 몬스터).
		public BossArea BossArea { get; private set; }

		// 브레이크 게이지 — 엘리트/보스만 가진다. MonsterPool 이 등급을 보고 붙여 준다.
		private MonsterBreak _break;

		public override UnitType GetUnitType()
		{
			return UnitType.Monster;
		}

		// 스폰 시 위치를 확정하고 AI 앵커를 그 자리에 고정한다.
		public void SetSpawnOrigin(Vector3 origin)
		{
			SpawnOrigin = origin;

			if (_brain != null)
			{
				_brain.ResetForSpawn(new Vector2(origin.x, origin.y));
			}
		}

		// 싸운 흔적이 있는가 — 깨어났거나 타겟을 잡았거나 체력이 깎였다.
		// 페이즈·브레이크는 피해로만 진행되므로 체력으로 함께 잡힌다. 필드 스포너가 보스 재스폰 여부를 이걸로 본다.
		public bool HasFought()
		{
			if (_brain != null && (_brain.Blackboard.Provoked == true || _brain.Blackboard.Target != null))
			{
				return true;
			}

			return _vitals != null && _vitals.Hp < _stats.GetStat(Stat.Stat_MaxHp);
		}

		// 원형 정보 주입 — 풀 생성 시 1회. 레벨과 달리 스폰마다 바뀌지 않는다.
		public void SetMonsterType(MonsterType type)
		{
			_monsterType = type;
		}

		// 지역 드랍 그룹 주입 — 스폰마다 바뀐다(풀 재사용이므로 매번 덮어써야 한다).
		// 스폰마다 불리므로 필드보스 표시도 여기서 지운다 — 필드보스면 스포너가 스폰 직후 다시 표시한다.
		public void SetSpawnRewardGroup(int groupId)
		{
			SpawnRewardGroupId = groupId;
			FieldBossFieldId = 0;
			FieldBossSpawnId = 0;
			BossArea = null;

			// 풀 재사용 — 같은 레벨로 다시 꺼내면 스탯 컨테이너를 새로 만들지 않으므로 이전 생의 수배 특성 스탯을 직접 걷는다.
			if (IsBounty == true)
			{
				_stats.RemoveAllFromSource(BountySource);
				IsBounty = false;
			}

			if (_mutated == true)
			{
				_stats.RemoveAllFromSource(MutationSource);
				_mutated = false;
				_mutationStatusImmune = false;
			}
		}

		public override bool IsStatusImmune
		{
			get { return _mutationStatusImmune; }
		}

		// 방 변이 효과를 건다 — 스탯 효과는 모디파이어로, 상태이상 면역은 표시로. 최대 체력이 바뀌므로 체력을 가득 채운다.
		// 정예 출몰은 스폰 쪽(FieldDirector)이 처리한다.
		public void SetMutation(ProjectOne.Shared.RoomMutation mutation)
		{
			if (mutation == null)
			{
				return;
			}

			_mutated = true;
			for (int i = 0; i < mutation.effects.Count; i++)
			{
				Table_RoomMutation.Row row = Table_RoomMutation.Get(mutation.effects[i]);
				if (row == null)
				{
					continue;
				}

				if (row.EffectType == RoomMutationEffect.MonsterStat)
				{
					_stats.AddModifier(row.StatDetailID, row.Value, MutationSource);
				}
				else if (row.EffectType == RoomMutationEffect.StatusImmune)
				{
					_mutationStatusImmune = true;
				}
			}

			// 공격속도 · 이동속도가 바뀌었으면 애니 재생 배속도 맞춘다.
			RefreshAnimationStats();
			if (_vitals != null)
			{
				_vitals.FullHeal();
			}
		}

		// 수배 몬스터로 표시하고 특성 스탯을 건다. 최대 체력이 바뀌므로 체력을 가득 채운다.
		public void SetBounty(IReadOnlyList<int> traits)
		{
			IsBounty = true;
			_stats.RemoveAllFromSource(BountySource);
			for (int i = 0; i < traits.Count; i++)
			{
				StatDetail detail;
				float value;
				if (ProjectOne.Shared.MonsterTraitRules.TryGetStat((ProjectOne.Shared.MonsterTrait)traits[i], out detail, out value) == true)
				{
					_stats.AddModifier(detail, value, BountySource);
				}
			}

			if (_vitals != null)
			{
				_vitals.FullHeal();
			}
		}

		public void SetFieldBoss(int fieldId, int spawnId, BossArea area)
		{
			FieldBossFieldId = fieldId;
			FieldBossSpawnId = spawnId;
			BossArea = area;
		}

		// 살아 있는 히어로가 보스 구역 안에 있는가. 구역이 없으면 false.
		public bool IsHeroInBossArea()
		{
			if (BossArea == null || UnitManager.HasInstance == false)
			{
				return false;
			}

			IReadOnlyList<UnitBase> heroes = UnitManager.Instance.GetByType(UnitType.Hero);
			for (int i = 0; i < heroes.Count; i++)
			{
				UnitBase hero = heroes[i];
				if (hero != null && hero.IsDead == false && BossArea.Contains(hero.CachedPos) == true)
				{
					return true;
				}
			}

			return false;
		}

		// 브레이크 컴포넌트 — 일반 몬스터는 null
		public MonsterBreak Break
		{
			get { return _break; }
		}

		// 브레이크 컴포넌트 주입 — 풀 생성 시 1회. 일반 몬스터는 null 로 남는다.
		public void SetBreak(MonsterBreak component)
		{
			_break = component;
		}

		public void TakeDamage(in DamageInfo info)
		{
			// 구역 밖에서 넣는 피해는 무시한다 — 맞자마자 초기화되며 피해 숫자만 깜빡이는 것을 막는다.
			if (BossArea != null && IsHeroInBossArea() == false)
			{
				return;
			}

			if (IsDead == false && _animator != null && info.IsPeriodic == false)
			{
				_animator.TriggerHitFlash();
			}

			HandleHit(in info);
			if (_vitals != null)
			{
				_vitals.ModifyHp(-info.Damage);
				if (_vitals.IsHpZero)
				{
					Die();
				}
			}

			// 브레이크 차감은 사망 판정 뒤다 — 죽은 몬스터가 기절 모션으로 넘어가면 안 된다.
			// 타격 1회당 1번 차감되므로 다단히트는 히트 수만큼 깎인다.
			if (_break != null && IsDead == false)
			{
				Table_Skill.Row skill = Table_Skill.Get((EDT.Skill)info.SkillID);
				if (skill != null && skill.BreakDamage > 0f)
				{
					// 폭군 — 히어로의 브레이크 피해 증가
					Hero hero = info.Attacker as Hero;
					_break.ApplyBreakDamage(skill.BreakDamage * ((hero != null) ? hero.Engrave.BreakScale : 1f));
				}
			}
		}

		// 사망 중에서도 "처치"만 보상 대상이다 — 스테이지 정리(ClearAlive)는 풀 반환이라 여기를 타지 않는다.
		protected override void Die()
		{
			bool wasAlive = IsDead == false;
			base.Die();

			if (wasAlive == true)
			{
				EventManager.Instance.Publish(new MonsterKillEvent(GetTableID(), Level, HitCenter, SpawnRewardGroupId, FieldBossFieldId, FieldBossSpawnId, IsBounty));
			}
		}

		public override void ManualTick(float dt)
		{
			base.ManualTick(dt);

			// 사망과 무관하게 돌린다 — 처치 타격의 플래시도 감쇠해 꺼져야 한다.
			if (_animator != null)
			{
				_animator.TickHitFlash(dt);
			}

			// 죽으면 게이지 회복도 멈춘다 — base 가 버프/스킬/AI 를 IsDead 로 거르는 것과 같은 규칙.
			if (IsDead == false && _break != null)
			{
				_break.Tick(dt);
			}
		}

		// 풀 재사용 — 이전 생의 브레이크 상태가 남으면 다음 스폰이 0 게이지로 시작한다.
		public override void OnSpawnReset(Vector3 pos)
		{
			base.OnSpawnReset(pos);

			if (_break != null)
			{
				_break.ResetForSpawn();
			}
		}

		public void OnActivate()
		{
		}

		public void OnDeactivate()
		{
		}

		void IDamageable.TakeDamage(in DamageInfo info)
		{
			TakeDamage(in info);
		}
	}
}
