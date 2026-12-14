using UnityEngine;
using EDT;
using ProjectOne.Monsters;
using ProjectOne.Utils;
using ProjectOne.Unit.AI;
using ProjectOne.Localizing;

namespace ProjectOne.Unit
{
	public class MonsterPool : PoolBase<Monster>
	{
		// 몬스터끼리는 닿음 검사를 하지 않는 레이어 (Physics 2D 충돌 행렬). 겹침은 UnitSimulator 의 분리 벡터가 맡는다.
		private const string MonsterLayerName = "Monster";

		private GameObject _prefab;

		private int _monsterId;

		public void Setup(GameObject prefab, int monsterId, int cap)
		{
			_prefab = prefab;
			_monsterId = monsterId;
			capacity = cap;
			if (maxCapacity < cap)
			{
				maxCapacity = cap;
			}
		}

		protected override Monster CreateItem()
		{
			GameObject val = Object.Instantiate<GameObject>(_prefab, transform);
			val.layer = LayerMask.NameToLayer(MonsterLayerName);
			Monster component = val.GetComponent<Monster>();
			if (component == null)
			{
				Debug.LogError($"[MonsterPool] 프리팹에 Monster 컴포넌트 없음 (id={_monsterId})");
				return null;
			}

			Table_Monster.Row row = Table_Monster.Get(_monsterId);
			int statGroupId = row?.StatGroupID ?? 0;

			// 풀 생성 시점에는 스폰 레벨을 모르므로 1레벨로 구성한다.
			// 실제 레벨은 Spawn(pos, level) 에서 스탯만 갈아끼운다.
			UnitFactory.Instance.ComposeUnit(component, _monsterId, statGroupId, 1, Faction.Enemy);
			val.name = string.Format("{0}_{1}", (row != null) ? Loc.Get(row.Name) : "Monster", component.GetID());

			MonsterType monsterType = row?.MonsterType ?? MonsterType.None;
			component.SetMonsterType(monsterType);

			// 브레이크는 엘리트/보스 전용이다 — 일반 몬스터에는 컴포넌트를 붙이지 않는다.
			// 프리팹이 아니라 여기서 붙이는 이유: 등급은 테이블 값이라 프리팹과 어긋날 수 있다.
			if (monsterType == MonsterType.Elite || monsterType == MonsterType.Boss)
			{
				MonsterBreak breakComponent = val.AddComponent<MonsterBreak>();
				breakComponent.SetOwner(component);
				component.SetBreak(breakComponent);
			}

			// AIType 이 FSM/BT 선택까지 겸한다 (몬스터 설계 5장).
			// AI 파라미터는 Monster 행에 함께 들어 있다. row 가 null 이면 접근형으로 폴백한다 — 경고는 MonsterCatalog 가 낸다.
			AiBrain brain = AiBrainFactory.CreateForMonster(component, row);
			if (brain != null)
			{
				component.SetBrain(brain);
			}

			return component;
		}

		// level 은 MonsterSpawn.Level(또는 DungeonStage.MonsterLevel 오버라이드)이 정한다.
		// 풀에서 꺼낸 개체의 레벨이 다르면 스탯을 다시 만든다.
		public Monster Spawn(Vector3 pos, int level)
		{
			Monster fromPool = GetFromPool();
			UnitFactory.Instance.ApplyMonsterLevel(fromPool, _monsterId, level);
			fromPool.OnSpawnReset(pos);

			// 리쉬(복귀)와 필드 리젠의 기준점 — 풀 재사용이므로 스폰마다 다시 찍는다.
			fromPool.SetSpawnOrigin(pos);
			fromPool.OnActivate();
			return fromPool;
		}

		public void Despawn(Monster monster)
		{
			Release(monster);
		}
	}
}
