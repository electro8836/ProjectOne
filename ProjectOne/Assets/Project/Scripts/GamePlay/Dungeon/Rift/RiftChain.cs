using System.Collections.Generic;
using UnityEngine;
using ProjectOne.Combat;
using ProjectOne.Event;
using ProjectOne.Shared;
using ProjectOne.Unit;
using ProjectOne.Unit.Stats;

namespace ProjectOne.Dungeon
{
	// 균열 처치 연쇄 · 광란 (균열 설계 6장) — 통로에 있는 동안만 센다. WorldBossMode 가 통로에 들어갈 때 Begin, 나올 때 End 한다.
	//
	// 연쇄 : 마지막 처치 뒤 ChainWindow 초 안에 다음 처치가 없으면 끊긴다. 처치하는 순간의 연쇄 수로 통로 전리품 배율이 정해진다.
	//        배율은 처치 원장에 실려 서버가 같은 값으로 다시 굴린다(MonsterKillReward · FieldKillDto.lootPermille).
	// 광란 : 연쇄가 기준을 넘으면 끊길 때까지 이동속도가 오르고, 처치한 몬스터가 작게 터져 주변에 피해를 준다.
	//        폭발은 무기 공격이 아니다 — 적중 효과를 일으키지 않는다(TriggersOnHit false).
	public static class RiftChain
	{
		// 마지막 처치 뒤 이 시간 안에 다음 처치가 없으면 끊긴다 (설계 6.1 가안)
		public const float ChainWindow = 3f;

		// 광란 이동속도 증가 비율 — 이동속도는 비율 스탯(Amp)이 없어, 광란이 시작될 때의 이동속도에 이 비율을 곱해 Add 로 더한다.
		private const float FrenzyMoveSpeedRate = 0.2f;
		private const string FrenzySource = "RiftFrenzy";
		private const float BlastRadius = 1.6f;

		// 폭발 피해 — 히어로 공격력의 비율
		private const float BlastAtkRatio = 0.5f;

		private static readonly List<UnitBase> _targets = new List<UnitBase>(16);

		private static bool _active;
		private static int _optionPermille = RoomMutationRules.NoMultiplier;
		private static Hero _hero;
		private static object _owner;
		private static bool _frenzy;
		private static bool _blasting;

		public static int Chain { get; private set; }
		public static int BestChain { get; private set; }
		public static int Kills { get; private set; }

		// 연쇄가 끊기기까지 남은 시간(초)
		public static float Remain { get; private set; }

		public static bool IsActive
		{
			get { return _active; }
		}

		public static bool IsFrenzy
		{
			get { return _frenzy; }
		}

		// 지금 처치하면 붙을 통로 전리품 배율(퍼밀) — 연쇄 배율 × 옵션 보너스. 통로 밖이면 0(배율 없음).
		public static int LootPermille
		{
			get
			{
				if (_active == false)
				{
					return 0;
				}

				return WorldBossRules.GetChainPermille(Chain) * _optionPermille / RoomMutationRules.NoMultiplier;
			}
		}

		// 판을 시작할 때 — 처치 수 · 최고 연쇄를 비운다. 결과창이 읽으므로 End 에서는 지우지 않는다.
		// 이전 판이 아직 켜 둔 연쇄가 있어도 끈다 — 새 판이 연쇄를 가져간다.
		public static void ClearStats()
		{
			stop();
			BestChain = 0;
			Kills = 0;
		}

		// owner — 연쇄를 켠 판(모드). 다시 열기 때 이전 판이 늦게 End 를 불러도 새 판 연쇄를 끄지 않게 한다.
		public static void Begin(object owner, Hero hero, int optionPermille)
		{
			ClearStats();
			_owner = owner;
			_hero = hero;
			_optionPermille = optionPermille;
			_active = true;
			EventManager.Instance.Subscribe<MonsterKillEvent>(onMonsterKill);
		}

		// 통로를 나오거나 판이 끝날 때 — 켠 판만 끈다. 두 번 불려도 안전하다.
		public static void End(object owner)
		{
			if (owner != _owner)
			{
				return;
			}

			stop();
		}

		private static void stop()
		{
			if (_active == false)
			{
				return;
			}

			_active = false;
			_owner = null;
			setFrenzy(false);
			Chain = 0;
			Remain = 0f;
			_hero = null;
			EventManager.Instance.Unsubscribe<MonsterKillEvent>(onMonsterKill);
		}

		// 매 프레임 — 끊길 시간을 센다.
		public static void Tick(float dt)
		{
			if (_active == false || Chain <= 0)
			{
				return;
			}

			Remain -= dt;
			if (Remain > 0f)
			{
				return;
			}

			Chain = 0;
			Remain = 0f;
			setFrenzy(false);
		}

		private static void onMonsterKill(MonsterKillEvent e)
		{
			Chain++;
			Kills++;
			Remain = ChainWindow;
			if (Chain > BestChain)
			{
				BestChain = Chain;
			}

			if (_frenzy == true)
			{
				blast(e.Position);
			}

			if (Chain >= WorldBossRules.FrenzyChain)
			{
				setFrenzy(true);
			}
		}

		private static void setFrenzy(bool on)
		{
			if (_frenzy == on)
			{
				return;
			}

			_frenzy = on;
			if (_hero == null || _hero.Stats == null)
			{
				return;
			}

			StatContainer stats = _hero.Stats;
			stats.RemoveAllFromSource(FrenzySource);
			if (on == true)
			{
				stats.AddModifier(EDT.StatDetail.StatDetail_MoveSpeed_Add, stats.GetStat(EDT.Stat.Stat_MoveSpeed) * FrenzyMoveSpeedRate, FrenzySource);
			}
		}

		// 처치 자리 주변 몬스터에 피해. 폭발로 죽은 몬스터가 또 터지며 번지지 않게 한 번에 하나만 돈다.
		private static void blast(Vector2 pos)
		{
			if (_blasting == true || _hero == null || _hero.IsDead == true || _hero.Stats == null || UnitManager.HasInstance == false)
			{
				return;
			}

			_blasting = true;
			_targets.Clear();
			IReadOnlyList<UnitBase> monsters = UnitManager.Instance.GetByType(UnitType.Monster);
			for (int i = 0; i < monsters.Count; i++)
			{
				UnitBase monster = monsters[i];
				if (monster != null && monster.IsDead == false && (monster.CachedPos - pos).sqrMagnitude <= BlastRadius * BlastRadius)
				{
					_targets.Add(monster);
				}
			}

			DamageInfo info = new DamageInfo();
			info.Attacker = _hero;
			info.Damage = Mathf.Max(Mathf.RoundToInt(_hero.Stats.GetStat(EDT.Stat.Stat_Atk) * BlastAtkRatio), 1);
			info.TriggersOnHit = false;
			for (int i = 0; i < _targets.Count; i++)
			{
				info.HitPoint = _targets[i].CachedPos;
				((IDamageable)_targets[i]).TakeDamage(in info);
			}

			_targets.Clear();
			_blasting = false;
		}
	}
}
