using EDT;
using ProjectOne.Event;
using ProjectOne.Shared;

namespace ProjectOne.Mercenaries
{
	// 작위 도메인 모델 (작위 설계 2장). 서버(USER_MERCENARY)가 권위값을 가진다.
	// 작위 스탯은 MercenaryAspect 가 히어로에 건다. 작위는 승급 시험 정산 응답(ApplyServer)으로만 바뀐다.
	public sealed class MercenaryBook
	{
		private MercenaryDto _dto;

		public MercenaryBook(MercenaryDto dto)
		{
			_dto = (dto != null) ? dto : new MercenaryDto();
		}

		// 현재 작위 — MercenaryRank.ID (1 = 종자).
		public int Rank
		{
			get { return MercenaryRules.GetRank(_dto); }
		}

		// 현재 작위 행. 테이블이 비었으면 null.
		public Table_MercenaryRank.Row Row
		{
			get { return Table_MercenaryRank.Get(Rank); }
		}

		// 다음 작위 행. 마지막 작위면 null.
		public Table_MercenaryRank.Row NextRow
		{
			get { return Table_MercenaryRank.Get(Rank + 1); }
		}

		// 승급 시험 정산 응답으로 받은 서버 값을 반영한다.
		public void ApplyServer(MercenaryDto dto)
		{
			if (dto == null)
			{
				return;
			}

			_dto = dto;
			EventManager.Instance.Publish(new MercenaryChangedEvent());
		}
	}
}
