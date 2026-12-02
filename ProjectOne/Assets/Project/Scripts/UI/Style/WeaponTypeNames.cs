using EDT;

namespace ProjectOne.UI
{
	// 무기 종류 표시명 — 무기 코스튬 대상 표기 등.
	public static class WeaponTypeNames
	{
		// 모르는 값이면 빈 문자열.
		public static string Get(WeaponType type)
		{
			switch (type)
			{
				case WeaponType.GreatSword:	return "대검";
				case WeaponType.Dagger:		return "단검";
				case WeaponType.Shuriken:	return "수리검";
				case WeaponType.Rifle:		return "소총";
			}

			return string.Empty;
		}
	}
}
