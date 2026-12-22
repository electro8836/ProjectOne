using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;
using ProjectOne.Event;
using ProjectOne.Shared;
using ProjectOne.Unit;
using ProjectOne.Unit.Stats;

namespace ProjectOne.Dungeon
{
	// 월드보스 한 판 (월드진행 설계 6장). Stage 는 보스(WorldBoss.ID)다.
	// 보스를 소환하고 쓰러뜨리면 클리어다. 제한 시간은 DungeonDirector 가 센다.
	//
	// 균열 옵션(균열 설계 5장) — 판 동안 스폰되는 몬스터 전부에 건다. 아레나에는 보스와 보스가 부르는 병사만 나오므로
	// 기믹 병사도 따로 챙기지 않아도 같은 옵션을 받는다.
	public sealed class WorldBossMode : StageModeBase
	{
		// 입장 · 다시 열기 직후 보스가 나타나기까지의 지연(초) — 히어로가 자리를 잡을 시간.
		private const float BossSpawnDelay = 2f;

		// 옵션 수정자의 출처 — 풀에서 다시 꺼낸 몬스터의 이전 옵션을 걷어 낼 때 쓴다.
		private const string OptionSource = "RiftOption";

		// 켠 옵션 중 몬스터 스탯을 바꾸는 방 변이 효과 행.
		private readonly List<Table_RoomMutation.Row> _statEffects = new List<Table_RoomMutation.Row>(4);
		private bool _subscribed;

		// 보스 전용 기믹 — 지금은 타락한 왕만 있다. 없으면 null.
		private FallenKingGimmick _gimmick;

		// 광폭화 버프 지속시간 — 판이 끝날 때까지 간다(다시 열면 풀 재사용 시 버프가 비워진다).
		private const float BerserkDuration = 9999f;

		private Monster _bossUnit;

		// 제한시간이 지나 광폭화해야 한다 / 실제로 걸었다
		private bool _berserk;
		private bool _berserkApplied;

		protected override async UniTask RunAsync(DungeonContext ctx, CancellationToken ct)
		{
			Table_WorldBoss.Row boss = Table_WorldBoss.Get(ctx.Stage);
			if (boss == null)
			{
				Debug.LogError($"[WorldBossMode] 데이터가 없습니다 — 보스 {ctx.Stage}");
				return;
			}

			collectStatEffects(ctx.WorldBossOptions);

			EventManager.Instance.Subscribe<UnitSpawnedEvent>(onUnitSpawned);
			_subscribed = true;

			await UniTask.Delay(TimeSpan.FromSeconds(BossSpawnDelay), DelayType.DeltaTime, PlayerLoopTiming.Update, ct);

			_bossUnit = await SpawnGroupRunner.SpawnMonsterAsync(boss.MonsterID, boss.MonsterLevel);
			if (_bossUnit != null && boss.MonsterID == FallenKingGimmick.MonsterId)
			{
				_gimmick = new FallenKingGimmick(_bossUnit, boss.MonsterLevel, WorldBossRules.HasOption(ctx.WorldBossOptions, FallenKingGimmick.RoyalGuardOptionId));
			}

			// 기믹이 부른 병사·수정도 몬스터라 보스가 쓰러지면 기믹이 먼저 걷어야 판이 끝난다.
			while (AreMonstersCleared() == false)
			{
				if (_gimmick != null)
				{
					_gimmick.Tick(Time.deltaTime);
				}

				if (_berserk == true && _berserkApplied == false)
				{
					tryApplyBerserk();
				}

				await UniTask.Yield(PlayerLoopTiming.Update, ct);
			}

			_result = DungeonResult.Cleared;
		}

		// 제한시간이 지났다 — DungeonDirector 가 매 프레임 부른다. 버프는 진행 루프가 건다.
		public void StartBerserk()
		{
			_berserk = true;
		}

		// 무적(페이즈 전환) 중에는 효과가 걸리지 않아 스탯이 빠진 채 남으므로 무적이 풀린 뒤에 건다.
		private void tryApplyBerserk()
		{
			if (_bossUnit == null || _bossUnit.IsDead == true || _bossUnit.BuffContainer == null)
			{
				return;
			}

			if (_bossUnit.BuffContainer.Has(EDT.Buff.BUFF_Invincible) == true)
			{
				return;
			}

			_bossUnit.BuffContainer.Apply(EDT.Buff.BUFF_WorldBoss_Berserk, BerserkDuration, 1, _bossUnit, EDT.Skill.None);
			_berserkApplied = true;
		}

		protected override void OnFinished()
		{
			if (_gimmick != null)
			{
				_gimmick.Stop();
				_gimmick = null;
			}

			if (_subscribed == true)
			{
				EventManager.Instance.Unsubscribe<UnitSpawnedEvent>(onUnitSpawned);
				_subscribed = false;
			}
		}

		// 옵션의 방 변이 효과 중 몬스터 스탯(MonsterStat)만 아레나에 건다. 정예 출몰은 통로 스폰 규칙이라 여기서는 없다.
		private void collectStatEffects(int[] options)
		{
			_statEffects.Clear();
			if (options == null)
			{
				return;
			}

			for (int i = 0; i < options.Length; i++)
			{
				Table_RoomMutation.Row effect = WorldBossRules.GetStatEffect(Table_RiftOption.Get(options[i]));
				if (effect != null)
				{
					_statEffects.Add(effect);
				}
			}
		}

		// 방 변이와 같은 스탯 수정자를 건다. 스폰 직후라 체력을 새 최대치로 채운다.
		private void onUnitSpawned(UnitSpawnedEvent e)
		{
			if (e.UnitType != UnitType.Monster || e.Unit == null || e.Unit.Stats == null)
			{
				return;
			}

			StatContainer stats = e.Unit.Stats;
			stats.RemoveAllFromSource(OptionSource);
			for (int i = 0; i < _statEffects.Count; i++)
			{
				stats.AddModifier(_statEffects[i].StatDetailID, _statEffects[i].Value, OptionSource);
			}

			if (e.Unit.Vitals != null)
			{
				e.Unit.Vitals.FullHeal();
			}
		}
	}
}
