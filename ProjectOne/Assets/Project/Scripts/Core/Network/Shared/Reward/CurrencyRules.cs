using EDT;

namespace ProjectOne.Shared
{
	// 재화 보유 상한 규칙 (기반테이블 설계 7.1). 클라·서버 공용.
	//
	// 지급만 상한까지 자르고 넘친 만큼 버린다. 차감과 서버 값의 절대 반영에는 적용하지 않는다.
	public static class CurrencyRules
	{
		// 보유 상한. 0 이면 무제한.
		public static int GetMax(EDT.Currency currency)
		{
			Table_Currency.Row row = Table_Currency.Get(currency);
			return row != null && row.MaxAmount > 0 ? row.MaxAmount : 0;
		}

		// current 에 amount 를 더한 보유량. 상한을 넘으면 상한까지만 — 이미 상한 이상이면 줄이지 않고 그대로 둔다.
		public static int Clamp(EDT.Currency currency, int current, int amount)
		{
			long sum = (long)current + amount;
			int max = GetMax(currency);
			if (max > 0 && sum > max)
			{
				return current > max ? current : max;
			}

			if (sum > int.MaxValue)
			{
				return int.MaxValue;
			}

			return (int)sum;
		}
	}
}
