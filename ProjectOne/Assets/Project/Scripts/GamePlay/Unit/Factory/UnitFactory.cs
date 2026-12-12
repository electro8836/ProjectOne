using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;
using ProjectOne.Utils;
using ProjectOne.Resources;
using ProjectOne.Event;
using ProjectOne.Unit.Stats;
using ProjectOne.Skill;
using ProjectOne.Buff;
using ProjectOne.Dungeon;
using ProjectOne.Unit.AI;
using ProjectOne.Monsters;

namespace ProjectOne.Unit
{
	public sealed class UnitFactory : Singleton<UnitFactory>
	{
		private const string SourceBase = "Base";

		private const string SourceSpecial = "Special";

		private const float DefaultMass = 1f;

		// 장비 장착 Aspect — 무상태이므로 단일 인스턴스 재사용 (Register 는 중복 방지됨)
		private readonly EquipmentAspect _equipmentAspect = new EquipmentAspect();
		private readonly SkillAspect _skillAspect = new SkillAspect();
		private readonly HeroAvatarAspect _avatarAspect = new HeroAvatarAspect();
		private readonly PetAspect _petAspect = new PetAspect();
		private readonly MercenaryAspect _mercenaryAspect = new MercenaryAspect();
		private readonly CodexAspect _codexAspect = new CodexAspect();
		private readonly TalentAspect _talentAspect = new TalentAspect();

		// 히어로 프리팹 Addressable 주소 — 캐릭터가 하나뿐이라 테이블이 아닌 부트에서 주입받는다.
		private string _heroPrefabAddress = string.Empty;

		private static int _nextInstanceId = 1;

		public static int PeekNextInstanceId => _nextInstanceId;

		private UnitFactory()
		{
		}

		// 부트 시점에 GameBootstrapper 가 인스펙터 값으로 설정한다.
		public void SetHeroPrefabAddress(string address)
		{
			_heroPrefabAddress = address;
		}

		public async UniTask<UnitBase> CreateAsync(UnitType type, int id, Vector3 pos, Faction faction = Faction.None, CancellationToken ct = default(CancellationToken))
		{
			switch (type)
			{
			case UnitType.Hero:
				return await CreateHeroAsync(pos, (faction == Faction.None) ? Faction.Player : faction, false, ct);
			case UnitType.Monster:
				return await CreateMonsterAsync(id, 1, pos, (faction == Faction.None) ? Faction.Enemy : faction, ct);
			default:
				Debug.LogError($"[UnitFactory] 지원하지 않는 UnitType: {type}");
				return null;
			}
		}

		// autoControl=true 면 자동전투 AI 두뇌 주입, false 면 플레이어 직접조작(HeroController 유지)
		public async UniTask<Hero> CreateHeroAsync(Vector3 pos, Faction faction = Faction.Player, bool autoControl = false, CancellationToken ct = default(CancellationToken))
		{
			Hero hero = await SpawnAndComposeAsync<Hero>(UnitType.Hero, _heroPrefabAddress, "Hero", pos, faction, autoControl, ct);
			if (hero == null)
			{
				return null;
			}

			HeroAspectRegistry.Instance.Register(_equipmentAspect);
			HeroAspectRegistry.Instance.Register(_skillAspect);
			HeroAspectRegistry.Instance.Register(_avatarAspect);
			HeroAspectRegistry.Instance.Register(_petAspect);
			HeroAspectRegistry.Instance.Register(_mercenaryAspect);
			HeroAspectRegistry.Instance.Register(_codexAspect);
			HeroAspectRegistry.Instance.Register(_talentAspect);
			HeroAspectRegistry.Instance.ApplyAll(hero);

			// 마을·필드 이동으로 새로 만든 히어로면 이전 히어로의 쿨타임을 이어받는다(던전 입장은 보관분이 비어 있다).
			// 보유 스킬은 SkillAspect 가 등록하므로 ApplyAll 이후여야 한다.
			HeroCooldownCarry.Restore(hero.SkillContainer);

			// 장비/레벨 등 최대치 변동 스탯이 모두 적용된 뒤 현재 게이지를 최대치로 재충전
			hero.Vitals.InitHp();

			// 드랍 흡입 센서 — 히어로 프리팹에 없으므로 여기서 붙인다.
			HeroMagnet.AttachTo(hero);

			// 장착한 펫을 이 히어로에 붙인다. 씬이 바뀌면 펫도 함께 사라지므로 히어로를 만들 때마다 다시 세운다.
			PetSpawner.Instance.Refresh();

			// 보유 스킬은 SkillAspect 가 등록하므로 인디케이터 갱신은 ApplyAll 이후여야 한다.
			RefreshSkillIndicator(hero);

			hero.RefreshAnimationStats();
			EventManager.Instance.Publish(new UnitSpawnedEvent(hero, UnitType.Hero, hero.GetID(), 0));
			return hero;
		}

