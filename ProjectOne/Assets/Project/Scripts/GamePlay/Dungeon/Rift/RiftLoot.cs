using System;
using System.Collections.Generic;
using UnityEngine;
using EDT;
using ProjectOne.Event;
using ProjectOne.Monsters;
using ProjectOne.Network;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.UserData;

namespace ProjectOne.Dungeon
{
	// 균열 전리품 (균열 설계 7장) — 균열의 보상은 판 안에서 바닥에 떨어진 것 가운데 주운 것뿐이다. 따로 주는 판 보상은 없다.
	//
	// 드랍 : 통로 처치(등급 × 연쇄 구간 칸) · 보물상자 · 처치가 인정된 보스. 판 시드 · 칸 · 칸 안 순번으로 굴려 바닥에 떨어뜨리고,
	//        보상마다 드랍 번호(WorldBossRules.GetDropCode)를 단다. 인벤토리가 가득 차 못 줍거나 줍지 않고 두고 간 것은 없다.
	// 주움 : 주운 드랍 번호를 모은다. 판이 끝나면 칸별 처치 수 · 연 상자 수 · 주운 번호를 판 정산(WorldBossSettle)에 실어 보내고,
	//        서버가 같은 시드로 다시 굴려 주운 것만 지급한다. 통로 처치 경험치는 주운 것과 상관없이 처치할 때 받는다.
	// 판 도중 앱이 꺼져도 남도록 정산 요청을 기기에 적어 두고(RiftRunStore), 다음 접속이 그 판을 정산한다(DataLoadState).
	public static class RiftLoot
	{
		// 기기 기록 주기(초) — 처치 · 주움마다 쓰지 않는다. 꺼지면 마지막 몇 초 몫만 잃는다.
		private const float SaveInterval = 2f;

		private static readonly int[] _kills = new int[WorldBossRules.KillSlotCount];
		private static readonly List<int> _picked = new List<int>(256);
		private static readonly List<RolledReward> _rolled = new List<RolledReward>(8);
		private static readonly List<GrantedReward> _granted = new List<GrantedReward>(8);
		private static readonly List<int> _indexes = new List<int>(8);
		private static readonly List<int> _codes = new List<int>(8);
		private static readonly List<GrantedReward> _jackpot = new List<GrantedReward>(1);
		private static readonly List<GrantedReward> _loot = new List<GrantedReward>(32);

		private static Table_WorldBoss.Row _boss;
		private static int _runId;
		private static long _seed;
		private static int _bonusPermille;
		private static int _goldBonusPermille;
		private static int _expBonusPermille;
		private static int _total;
		private static int _chests;
		private static bool _bossKilled;
		private static long _bossKillMs;
		private static bool _dirty;
		private static float _saveElapsed;

		// 이번 판에 주운 전리품(같은 재화 · 아이템은 합친다) — 결과창이 보인다.
		public static IReadOnlyList<GrantedReward> Loot
		{
			get { return _loot; }
		}

		// 판을 시작할 때 — 칸 · 주운 것을 비우고 보너스를 고정한다. 서버가 같은 값으로 다시 굴리도록 판 내내 그대로 쓴다.
		// runId 가 0 이면 로그인 전 로컬 판이다 — 정산하지 않으므로 장비 UID 를 매기지 않는다.
		public static void Begin(Table_WorldBoss.Row boss, int runId, long seed, int bonusPermille)
		{
			Array.Clear(_kills, 0, _kills.Length);
			_picked.Clear();
			_loot.Clear();
			_boss = boss;
			_runId = runId;
			_seed = seed;
			_bonusPermille = bonusPermille;
			_goldBonusPermille = Mathf.Clamp(RewardGranter.GetGoldBonusPermille(), 0, WorldBossRules.MaxKillBonusPermille);
			_expBonusPermille = Mathf.Clamp(MonsterKillReward.GetExpBonusPermille(), 0, WorldBossRules.MaxKillBonusPermille);
			_total = 0;
			_chests = 0;
			_bossKilled = false;
			_bossKillMs = 0;
			_dirty = false;
			_saveElapsed = 0f;
		}

