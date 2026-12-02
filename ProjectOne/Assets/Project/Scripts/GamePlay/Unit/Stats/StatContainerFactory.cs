using System.Collections.Generic;
using EDT;
using ProjectOne.Shared;

namespace ProjectOne.Unit.Stats
{
	// 캐릭터/몬스터의 Base 레이어를 테이블에서 읽어 StatContainer 를 만든다.
	// 둘 다 1레벨 기준값이며 BaseValue + PerLevel × (Level - 1) 이다.
	// (CharacterStat 은 캐릭터가 하나뿐이라 그룹 키가 없고, MonsterStat 만 GroupID 로 묶인다)
	public static class StatContainerFactory
	{
		public static StatContainer ForCharacter(int level)
		{
			StatContainer c = new StatContainer();
			ApplyCharacterLevel(c, level);
			return c;
		}

		// 캐릭터 레벨이 바뀌면 Base 레이어를 다시 쓴다 (스킬성장 설계 2.3). SetBase 는 절대 대입이라 몇 번 불러도 같다.
		public static void ApplyCharacterLevel(StatContainer c, int level)
		{
			if (c == null)
			{
				return;
			}

			Dictionary<int, Table_CharacterStat.Row>.Enumerator e = Table_CharacterStat.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_CharacterStat.Row row = e.Current.Value;
				if (row.StatDetailID == StatDetail.None)
				{
					continue;
				}

				c.SetBase(row.StatDetailID, CharacterRules.GetBaseValue(row, level));
			}
		}

		public static StatContainer ForMonster(int statGroupId, int level)
		{
			StatContainer c = new StatContainer();
			if (statGroupId <= 0)
			{
				return c;
			}

			List<Table_MonsterStat.Row> all = new List<Table_MonsterStat.Row>(Table_MonsterStat.All().Values);
			for (int i = 0; i < all.Count; i++)
			{
				if (all[i].GroupID != statGroupId)
				{
					continue;
				}

				applyRow(c, all[i].StatDetailID, all[i].BaseValue, all[i].PerLevel, level);
			}

			return c;
		}

		private static void applyRow(StatContainer c, StatDetail detail, float baseValue, float perLevel, int level)
		{
			if (detail == StatDetail.None)
			{
				return;
			}

			int lv = level > 1 ? level : 1;
			c.SetBase(detail, baseValue + perLevel * (lv - 1));
		}
	}
}
