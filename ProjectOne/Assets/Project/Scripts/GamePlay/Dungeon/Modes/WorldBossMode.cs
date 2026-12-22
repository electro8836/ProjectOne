using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;
using ProjectOne.CameraSystem;
using ProjectOne.Event;
using ProjectOne.Shared;
using ProjectOne.Map;
using ProjectOne.Unit;
using ProjectOne.Unit.Stats;

namespace ProjectOne.Dungeon
{
	// 균열 한 판 (균열 설계 1.3 · 3장, 월드진행 설계 6장). Stage 는 보스(WorldBoss.ID)다.
	// 통로를 지나 보스 포탈에 닿으면 아레나로 넘어가 보스를 소환하고, 쓰러뜨리면 클리어다.
	// 제한 시간은 DungeonDirector 가 세고, 통로에 있는 동안은 멈춰 둔다.
	// 한 판에 포탈 3번 — 쓰러지면 포탈 하나를 쓰고 마지막으로 지난 자리(보스 구역이면 아레나 입구)에서 다시 시작한다(설계 4.3).
	//
	// 균열 옵션(균열 설계 5장) — 판 동안 스폰되는 몬스터 전부(통로 무리 · 보스 · 기믹 병사)에 건다.
	public sealed class WorldBossMode : StageModeBase
	{
		// 보스 구역에 들어온 뒤 보스가 나타나기까지의 지연(초) — 히어로가 자리를 잡을 시간.
		private const float BossSpawnDelay = 2f;

		// 한 판의 포탈 수 (설계 4.3)
		public const int PortalCount = 3;

		private RiftCorridor _corridor;
		private int _portalsLeft = PortalCount;
		private int _chestsOpened;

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

			await runCorridorAsync(boss, ctx, ct);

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

		// 통로에서 판이 끝났다(실패 · 나가기) — 그때까지 바닥에 남은 전리품도 갖고 나간다(설계 4.3 · 7.2).
		// 디렉터가 바닥 드랍을 비우기(cleanupAll) 전에 부른다. 통로를 이미 지났으면 보스 포탈에서 주웠으므로 할 일이 없다.
		public void CollectCorridorDrops()
		{
			// 종료 중(씬 해제)에는 DropManager 가 먼저 사라질 수 있다.
			if (_corridor != null && DropManager.HasInstance == true)
			{
				DropManager.Instance.CollectAllRewardDrops();
			}
		}

		// 통로에서 연 보물상자 수 — 정산 요청에 싣는다.
		public int ChestsOpened => _chestsOpened;

		// 남은 포탈 — HUD 가 읽는다.
		public int PortalsLeft => _portalsLeft;

		// 쓰러졌다 — 남은 포탈이 있으면 하나 쓰고 다시 시작한다(true). 3번 다 쓴 뒤에 쓰러지면 판이 닫힌다(false).
		public bool TryUsePortal()
		{
			if (_portalsLeft <= 0)
			{
				return false;
			}

			_portalsLeft--;
			return true;
		}

		// 다시 시작할 자리 — 통로면 마지막으로 지난 웨이포인트, 보스 구역이면 아레나 입구.
		public Vector2 RespawnPosition
		{
			get { return (_corridor != null) ? _corridor.RespawnPosition : DungeonDirector.HeroStartPosition; }
		}

		// 통로를 만들어 히어로를 세우고, 보스 포탈에 닿을 때까지 진행한다. 닿으면 통로를 걷고 아레나 입구로 옮긴다.
		// 통로를 만들지 못하면(템플릿 방 없음) 바로 아레나에서 싸운다.
		private async UniTask runCorridorAsync(Table_WorldBoss.Row boss, DungeonContext ctx, CancellationToken ct)
		{
			RiftChain.ClearStats();
			Hero hero = findHero();
			if (hero == null)
			{
				return;
			}

			// 통로를 만드는 동안(프리펩 로드)부터 보스 시계를 멈춘다.
			DungeonDirector.Instance.HoldTimeLimit(true);
			int seed = (ctx.WorldBossRunId != 0) ? ctx.WorldBossRunId : Environment.TickCount;
			_corridor = await RiftCorridor.CreateAsync(boss, seed, WorldBossRules.GetEliteMultiplier(ctx.WorldBossOptions), ctx.WorldBossChests, ct);
			// 통로를 만들지 못하면 아레나에서 바로 싸운다 — 다시 열기 판이면 히어로가 이전 통로 자리에 있으므로 옮긴다.
			if (_corridor == null)
			{
				moveHero(hero, DungeonDirector.HeroStartPosition);
				DungeonDirector.Instance.HoldTimeLimit(false);
				return;
			}

			moveHero(hero, _corridor.StartPosition);
			RiftChain.Begin(this, hero, WorldBossRules.GetBonusPermille(ctx.WorldBossOptions));
			while (_corridor.Tick(hero) == false)
			{
				RiftChain.Tick(Time.deltaTime);
				_chestsOpened = _corridor.ChestsOpened;
				await UniTask.Yield(PlayerLoopTiming.Update, ct);
			}

			// 포탈에 닿은 프레임에 연 상자도 센다.
			_chestsOpened = _corridor.ChestsOpened;

			RiftChain.End(this);

			// 남은 통로 몬스터는 따라오지 않는다 — 판 클리어(남은 몬스터 0)를 보스 구역 기준으로 센다.
			// 소환 중인 무리가 있으면 다 나온 뒤에 걷는다 — ClearAlive 뒤에 나온 몬스터는 남은 수 셈에서 빠져 클리어 판정을 흐트러뜨린다.
			// 상한은 두지 않는다: 소환은 실패해도 null 로 끝나 소환 중 수가 줄고(MonsterSpawnManager.SpawnOneShotAsync), 판이 끝나면 ct 로 멈춘다.
			while (_corridor.IsSpawning == true)
			{
				await UniTask.Yield(PlayerLoopTiming.Update, ct);
			}

			MonsterSpawnManager.Instance.ClearAlive();

			// 통로 바닥에 남은 전리품은 자동으로 줍는다(균열 설계 7.2) — 보스 구역으로 따라오지 않는다.
			if (DropManager.HasInstance == true)
			{
				DropManager.Instance.CollectAllRewardDrops();
			}

			_corridor.Release();
			_corridor = null;
			moveHero(hero, DungeonDirector.HeroStartPosition);
			DungeonDirector.Instance.HoldTimeLimit(false);
		}

		private static Hero findHero()
		{
			IReadOnlyList<UnitBase> heroes = UnitManager.Instance.GetByType(UnitType.Hero);
			return (heroes.Count > 0) ? heroes[0] as Hero : null;
		}

		// 자리가 바뀌어 카메라가 이전 자리에서 끌려오지 않게 즉시 붙인다.
		private static void moveHero(Hero hero, Vector2 pos)
		{
			hero.transform.position = pos;
			CameraManager.Instance.SetFollowTarget(hero.transform);

			// 그리드가 바뀌면 칸 좌표가 같을 수 있어 디렉터의 "칸이 바뀔 때만 굽기"에 걸리지 않는다 — 옮긴 자리에서 바로 굽는다.
			MapManager.Instance.BakeFlowField(pos);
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
			RiftChain.End(this);

			if (_corridor != null)
			{
				_corridor.Release();
				_corridor = null;
			}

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

		// 옵션의 방 변이 효과 중 몬스터 스탯(MonsterStat)은 통로 · 아레나 몬스터에 건다. 정예 출몰은 통로 배치(RiftLayout)가 맡는다.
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