		public async UniTask<Monster> CreateMonsterAsync(int monsterId, int level, Vector3 pos, Faction faction = Faction.Enemy, CancellationToken ct = default(CancellationToken))
		{
			MonsterPool monsterPool = await MonsterPoolHub.Instance.GetOrCreatePoolAsync(monsterId, ct);
			if (monsterPool == null)
			{
				return null;
			}

			Monster monster = monsterPool.Spawn(pos, level);
			monster.RefreshAnimationStats();
			EventManager.Instance.Publish(new UnitSpawnedEvent(monster, UnitType.Monster, monster.GetID(), monsterId));
			return monster;
		}

		// 마을 데미지 측정용 더미 — 풀·몬스터 테이블 없이 프리팹을 바로 띄운다.
		// 스탯은 전부 0 이다(방어·회피 없이 원래 데미지를 보기 위해). 정리는 UnitManager.ClearAll 이 한다.
		public async UniTask<TrainingDummy> CreateDummyAsync(string prefabAddress, Vector3 pos, CancellationToken ct = default(CancellationToken))
		{
			GameObject prefab = await ResourceManager.Instance.AcquireAsync<GameObject>(prefabAddress, ct);
			if (prefab == null)
			{
				Debug.LogError("[UnitFactory] 더미 프리팹 로드 실패: " + prefabAddress);
				return null;
			}

			GameObject instance = Object.Instantiate<GameObject>(prefab, pos, Quaternion.identity, UnitManager.Instance.GetRoot(UnitType.Monster));
			TrainingDummy dummy = instance.GetComponent<TrainingDummy>();
			if (dummy == null)
			{
				Debug.LogError("[UnitFactory] 프리팹에 TrainingDummy 컴포넌트 없음: " + prefabAddress);
				Object.Destroy(instance);
				return null;
			}

			ComposeBase(dummy, 0, 1, StatContainerFactory.ForMonster(0, 1), Faction.Enemy);
			instance.name = $"Dummy_{dummy.GetID()}";
			return dummy;
		}

		// 풀에서 꺼낸 몬스터의 레벨을 확정하고 스탯을 다시 만든다.
		// 같은 몬스터라도 스폰마다 레벨이 다를 수 있어(MonsterSpawn.Level / DungeonStage.MonsterLevel)
		// 풀 생성 시점의 1레벨 스탯을 그대로 쓸 수 없다.
		public void ApplyMonsterLevel(UnitBase unit, int monsterId, int level)
		{
			if (unit == null)
			{
				return;
			}

			int lv = level > 0 ? level : 1;
			if (unit.Level == lv)
			{
				return;		// 직전 스폰과 같은 레벨 — 재구성 불필요
			}

			Table_Monster.Row row = Table_Monster.Get(monsterId);
			int statGroupId = row?.StatGroupID ?? 0;

			StatContainer stats = StatContainerFactory.ForMonster(statGroupId, lv);
			unit.SetLevel(lv);
			unit.SetStats(stats);

			// Vitals 는 StatContainer 참조를 들고 있으므로 함께 교체한다.
			Vitals vitals = new Vitals(stats);
			vitals.InitHp();
			unit.SetVitals(vitals);
		}

		public void ReleaseMonster(Monster monster)
		{
			if (!(monster == null))
			{
				MonsterPool pool = MonsterPoolHub.Instance.GetPool(monster.GetTableID());
				if (pool != null)
				{
					pool.Despawn(monster);
				}
			}
		}

		private async UniTask<T> SpawnAndComposeAsync<T>(UnitType unitType, string prefabAddress, string displayName, Vector3 pos, Faction faction, bool autoControl, CancellationToken ct) where T : UnitBase
		{
			if (string.IsNullOrEmpty(prefabAddress))
			{
				Debug.LogError("[UnitFactory] 히어로 프리팹 Address 비어있음 — GameBootstrapper 인스펙터를 확인하세요.");
				return null;
			}

			GameObject val = await ResourceManager.Instance.AcquireAsync<GameObject>(prefabAddress, ct);
			if (val == null)
			{
				Debug.LogError(("[UnitFactory] 프리팹 로드 실패: " + prefabAddress));
				return null;
			}

			Transform root = UnitManager.Instance.GetRoot(unitType);
			GameObject val2 = Object.Instantiate<GameObject>(val, pos, Quaternion.identity, root);
			T unit = val2.GetComponent<T>();
			if (unit == null)
			{
				Debug.LogError(("[UnitFactory] 프리팹에 " + typeof(T).Name + " 컴포넌트 없음: " + prefabAddress));
				Object.Destroy(val2);
				return null;
			}

			ComposeHero(unit, faction, autoControl);
			val2.name = $"{displayName}_{unit.GetID()}";
			return unit;
		}

		// 공통 구성 — 스탯/체력/버프/스킬컨테이너/이동체 초기화. 스킬 등록·인디케이터는 호출자가 수행.
		private void ComposeBase(UnitBase unit, int tableId, int level, StatContainer stats, Faction faction)
		{
			unit.SetIDs(_nextInstanceId++, tableId);
			unit.SetLevel(level);
			unit.SetStats(stats);
			Vitals vitals = new Vitals(stats);
			vitals.InitHp();
			unit.SetVitals(vitals);
			BuffContainer buffContainer = new BuffContainer(unit);
			unit.SetBuffContainer(buffContainer);
			SkillContainer skillContainer = new SkillContainer(unit);
			unit.SetSkillContainer(skillContainer);
			UnitMover component = unit.GetComponent<UnitMover>();
			if (component != null)
			{
				component.Initialize(unit, unit.Radius, unit.ColliderOffset, 1f);
			}

			unit.SetFaction(faction);
		}

