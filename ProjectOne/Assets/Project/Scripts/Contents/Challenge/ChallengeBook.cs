using EDT;
using ProjectOne.Event;
using ProjectOne.Shared;
using ProjectOne.UserData;
using ProjectOne.Utils;

namespace ProjectOne.Challenges
{
	// 증명의 전장 · 콜로세움 · 룬석 광산의 기록과 큰 보상 횟수 (도전콘텐츠 설계 2장). 서버(USER_CHALLENGE)가 권위값을 가진다.
	public sealed class ChallengeBook
	{
		private readonly ChallengeDto _dto;

		public ChallengeBook(ChallengeDto dto)
		{
			_dto = (dto != null) ? dto : new ChallengeDto();
		}

		// 깬 최고 단계. 0 이면 아직 없다.
		public int GetHighestStage(int challengeId)
		{
			return ChallengeRules.GetRecord(_dto, challengeId).highestStage;
		}

		public int GetBestTimeMs(int challengeId)
		{
			return ChallengeRules.GetRecord(_dto, challengeId).bestTimeMs;
		}

		// 지금 도전할 단계 — 마지막 단계까지 깼으면 마지막 단계.
		public int GetCurrentStage(int challengeId)
		{
			int next = GetHighestStage(challengeId) + 1;
			return (ChallengeRules.GetStage(challengeId, next) != null) ? next : next - 1;
		}

		public bool IsStageOpen(int challengeId, int stage)
		{
			return ChallengeRules.IsStageOpen(ChallengeRules.GetRecord(_dto, challengeId), stage);
		}

		// 오늘 남은 큰 보상 횟수
		public int GetRemaining(int challengeId)
		{
			return ChallengeRules.GetRemaining(ChallengeRules.GetRecord(_dto, challengeId), DailyReset.GetResetDay(), isPassPurchased());
		}

		public int GetDailyCount(int challengeId)
		{
			return ChallengeRules.GetDailyCount(challengeId, isPassPurchased());
		}

		// 이 단계에 지금 들어가면 큰 보상 판인가
		public bool IsBigRun(int challengeId, int stage)
		{
			return ChallengeRules.IsBigRun(ChallengeRules.GetRecord(_dto, challengeId), stage, DailyReset.GetResetDay(), isPassPurchased());
		}

		// 큰 보상 횟수가 남은 콘텐츠가 하나라도 있는가 — HUD 메뉴 버튼의 알림 점.
		public bool HasRemaining
		{
			get
			{
				System.Collections.Generic.Dictionary<int, Table_Challenge.Row>.Enumerator e = Table_Challenge.All().GetEnumerator();
				while (e.MoveNext() == true)
				{
					if (GetRemaining(e.Current.Key) > 0)
					{
						return true;
					}
				}

				return false;
			}
		}

		// 서버가 돌려준 기록으로 바꾼다.
		public void ApplyServer(ChallengeRecordDto record)
		{
			if (record == null)
			{
				return;
			}

			ChallengeRecordDto mine = ChallengeRules.GetRecord(_dto, record.challengeId);
			_dto.records[_dto.records.IndexOf(mine)] = record;
			EventManager.Instance.Publish(new ChallengeChangedEvent());
		}

		// 로그인하지 않은 로컬 판의 클리어를 반영한다.
		public void ApplyLocalClear(ChallengeRunDto run, int elapsedMs, out bool newRecord)
		{
			ChallengeRules.ApplyClear(ChallengeRules.GetRecord(_dto, run.challengeId), run, elapsedMs, out newRecord);
			EventManager.Instance.Publish(new ChallengeChangedEvent());
		}

		private static bool isPassPurchased()
		{
			return Account.Instance.HeroPass.IsPurchased;
		}
	}
}
