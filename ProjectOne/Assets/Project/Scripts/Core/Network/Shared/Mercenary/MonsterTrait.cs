using EDT;

namespace ProjectOne.Shared
{
	// 몬스터 특성 — 방 변이 효과(월드진행 설계 4.7) 중 몬스터 한 마리에 거는 스탯 효과. 클라·서버 공용.
	// 수배 몬스터가 의뢰 등급에 따라 겹치지 않게 뽑아 단다(계급 설계 4.6).
	// 상태이상 면역은 뺐다 — 수배 몬스터는 보스 등급이라 이미 상태이상에 걸리지 않는다.
	public enum MonsterTrait
	{
		None = 0,
		Frenzy = 1,		// 광분 — 이동속도 +30%
		IronSkin = 2,	// 강철 피부 — 최대 체력 +50%
		Fury = 3,		// 맹공 — 공격력 +50%
		Gale = 4,		// 질풍 — 공격속도 +30%
	}

	public static class MonsterTraitRules
	{
		// 뽑을 수 있는 특성 — 순서가 곧 뽑기 후보 순서다.
		public static readonly MonsterTrait[] All = { MonsterTrait.Frenzy, MonsterTrait.IronSkin, MonsterTrait.Fury, MonsterTrait.Gale };

		public static string GetName(MonsterTrait trait)
		{
			switch (trait)
			{
				case MonsterTrait.Frenzy:
					return "광분";
				case MonsterTrait.IronSkin:
					return "강철 피부";
				case MonsterTrait.Fury:
					return "맹공";
				case MonsterTrait.Gale:
					return "질풍";
				default:
					return string.Empty;
			}
		}

		// 특성이 거는 스탯 — 값은 StatDetail 단위(0.3 = 30%).
		public static bool TryGetStat(MonsterTrait trait, out StatDetail detail, out float value)
		{
			switch (trait)
			{
				case MonsterTrait.Frenzy:
					detail = StatDetail.StatDetail_MoveSpeed_Add;
					value = 0.3f;
					return true;
				case MonsterTrait.IronSkin:
					detail = StatDetail.StatDetail_MaxHp_Ratio;
					value = 0.5f;
					return true;
				case MonsterTrait.Fury:
					detail = StatDetail.StatDetail_Atk_Ratio;
					value = 0.5f;
					return true;
				case MonsterTrait.Gale:
					detail = StatDetail.StatDetail_AtkSpeed_Add;
					value = 0.3f;
					return true;
				default:
					detail = StatDetail.None;
					value = 0f;
					return false;
			}
		}
	}
}
