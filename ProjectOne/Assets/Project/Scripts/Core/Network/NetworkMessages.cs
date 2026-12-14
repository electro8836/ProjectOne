using EDT;
using ProjectOne.Localizing;

namespace ProjectOne.Network
{
	// 서버 거절 사유(영문 개발자용 문자열) → 유저에게 보일 문구.
	// 자주 나오는 사유만 옮기고 나머지는 공통 문구로 둔다 — 원문은 호출부 로그에 남는다.
	public static class NetworkMessages
	{
		public static string Reconnecting => Loc.Get(Localization.Network_Reconnecting);

		// 타이틀로 돌려보낸 뒤 띄우는 팝업.
		public static string Title => Loc.Get(Localization.Common_Notice);
		public static string Confirm => Loc.Get(Localization.Common_Confirm);
		public static string ConnectionFailed => Loc.Get(Localization.Network_ConnectionFailed);

		public static string ForRejected(string error)
		{
			if (string.IsNullOrEmpty(error) == false && error.StartsWith("not enough") == true)
			{
				return Loc.Get(Localization.Network_NotEnough);
			}

			return Loc.Get(Localization.Network_RequestFailed);
		}
	}
}
