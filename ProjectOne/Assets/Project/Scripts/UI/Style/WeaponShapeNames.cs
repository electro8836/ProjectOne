using EDT;

namespace ProjectOne.UI
{
	// 무기 모양 표시명 — 무기 코스튬 대상 표기 등.
	public static class WeaponShapeNames
	{
		// 모르는 값이면 빈 문자열.
		public static string Get(WeaponShape shape)
		{
			switch (shape)
			{
				case WeaponShape.LongSword:		return "장검";
				case WeaponShape.GreatSword:	return "대검";
				case WeaponShape.Dagger:		return "단검";
				case WeaponShape.Crossbow:		return "석궁";
				case WeaponShape.Rifle:			return "소총";
				case WeaponShape.Staff:			return "지팡이";
				case WeaponShape.Shuriken:		return "수리검";
				case WeaponShape.Blade:			return "도";
				case WeaponShape.Shotgun:		return "산탄총";
				case WeaponShape.MagicSword:	return "마검";
			}

			return string.Empty;
		}
	}
}
