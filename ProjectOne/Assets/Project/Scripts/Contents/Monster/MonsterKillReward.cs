using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.Dungeon;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Network;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.Unit;
using ProjectOne.UserData;
using ProjectOne.Utils;

namespace ProjectOne.Monsters
{
	// 몬스터 처치 보상 지급 (몬스터 설계 9장).
	//
	//   경험치 = (BaseExp + PerLevelExp × (Level - 1)) × (1000 + Stat_ExpBonus‰) / 1000  — MonsterExp.Calc
	//   드랍   = Monster.RewardGroupID(고유) + MonsterSpawn.RewardGroupID(지역) 를 **함께** 굴린다
	//
	// `Stat_ExpBonus` / `Stat_GoldDropBonus` 는 **적 처치분에만** 곱한다 — 퀘스트·던전 클리어
	// 보상은 고정값이다 (기반테이블 8.1). 그래서 던전 클리어 보상 경로(서버 권위)와 이 경로는 분리되어 있다.
	//
	// 로그인 중이면 처치를 FieldKillLedger 에 기록해 서버 배치 정산(FieldSettle)으로 올린다.
	// 경험치·드랍은 화면 반응을 위해 로컬에 먼저 반영하고, 서버는 같은 시드로 재현해 같은 값을 지급한다.
	public sealed class MonsterKillReward : MonoSingleton<MonsterKillReward>
	{
		// 전투 수명 — 다음 씬으로 따라가지 않는다.
		protected override bool Persistent => false;

		// 처치 1회의 드랍 결과 버퍼 — 지급은 메인 스레드 단일 경로라 재사용해도 안전하다.
		private readonly List<GrantedReward> _granted = new List<GrantedReward>(8);

		// 대박 보상 1건을 지급할 때 쓰는 버퍼
		private readonly List<GrantedReward> _jackpot = new List<GrantedReward>(1);

		protected override void Awake()
		{
			base.Awake();
			EventManager.Instance.Subscribe<MonsterKillEvent>(onMonsterKill);
		}

		// 인스턴스 생성만을 목적으로 하는 호출 지점 — Instance 접근이 곧 생성이라 본문이 필요 없다.
		public void Touch()
		{
		}

		protected override void OnDestroy()
		{
			EventManager.Instance.Unsubscribe<MonsterKillEvent>(onMonsterKill);
			base.OnDestroy();
		}

		private void onMonsterKill(MonsterKillEvent e)
		{
			// 필드보스 표시가 붙은 개체는 배치 정산에서 뺀다 — 서버 즉시 정산 대상이다(지금은 표시를 붙이는 곳이 없다).
			if (e.FieldBossSpawnID != 0)
			{
				return;
			}

			// 수배 몬스터는 경험치 · 드랍이 없다 — 처치는 수배 정산(FieldDirector)이 따로 보낸다(계급 설계 4.6).
			if (e.IsBounty == true)
			{
				return;
			}

			// 로딩 화면 뒤에서 이어진 사냥이다 — 서버가 세션을 바꾸는 중이라 정산할 수 없으니 화면에도 더하지 않는다.
			if (FieldSessionRotation.IsWaiting == true)
			{
				return;
			}

			// 보너스는 처치 시점 값을 퍼밀 정수로 고정한다 — 서버가 같은 값으로 재계산한다.
			int expBonusPermille = GetExpBonusPermille();
			int goldBonusPermille = RewardGranter.GetGoldBonusPermille();

			FieldKillLedger ledger = FieldKillLedger.Instance;
			bool settleOnServer = ledger.IsActive;
			int killIndex = settleOnServer ? ledger.NextKillIndex : -1;

			// 정예 추적(재능) — 원장에는 스탯 보너스만 싣고, 정예 배율은 서버가 저장된 재능으로 똑같이 곱한다.
			Table_Monster.Row killed = MonsterCatalog.GetMonster(e.MonsterID);
			MonsterType monsterType = (killed != null) ? killed.MonsterType : MonsterType.None;
			TalentDto talent = Account.Instance.Talent.Settled;

			int exp = grantExp(e, TalentRules.ApplyEliteBonus(talent, monsterType, expBonusPermille));
			rollDrops(e, TalentRules.ApplyEliteBonus(talent, monsterType, goldBonusPermille), killIndex);

			if (settleOnServer == true)
			{
				FieldKillDto dto = new FieldKillDto();
				dto.killIndex = killIndex;
				dto.monsterId = e.MonsterID;
				dto.level = e.Level;
				dto.spawnRewardGroupId = e.SpawnRewardGroupID;
				dto.expBonusPermille = expBonusPermille;
				dto.goldBonusPermille = goldBonusPermille;
				dto.roomId = FieldDirector.HasInstance ? FieldDirector.Instance.GaugeRoomId : 0;
				ledger.Register(dto, _granted.Count, exp);

				// 의뢰 진행(표시용) — 서버도 이 배치를 정산할 때 같은 처치를 센다.
				Account.Instance.Mercenary.CountKill(dto.roomId, e.MonsterID);

				// 도감 처치 수(표시용) — 월드보스는 판 정산이 처치를 인정할 때 센다(DungeonDirector).
				if (CodexRules.IsWorldBoss(e.MonsterID) == false)
				{
					Account.Instance.Codex.CountKill(e.MonsterID);
				}
			}

			bool jackpotGranted = grantJackpots(e, killIndex);
			spawnDrops(e, killIndex);

			// 서버에는 주기를 기다리지 않고 보내고, 그 전에 앱이 꺼져도 남도록 기기에 바로 적는다.
			// 저장은 드랍까지 끝낸 뒤에 한다 — 저장 공간이 없어 실패해도 보상은 받는다.
			if (jackpotGranted == true && killIndex >= 0)
			{
				ledger.MarkUrgent(killIndex);
				ledger.SaveIfDirty();
			}
		}

