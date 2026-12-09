using EDT;
using ProjectOne.Shared;
using ProjectOne.UserData;

namespace ProjectOne.UI
{
	// 메인 퀘스트가 여는 콘텐츠의 잠금 표시 공용 규칙 (퀘스트 설계 2.4).
	//
	// 잠긴 버튼·탭은 자물쇠를 달고 보이게 두고, 누르면 "「해금 퀘스트 이름」 완료 시 해금" 을 안내한다.
	// 판정은 QuestBook(= 공유 QuestRules) 하나 — 서버도 같은 규칙으로 요청을 거절한다.
	public static class ContentLock
	{
		public static bool IsUnlocked(UnlockContent content)
		{
			return Account.Instance.Quests.IsUnlocked(content);
		}

		// 열려 있으면 true. 잠겼으면 안내를 띄우고 false — 버튼 핸들러 첫 줄에서 쓴다.
		public static bool CheckOrNotify(UnlockContent content)
		{
			if (IsUnlocked(content) == true)
			{
				return true;
			}

			UIManager.Instance.ShowAlertMessage(GetGuide(content));
			return false;
		}

		// "「들판으로」 완료 시 해금"
		public static string GetGuide(UnlockContent content)
		{
			Table_Quest.Row quest = Table_Quest.Get(QuestRules.GetUnlockQuestId(content));
			if (quest == null)
			{
				return GetName(content) + " 준비 중";
			}

			return "「" + quest.Name + "」 완료 시 해금";
		}

		public static string GetName(UnlockContent content)
		{
			switch (content)
			{
				case UnlockContent.EquipEnhance:
					return "장비 강화";
				case UnlockContent.CommonSkill:
					return "공용 스킬";
				case UnlockContent.Mercenary:
					return "용병단";
				case UnlockContent.Altar:
					return "제단";
				case UnlockContent.Craft:
					return "제작";
				case UnlockContent.WorldBoss:
					return "월드보스";
				case UnlockContent.Codex:
					return "도감";
				case UnlockContent.Engrave:
					return "각인";
				default:
					return string.Empty;
			}
		}
	}
}
