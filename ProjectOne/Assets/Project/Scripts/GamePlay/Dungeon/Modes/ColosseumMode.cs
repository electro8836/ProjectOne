using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using EDT;
using ProjectOne.Map;
using ProjectOne.Monsters;
using ProjectOne.Unit;

namespace ProjectOne.Dungeon
{
	// 콜로세움 — 단계에 적힌 정예 1 ~ 3명이 한꺼번에 나온다 (도전콘텐츠 설계 4.2).
	public sealed class ColosseumMode : ChallengeModeBase
	{
		private readonly List<Monster> _elites = new List<Monster>(3);

		// HUD 가 정예별 체력을 보인다.
		public IReadOnlyList<Monster> Elites
		{
			get { return _elites; }
		}

		protected override async UniTask SpawnAsync(CancellationToken ct)
		{
			IReadOnlyList<Table_MonsterSpawn.Row> rows = MonsterCatalog.GetSpawnGroup(_stage.SpawnGroupID);
			IReadOnlyList<DungeonSpawnSlot> slots = MapManager.Instance.GetSlotsOfCurrentMap();
			for (int i = 0; i < rows.Count; i++)
			{
				for (int n = 0; n < rows[i].Count; n++)
				{
					Monster elite = await MonsterSpawnManager.Instance.SpawnOneShotAsync(rows[i].MonsterID, _stage.MonsterLevel, slots[_elites.Count % slots.Count].transform.position);
					ct.ThrowIfCancellationRequested();
					if (elite != null)
					{
						_elites.Add(elite);
					}
				}
			}
		}
	}
}