		// 대박 보상은 바닥에 두지 않고 바로 지급한다 — 수명이 다하거나 가방이 가득 차 놓치는 일이 없게 한다(보상시스템_설계.md 7.1).
		// 지급한 것이 있으면 true.
		private bool grantJackpots(MonsterKillEvent e, int killIndex)
		{
			bool granted = false;
			for (int i = 0; i < _granted.Count; i++)
			{
				if (_granted[i].isJackpot == false)
				{
					continue;
				}

				if (killIndex >= 0 && FieldKillLedger.Instance.TryResolve(killIndex, i, true) == false)
				{
					continue;
				}

				EventManager.Instance.Publish(new JackpotDropEvent(_granted[i], e.Position));
				_jackpot.Clear();
				_jackpot.Add(_granted[i]);
				RewardGranter.ApplyAll(_jackpot, true);
				granted = true;
			}

			return granted;
		}

		// 지급한 경험치를 돌려준다(원장이 미정산 경험치로 들고 있는다).
		private int grantExp(MonsterKillEvent e, int expBonusPermille)
		{
			int exp = MonsterExp.Calc(e.MonsterID, e.Level, expBonusPermille);
			if (exp <= 0)
			{
				return 0;		// BaseExp 미입력 — MonsterCatalog 가 별도로 경고하지 않는 값이라 조용히 넘긴다
			}

			// 캐릭터 경험치로 들어간다 (스킬성장 설계 2.4).
			Account.Instance.AddExp(exp);
			return exp;
		}

		// 고유 드랍과 지역 드랍은 **둘 다** 굴린다 (보상 설계 9장). 하나를 고르는 것이 아니다.
		// 보상 그룹이 지정되지 않았으면(대부분의 경우) 아무 일도 일어나지 않는다.
		//
		// 서버 정산 중이면 처치별 시드 난수로 굴린다 — 서버가 같은 시드로 같은 순서(고유 → 지역)를 재현한다.
		// 장비 UID 도 처치 좌표로 정해 서버와 맞춘다.
		private void rollDrops(MonsterKillEvent e, int goldBonusPermille, int killIndex)
		{
			_granted.Clear();

			IRandomSource rng = UnityRandomSource.Instance;
			if (killIndex >= 0)
			{
				rng = new DeterministicRandom(KillSeed.Derive(FieldKillLedger.Instance.Seed, killIndex, e.MonsterID));
			}

			Table_Monster.Row monster = MonsterCatalog.GetMonster(e.MonsterID);
			if (monster != null)
			{
				RewardGranter.RollWith(monster.RewardGroupID, goldBonusPermille, rng, _granted);
			}

			RewardGranter.RollWith(e.SpawnRewardGroupID, goldBonusPermille, rng, _granted);

			if (killIndex < 0)
			{
				return;
			}

			if (_granted.Count > FieldKillLedger.MaxTrackedRewards)
			{
				Debug.LogError($"[MonsterKillReward] 처치 1건의 보상이 {_granted.Count}개 — {FieldKillLedger.MaxTrackedRewards}개 초과분은 서버에 정산되지 않는다.");
			}

			for (int i = 0; i < _granted.Count; i++)
			{
				if (_granted[i].equipment != null)
				{
					_granted[i].equipment.uid = EquipmentUid.ForFieldDrop(FieldKillLedger.Instance.Epoch, killIndex, i);
				}
			}
		}

		// 여기서는 떨어뜨리기만 한다 — 인벤토리에 들어가는 것은 히어로가 바닥 드랍을 획득 범위에
		// 넣었을 때다(사용자 결정). 드랍마다 (killIndex, 보상 인덱스) 를 실어 원장이 획득 여부를 기록하게 한다.
		private void spawnDrops(MonsterKillEvent e, int killIndex)
		{
			if (_granted.Count == 0)
			{
				return;
			}

			if (DropManager.HasInstance == false)
			{
				Debug.LogError("[MonsterKillReward] DropManager 가 없어 처치 보상을 떨어뜨리지 못했다 — 보상이 유실된다.");
				resolveAllAsMissed(killIndex);
				return;
			}

			DropManager.Instance.SpawnRewardDrops(e.Position, _granted, killIndex);
		}

		private void resolveAllAsMissed(int killIndex)
		{
			if (killIndex < 0)
			{
				return;
			}

			for (int i = 0; i < _granted.Count; i++)
			{
				FieldKillLedger.Instance.TryResolve(killIndex, i, false);
			}
		}

		// 살아있는 히어로의 경험치 획득량 보너스(퍼밀).
		public static int GetExpBonusPermille()
		{
			return Mathf.RoundToInt(getExpBonus() * 1000f);
		}


		// 살아있는 히어로의 경험치 획득량 보너스. 없으면 0.
		private static float getExpBonus()
		{
			if (UnitManager.HasInstance == false)
			{
				return 0f;
			}

			System.Collections.Generic.IReadOnlyList<UnitBase> heroes = UnitManager.Instance.GetByType(UnitType.Hero);
			for (int i = 0; i < heroes.Count; i++)
			{
				UnitBase hero = heroes[i];
				if (hero != null && hero.Stats != null)
				{
					return hero.Stats.GetStat(Stat.Stat_ExpBonus);
				}
			}

			return 0f;
		}
	}
}