		// 통로 처치 1건 — step 은 이 처치 직전까지 이어 온 연쇄의 구간이다(RiftChain).
		public static void OnKill(MonsterKillEvent e, int step)
		{
			// 서버가 받는 처치 수를 넘으면 정산이 통째로 거절된다 — 그 뒤 처치는 보상 없이 센다.
			if (_boss == null || _total >= WorldBossRules.MaxCorridorKills)
			{
				return;
			}

			int slot = WorldBossRules.GetKillSlot(WorldBossRules.GetKillGrade(e.MonsterID), step);
			int index = _kills[slot];
			_kills[slot]++;
			_total++;
			_dirty = true;

			int exp = WorldBossRules.GetKillExp(_boss, slot, _expBonusPermille);
			if (exp > 0)
			{
				Account.Instance.AddExp(exp);
			}

			_rolled.Clear();
			WorldBossRules.RollKill(_boss, _seed, slot, index, _goldBonusPermille, _bonusPermille, _rolled);
			drop(e.Position, slot, index);
		}

		// index 번째로 연 보물상자 — 상자 보상을 그 자리에 떨어뜨린다.
		public static void OpenChest(int index, Vector2 pos)
		{
			if (_boss == null)
			{
				return;
			}

			_chests = Mathf.Max(_chests, index + 1);
			_dirty = true;

			_rolled.Clear();
			WorldBossRules.RollChest(_boss, _seed, index, _bonusPermille, _rolled);
			drop(pos, WorldBossRules.ChestSlot, index);
		}

		// 보스를 쓰러뜨렸다 — 처치 시간을 정산에 싣고 곧바로 기기에 적는다(직후 앱이 꺼져도 다음 접속 정산이 처치를 안다).
		public static void MarkBossKilled(long elapsedMs)
		{
			_bossKilled = true;
			_bossKillMs = (elapsedMs > 0) ? elapsedMs : 1;
			_dirty = true;
			Save();
		}

		// 쓰러뜨린 보스 — 입장 때 판에 정한 하루 첫 처치 · 첫 처치로 보스 보상을 굴려 쓰러진 자리에 떨어뜨린다.
		public static void DropBoss(Vector2 pos, bool daily, bool firstKill)
		{
			if (_boss == null)
			{
				return;
			}

			_rolled.Clear();
			WorldBossRules.RollBoss(_boss, _seed, daily, _bonusPermille, firstKill, _rolled);
			drop(pos, WorldBossRules.BossSlot, 0);
		}

		// 균열 드랍을 주웠다(RewardDrop) — 번호를 정산에 싣고, 실제로 받은 것을 전리품으로 남긴다.
		public static void MarkPicked(int code, List<GrantedReward> received)
		{
			_picked.Add(code);
			_dirty = true;
			addLoot(received);
		}

		// 매 프레임 — 바뀐 것이 있으면 주기마다 기기에 적는다.
		public static void Tick(float dt)
		{
			if (_dirty == false)
			{
				return;
			}

			_saveElapsed += dt;
			if (_saveElapsed >= SaveInterval)
			{
				Save();
			}
		}

		// 지금까지를 판 정산 요청으로 기기에 적는다. 로컬 판이면 적지 않는다.
		public static void Save()
		{
			_saveElapsed = 0f;
			if (_dirty == false)
			{
				return;
			}

			_dirty = false;
			if (_runId <= 0 || NetworkManager.Instance.IsLoggedIn == false)
			{
				return;
			}

			RiftRunStore.Save(NetworkManager.Instance.UserKey, BuildRequest(_runId));
		}