		// 몬스터 구성 — Monster.SkillSetGroupID 의 스킬세트 등록 (MonsterPool 에서 호출)
		public void ComposeUnit(UnitBase unit, int monsterId, int statGroupId, int level, Faction faction)
		{
			ComposeBase(unit, monsterId, level, StatContainerFactory.ForMonster(statGroupId, level), faction);
			RegisterMonsterSkills(unit.SkillContainer, monsterId);
			RefreshSkillIndicator(unit);
		}

		// 소환물 구성 — 소환물은 자기 스탯 그룹이 없다. 전 스탯이 주인 비율 상속에서 온다 (설계 7.4).
		// 따라서 여기서는 빈 컨테이너만 붙이고, 값 주입은 SummonUnit 이 매 틱 주인 버전을 보고 한다.
		public void ComposeSummon(SummonUnit unit, Table_Summon.Row row, Faction faction)
		{
			ComposeBase(unit, 0, 1, StatContainerFactory.ForMonster(0, 1), faction);

			// 공격속도만은 1배속을 기본으로 깔아 둔다. 0으로 두면 Table_Stat 하한(0.1)까지 올라가
			// 평타 주기가 10배가 된다 (SkillRuntime.GetCycleTime = Cooldown / useSpeed).
			// 주인 공속과는 무관하다 — 소환물 강화로 공속을 올릴 때 이 Base 위에 모디파이어를 얹으면 된다.
			StatDetail atkSpeedDetail;
			if (StatCatalog.TryGetBaseDetail(Stat.Stat_AtkSpeed, out atkSpeedDetail) == true)
			{
				unit.Stats.SetBase(atkSpeedDetail, 1f);
			}

			if (row == null)
			{
				return;
			}

			if (row.SkillID_1 != EDT.Skill.None)
			{
				unit.SkillContainer.Register(row.SkillID_1, SourceBase);
			}

			if (row.SkillID_2 != EDT.Skill.None)
			{
				unit.SkillContainer.Register(row.SkillID_2, SourceBase);
			}

			RefreshSkillIndicator(unit);
		}

		// 히어로 구성 — 캐릭터 레벨 기본 스탯 + 자동전투 두뇌(옵션).
		private void ComposeHero(UnitBase unit, Faction faction, bool autoControl)
		{
			ComposeBase(unit, 0, 1, StatContainerFactory.ForCharacter(UserData.Account.Instance.Character.Level), faction);

			// 보유 스킬(평타 + 장비 스킬 + 공용 스킬 슬롯)은 SkillAspect 가 등록한다.
			// Aspect 는 CreateHeroAsync 의 ApplyAll 에서 돌기 때문에 여기서는 아무것도 하지 않는다.

			if (autoControl == true)
			{
				// 이동/시선은 플레이어(HeroController)가 그대로 담당 — AI 는 스킬 자동 시전만.
				AiBrain brain = AiBrainFactory.CreateForHero(unit);
				if (brain != null)
				{
					unit.SetBrain(brain);
				}
			}
		}

		// 히어로는 평타만, 몬스터는 캐스팅 스킬만 인디케이터를 띄운다.
		// 유닛 타입으로 분기하지 않으면 몬스터에도 히어로 설정이 들어간다
		// (MonsterSpawnManager 가 나중에 덮어써서 드러나지 않았을 뿐이다).
		private static void RefreshSkillIndicator(UnitBase unit)
		{
			SkillIndicator skillIndicator = unit.GetComponent<SkillIndicator>();
			if (skillIndicator == null)
			{
				return;
			}

			if (unit.GetUnitType() == UnitType.Hero)
			{
				skillIndicator.ConfigureForHero();
			}
			else
			{
				skillIndicator.ConfigureForMonster(false);
			}

			skillIndicator.SetSkills(unit.SkillContainer.GetAll());
		}

		// 몬스터 보유 스킬 등록 — Monster.SkillSetGroupID 가 가리키는 스킬세트 전체.
		// 보스는 전 페이즈 스킬 + 전멸기의 합집합이 이 그룹에 들어 있어야 한다 —
		// 등록되지 않은 스킬은 TryCast 가 거부한다 (MonsterCatalog 가 누락을 검증한다).
		// 어느 것이 기본공격인지는 순서가 아니라 Skill.SkillCategory=Normal 로 판정한다.
		private static void RegisterMonsterSkills(SkillContainer sc, int monsterId)
		{
			Table_Monster.Row row = Table_Monster.Get(monsterId);
			if (row == null)
			{
				return;
			}

			IReadOnlyList<EDT.Skill> set = MonsterCatalog.GetSkillSet(row.SkillSetGroupID);
			for (int i = 0; i < set.Count; i++)
			{
				sc.Register(set[i], SourceBase);
			}
		}
	}
}
