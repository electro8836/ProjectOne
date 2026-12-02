using ProjectOne.Event;
using ProjectOne.Shared;

namespace ProjectOne.UserData
{
	// 캐릭터 레벨·경험치 도메인 (스킬성장 설계 2장).
	//
	// 계정 레벨 성격이다 — 캐릭터는 하나이고 무기와 무관하게 적립된다.
	// 레벨은 저장하지 않고 누적 경험치에서 계산한다(CharacterRules — 서버와 같은 계산).
	public sealed class CharacterProgress
	{
		private int _totalExp;

		public CharacterProgress(CharacterDto dto)
		{
			_totalExp = (dto != null && dto.totalExp > 0) ? dto.totalExp : 0;
		}

		public int TotalExp
		{
			get { return _totalExp; }
		}

		public int Level
		{
			get { return CharacterRules.LevelFromExp(_totalExp); }
		}

		// 경험치를 더한다. 레벨이 바뀌었으면 true.
		public bool AddExp(int amount)
		{
			if (amount <= 0)
			{
				return false;
			}

			int before = Level;
			_totalExp += amount;
			return onExpChanged(before);
		}

		// 서버 권위값으로 덮는다(던전 클리어·필드보스 정산). 레벨이 바뀌었으면 true.
		public bool SetExp(int totalExp)
		{
			int before = Level;
			_totalExp = totalExp > 0 ? totalExp : 0;
			return onExpChanged(before);
		}

		public CharacterDto ToDto()
		{
			CharacterDto dto = new CharacterDto();
			dto.totalExp = _totalExp;
			dto.level = Level;
			return dto;
		}

		// 게이지용 알림은 매번, 레벨업 알림은 레벨이 올랐을 때 최종 레벨로 1회만 낸다.
		private bool onExpChanged(int before)
		{
			EventManager.Instance.Publish(new CharacterExpChangeEvent());

			int after = Level;
			if (after == before)
			{
				return false;
			}

			if (after > before)
			{
				EventManager.Instance.Publish(new CharacterLevelUpEvent(after));
			}

			return true;
		}
	}
}
