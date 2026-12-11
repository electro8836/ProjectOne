using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;
using ProjectOne.Event;
using ProjectOne.Unit;
using ProjectOne.Unit.Stats;

namespace ProjectOne.Dungeon
{
	// 월드보스 한 판 (월드진행 설계 6장). Stage 는 보스(WorldBoss.ID)다.
	// 보스를 소환하고 쓰러뜨리면 클리어다. 제한 시간은 DungeonDirector 가 센다.
	//
	// 배율(6.2) — 판 동안 스폰되는 몬스터 전부에 건다. 아레나에는 보스와 보스가 부르는 병사만 나오므로
	// 기믹 병사도 따로 챙기지 않아도 같은 배율을 받는다.
	public sealed class WorldBossMode : StageModeBase
	{
		// 입장 · 재소환 직후 보스가 나타나기까지의 지연(초) — 히어로가 자리를 잡을 시간.
		private const float BossSpawnDelay = 2f;

		// 배율 수정자의 출처 — 풀에서 다시 꺼낸 몬스터의 이전 배율을 걷어 낼 때 쓴다.
		private const string MultiplierSource = "WorldBossMultiplier";

		private Table_WorldBossMultiplier.Row _multiplier;
		private bool _subscribed;

		protected override async UniTask RunAsync(DungeonContext ctx, CancellationToken ct)
		{
			Table_WorldBoss.Row boss = Table_WorldBoss.Get(ctx.Stage);
			_multiplier = Table_WorldBossMultiplier.Get(ctx.WorldBossMultiplier);
			if (boss == null || _multiplier == null)
			{
				Debug.LogError($"[WorldBossMode] 데이터가 없습니다 — 보스 {ctx.Stage} 배수 {ctx.WorldBossMultiplier}");
				return;
			}

			EventManager.Instance.Subscribe<UnitSpawnedEvent>(onUnitSpawned);
			_subscribed = true;

			await UniTask.Delay(TimeSpan.FromSeconds(BossSpawnDelay), DelayType.DeltaTime, PlayerLoopTiming.Update, ct);

			SpawnGroupRunner.SpawnMonster(boss.MonsterID, boss.MonsterLevel);

			// ActiveCount 는 스폰 요청 즉시 오르므로 소환 직후 조기 참이 되지 않는다.
			await UniTask.WaitUntil(AreMonstersCleared, PlayerLoopTiming.Update, ct);

			_result = DungeonResult.Cleared;
		}

		protected override void OnFinished()
		{
			if (_subscribed == true)
			{
				EventManager.Instance.Unsubscribe<UnitSpawnedEvent>(onUnitSpawned);
				_subscribed = false;
			}
		}

		// 체력은 크게, 공격력은 조금 — 배율 표 그대로 증폭(Amp) 계층에 곱한다. 스폰 직후라 체력을 새 최대치로 채운다.
		private void onUnitSpawned(UnitSpawnedEvent e)
		{
			if (e.UnitType != UnitType.Monster || e.Unit == null || e.Unit.Stats == null)
			{
				return;
			}

			StatContainer stats = e.Unit.Stats;
			stats.RemoveAllFromSource(MultiplierSource);
			stats.AddModifier(StatDetail.StatDetail_MaxHp_Amp, _multiplier.HpRate - 1f, MultiplierSource);
			stats.AddModifier(StatDetail.StatDetail_Atk_Amp, _multiplier.AtkRate - 1f, MultiplierSource);

			if (e.Unit.Vitals != null)
			{
				e.Unit.Vitals.FullHeal();
			}
		}
	}
}