		// 판 정산 요청 — 연 상자 수 · 칸별 처치 수 · 주운 드랍 번호 · 고정한 보너스 · 보스 처치 시간.
		// 이 판을 아직 시작하지 않았으면(통로에 들어가기 전) 판 번호만 싣는다 — 이전 판의 기록을 섞지 않는다.
		public static WorldBossSettleRequest BuildRequest(int runId)
		{
			WorldBossSettleRequest request = new WorldBossSettleRequest();
			request.runId = runId;
			if (runId != _runId)
			{
				return request;
			}

			request.chests = _chests;
			request.kills = (_total > 0) ? (int[])_kills.Clone() : null;
			request.picked = _picked.ToArray();
			request.goldBonusPermille = _goldBonusPermille;
			request.expBonusPermille = _expBonusPermille;
			request.bossKilled = _bossKilled;
			request.bossKillMs = _bossKillMs;
			return request;
		}

		// 정산 응답이 서버에 닿았는가(처리했든 거절했든) — 닿았으면 기기 기록을 지운다. 통신 실패면 남겨 다음 접속에 다시 보낸다.
		public static bool IsSettleReached(bool success, ServerResponse data)
		{
			return success == true || (data != null && string.IsNullOrEmpty(data.error) == false);
		}

		// 굴린 결과(_rolled)를 드랍 번호를 달아 떨어뜨린다. 대박 보상은 바닥에 두지 않고 바로 줍는다.
		private static void drop(Vector2 pos, int slot, int index)
		{
			_granted.Clear();
			_indexes.Clear();
			_codes.Clear();
			RewardGranter.FromRolled(_rolled, _granted, _indexes);

			// 장비 UID 는 드랍 번호로 정한다 — 서버가 정산할 때 같은 값으로 지급한다.
			for (int i = 0; i < _granted.Count; i++)
			{
				int code = WorldBossRules.GetDropCode(slot, index, _indexes[i]);
				_codes.Add(code);
				if (_granted[i].equipment != null && _runId > 0)
				{
					_granted[i].equipment.uid = EquipmentUid.ForRiftDrop(_runId, code);
				}
			}

			grantJackpots(pos);
			if (_granted.Count == 0)
			{
				return;
			}

			if (DropManager.HasInstance == false)
			{
				Debug.LogError("[RiftLoot] DropManager 가 없어 균열 드랍을 떨어뜨리지 못했다 — 줍지 못한 것으로 남는다.");
				return;
			}

			DropManager.Instance.SpawnRunDrops(pos, _granted, _codes);
		}

		// 대박 보상은 바로 지급하고 주운 것으로 친 뒤 목록에서 뺀다 — 남은 것만 떨어뜨린다.
		private static void grantJackpots(Vector2 pos)
		{
			for (int i = _granted.Count - 1; i >= 0; i--)
			{
				if (_granted[i].isJackpot == false)
				{
					continue;
				}

				EventManager.Instance.Publish(new JackpotDropEvent(_granted[i], pos));
				_jackpot.Clear();
				_jackpot.Add(_granted[i]);
				RewardGranter.ApplyAll(_jackpot, true);
				MarkPicked(_codes[i], _jackpot);
				_granted.RemoveAt(i);
				_codes.RemoveAt(i);
			}

			_jackpot.Clear();
		}

		// 같은 재화 · 아이템은 수량을 합친다. 장비는 한 점씩 둔다.
		private static void addLoot(List<GrantedReward> rewards)
		{
			for (int i = 0; i < rewards.Count; i++)
			{
				GrantedReward reward = rewards[i];
				int same = (reward.equipment == null) ? findStack(reward) : -1;
				if (same < 0)
				{
					_loot.Add(reward);
					continue;
				}

				GrantedReward merged = _loot[same];
				merged.count += reward.count;
				_loot[same] = merged;
			}
		}

		private static int findStack(GrantedReward reward)
		{
			for (int i = 0; i < _loot.Count; i++)
			{
				GrantedReward loot = _loot[i];
				if (loot.equipment == null && loot.type == reward.type && loot.itemId == reward.itemId && loot.currency == reward.currency)
				{
					return i;
				}
			}

			return -1;
		}
	}
}
