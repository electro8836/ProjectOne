using EDT;
using ProjectOne.Localizing;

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
				case WeaponShape.LongSword:		return Loc.Get(Localization.WeaponShape_LongSword);
				case WeaponShape.GreatSword:	return Loc.Get(Localization.WeaponShape_GreatSword);
				case WeaponShape.Dagger:		return Loc.Get(Localization.WeaponShape_Dagger);
				case WeaponShape.Crossbow:		return Loc.Get(Localization.WeaponType_Crossbow);
				case WeaponShape.Rifle:			return Loc.Get(Localization.WeaponShape_Rifle);
				case WeaponShape.Staff:			return Loc.Get(Localization.WeaponShape_Staff);
				case WeaponShape.Shuriken:		return Loc.Get(Localization.WeaponShape_Shuriken);
				case WeaponShape.Blade:			return Loc.Get(Localization.WeaponShape_Blade);
				case WeaponShape.Shotgun:		return Loc.Get(Localization.WeaponShape_Shotgun);
				case WeaponShape.MagicSword:	return Loc.Get(Localization.WeaponShape_MagicSword);
			}

			return string.Empty;
		}
	}
}
