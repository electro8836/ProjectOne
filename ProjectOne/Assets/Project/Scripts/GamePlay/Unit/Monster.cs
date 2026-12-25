using EDT;
using UnityEngine;
using ProjectOne.Combat;
using ProjectOne.Event;
using ProjectOne.Shared;
using ProjectOne.Utils;

namespace ProjectOne.Unit
{
	[RequireComponent(typeof(UnitMover), typeof(UnitAnimator))]
	public class Monster : UnitBase, IDamageable, IPoolable
	{
		private const string MutationSource = "Mutation";

		// 걸린 방 변이(없으면 null) / 상태이상 면역 효과가 붙었는가 (월드진행 설계 4.7). 스폰마다 지운다.
		private RoomMutation _mutation;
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

		// 처치되면 나뉘는 몬스터만 갖는다 (SplitOnDeath)
		private SplitOnDeath _split;

		// 정면 방패를 든 몬스터만 갖는다 (DirectionalGuard)
		private DirectionalGuard _guard;

		public DirectionalGuard Guard
		{
			get { return _guard; }
		}

		protected override void Awake()
		{
			base.Awake();
			_split = GetComponent<SplitOnDeath>();
			_guard = GetComponent<DirectionalGuard>();
		}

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
		// 페이즈는 피해로만 진행되므로 체력으로 함께 잡힌다. 필드 스포너가 보스 재스폰 여부를 이걸로 본다.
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
		public void SetSpawnRewardGroup(int groupId)
		{
			SpawnRewardGroupId = groupId;

			if (_mutation != null)
			{
				_stats.RemoveAllFromSource(MutationSource);
				_mutation = null;
				_mutationStatusImmune = false;
			}
		}

		public override bool IsStatusImmune
		{
			get { return _mutationStatusImmune; }
		}

		// 방 변이 효과를 건다 — 스탯 효과는 모디파이어로, 상태이상 면역은 표시로. 최대 체력이 바뀌므로 체력을 가득 채운다.
		// 정예 출몰은 스폰 쪽(FieldDirector)이 처리한다.
		public void SetMutation(RoomMutation mutation)
		{
			if (mutation == null)
			{
				return;
			}

			_mutation = mutation;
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

		public void TakeDamage(in DamageInfo info)
		{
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
		}

		// 사망 중에서도 "처치"만 보상 대상이다 — 스테이지 정리(ClearAlive)는 풀 반환이라 여기를 타지 않는다.
		protected override void Die()
		{
			bool wasAlive = IsDead == false;
			base.Die();

			if (wasAlive == true)
			{
				EventManager.Instance.Publish(new MonsterKillEvent(GetTableID(), Level, HitCenter, SpawnRewardGroupId));
				if (_split != null)
				{
					_split.Split(HitCenter, Level, _mutation);
				}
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
