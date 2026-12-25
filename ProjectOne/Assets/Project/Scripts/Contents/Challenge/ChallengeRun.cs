using System.Collections.Generic;
using EDT;
using ProjectOne.Dungeon;
using ProjectOne.Event;
using ProjectOne.Reward;
using ProjectOne.Shared;

namespace ProjectOne.Challenges
{
	// 진행 중인 판 — 잡은 수와 "이번 판 획득" 을 센다 (도전콘텐츠 설계 3장).
	//
	// 잡을 때마다 판 시드로 드랍을 굴려 보여 주기만 한다. 실제 지급은 클리어한 정산에서 서버가 같은 시드로 다시 굴려서 한다.
	public static class ChallengeRun
	{
		private static readonly List<int> _targets = new List<int>();
		private static readonly Dictionary<int, int> _remaining = new Dictionary<int, int>();
		private static readonly Dictionary<int, int> _kills = new Dictionary<int, int>();
		private static readonly List<RolledReward> _loot = new List<RolledReward>();
		private static readonly List<RolledReward> _rolled = new List<RolledReward>(4);
		private static readonly List<GrantedReward> _shown = new List<GrantedReward>(4);

		private static ChallengeRunDto _run;
		private static Table_Challenge.Row _challenge;
		private static Table_ChallengeStage.Row _stage;
		private static bool _counting;

		// 판이 열려 있는가 — 이 동안의 처치는 필드 정산 · 도감 · 히어로패스에 세지 않는다.
		public static bool IsActive
		{
			get { return _run != null; }
		}

		public static ChallengeRunDto Run
		{
			get { return _run; }
		}

		// 싸우는 중인가 — 클리어 · 실패가 정해지면 false.
		public static bool IsCounting
		{
			get { return _counting; }
		}

		public static int KillCount { get; private set; }

		public static int TotalCount
		{
			get { return _targets.Count; }
		}

		// 이번 판에서 나온 드랍 합계
		public static IReadOnlyList<RolledReward> Loot
		{
			get { return _loot; }
		}

		// 드랍 · 대박이 생길 때마다 늘어난다 — HUD 가 바뀐 때만 다시 그린다.
		public static int LootVersion { get; private set; }
		public static int JackpotVersion { get; private set; }

		// 아직 남은 수 — 등급별 광석 표시가 쓴다.
		public static int GetRemaining(int monsterId)
		{
			int count;
			return (_remaining.TryGetValue(monsterId, out count) == true) ? count : 0;
		}

		public static void Begin(ChallengeRunDto run)
		{
			End();

			_run = run;
			_challenge = Table_Challenge.Get(run.challengeId);
			_stage = ChallengeRules.GetStage(run.challengeId, run.stage);
			ChallengeRules.GetTargets(_challenge, _stage, _targets);
			for (int i = 0; i < _targets.Count; i++)
			{
				_remaining[_targets[i]] = GetRemaining(_targets[i]) + 1;
			}

			_counting = true;
			EventManager.Instance.Subscribe<MonsterKillEvent>(onMonsterKill);
		}

		// 결과가 정해졌다 — 그 뒤의 처치는 세지 않는다.
		public static void StopCounting()
		{
			_counting = false;
		}

		public static void End()
		{
			if (_run != null)
			{
				EventManager.Instance.Unsubscribe<MonsterKillEvent>(onMonsterKill);
			}

			_run = null;
			_counting = false;
			_targets.Clear();
			_remaining.Clear();
			_kills.Clear();
			_loot.Clear();
			KillCount = 0;
			LootVersion++;
		}

		// 로컬 판(로그인 없음)의 지급 목록 — 서버가 정산에서 굴리는 것과 같다.
		public static void CollectLocalRewards(List<GrantedReward> buffer)
		{
			RewardGranter.FromRolled(_loot, buffer, null);
		}

		private static void onMonsterKill(MonsterKillEvent e)
		{
			int remaining = GetRemaining(e.MonsterID);
			if (_counting == false || remaining <= 0)
			{
				return;
			}

			int order;
			_kills.TryGetValue(e.MonsterID, out order);
			_kills[e.MonsterID] = order + 1;
			_remaining[e.MonsterID] = remaining - 1;
			KillCount++;

			_rolled.Clear();
			bool jackpot = ChallengeRules.RollDrops(_challenge, _stage, _run.seed, _run.isBig, e.MonsterID, order, _rolled);
			if (jackpot == true)
			{
				JackpotVersion++;
				DropManager.PlayJackpotBeam(e.Position);
			}

			if (_rolled.Count == 0)
			{
				return;
			}

			for (int i = 0; i < _rolled.Count; i++)
			{
				ChallengeRules.Merge(_loot, _rolled[i]);
			}

			LootVersion++;
			_shown.Clear();
			RewardGranter.FromRolled(_rolled, _shown, null);

			// 빛기둥은 위에서 띄웠다 — 대박 표시를 떼어 다른 드랍처럼 튀어나오게 한다.
			for (int i = 0; i < _shown.Count; i++)
			{
				GrantedReward reward = _shown[i];
				reward.isJackpot = false;
				_shown[i] = reward;
			}

			DropManager.Instance.SpawnShowDrops(e.Position, _shown);
		}
	}
}
