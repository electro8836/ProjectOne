using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;
using ProjectOne.Event;
using ProjectOne.Map;
using ProjectOne.Skill;
using ProjectOne.Unit;

namespace ProjectOne.Dungeon
{
	// 타락한 왕의 기믹 (월드진행 설계 6.5) — 월드보스 판 동안 WorldBossMode 가 매 프레임 Tick 한다.
	//
	// 기사 병사 소환 — 45초마다 3마리. 15초 안에 다 잡지 못하면 남은 병사가 제자리에서 예고 뒤 동시에 자폭한다.
	// 보호막 + 수정 — 2페이즈 진입(전환 시전이 끝난 때)과 이후 깨질 때마다 60초 뒤에 보호막을 두르고 수정 3개를 세운다.
	//                 수정을 모두 부수면 보호막이 깨지고 보스가 6초 동안 무력화된다(기믹 성공 기절 — 받는 피해 증가 포함).
	// 둘은 겹치지 않는다 — 보호막 중에는 소환 시계가 멈추고, 병사가 남아 있으면 보호막이 기다린다.
	// 균열 고유 옵션 "왕의 호위"(균열 설계 5.2)를 켜면 병사가 정예 호위로 바뀐다 — 한 번에 5마리, 최대 체력 2배.
	// 병사·수정은 처치 없이 걷어야 판이 끝나므로(AreMonstersCleared) 보스가 쓰러지면 남은 것을 풀로 돌린다.
	public sealed class FallenKingGimmick
	{
		public const int MonsterId = 30401;

		// 균열 고유 옵션 "왕의 호위" (RiftOption.ID)
		public const int RoyalGuardOptionId = 101;

		private const int SoldierId = 10401;
		private const int CrystalId = 30402;

		private const float SummonInterval = 45f;
		private const int SoldierCount = 3;
		private const int RoyalGuardCount = 5;
		private const float RoyalGuardHpAmp = 1f;		// 최대 체력 증폭 +100%
		private const string RoyalGuardSource = "RoyalGuard";
		private const float SoldierSpawnRadius = 2.5f;
		private const float SoldierLifetime = 15f;
		private const float BlastTelegraph = 1.2f;
		private const float BlastRadius = 2f;

		// 장판(BossTelegraphField.Update)과 이 Tick 의 프레임 내 순서는 정해져 있지 않다 —
		// 병사를 먼저 걷으면 장판이 시전자 없음으로 효과 없이 사라지므로 조금 늦게 걷는다.
		private const float BlastDespawnDelay = 0.1f;

		private const float ShieldInterval = 60f;
		private const int CrystalCount = 3;
		private const float CrystalRadius = 5f;

		// 무적 버프처럼 시간에 기대지 않는다 — 수정을 다 부수거나 판이 끝날 때 직접 벗긴다.
		private const float ShieldDuration = 9999f;

		private const float SpawnClearance = 0.5f;
		private const string BlastBlockKey = "FallenKingBlast";

		private readonly Monster _boss;
		private readonly int _level;

		// 보스가 처음 선 자리 — 수정을 그 둘레(아레나 구석 방향)에 세운다.
		private readonly Vector2 _arenaCenter;

		private readonly bool _royalGuard;
		private readonly List<Monster> _soldiers = new List<Monster>(RoyalGuardCount);
		private readonly List<Monster> _crystals = new List<Monster>(CrystalCount);
		private readonly List<UnitBase> _selfBuffer = new List<UnitBase>(1);

		private float _summonTimer = SummonInterval;

		// 병사가 남아 있는 동안 — 자폭까지 남은 시간, 자폭 예고가 깔렸는지
		private float _soldierTimer;
		private bool _blasting;
		private int _pendingSoldiers;

		private bool _phase2;
		private float _shieldTimer;
		private bool _shielded;
		private int _pendingCrystals;

		private bool _stopped;

		public FallenKingGimmick(Monster boss, int level, bool royalGuard)
		{
			_boss = boss;
			_level = level;
			_royalGuard = royalGuard;
			// CachedPos 는 첫 Update 에서야 채워진다 — 스폰 직후라 트랜스폼을 읽는다.
			_arenaCenter = boss.transform.position;
			EventManager.Instance.Subscribe<SkillCastEvent>(onSkillCast);
		}

		// 보스가 쓰러졌으면 남은 병사·수정을 걷고 멈춘다.
		public void Tick(float dt)
		{
			if (_stopped == true)
			{
				return;
			}

			if (_boss == null || _boss.IsDead == true)
			{
				Stop();
				return;
			}

			tickSoldiers(dt);
			tickShield(dt);
		}

		// 판 종료(클리어 · 재소환 · 이탈) 때도 부른다 — 두 번 불려도 안전하다.
		public void Stop()
		{
			if (_stopped == true)
			{
				return;
			}

			_stopped = true;
			EventManager.Instance.Unsubscribe<SkillCastEvent>(onSkillCast);

			for (int i = 0; i < _soldiers.Count; i++)
			{
				// 씬이 내려가며 이미 파괴됐을 수 있다.
				if (_soldiers[i] == null)
				{
					continue;
				}

				BossTelegraphField.CancelAll(_soldiers[i]);
				_soldiers[i].UnblockMove(BlastBlockKey);
				despawn(_soldiers[i]);
			}

			_soldiers.Clear();

			for (int i = 0; i < _crystals.Count; i++)
			{
				despawn(_crystals[i]);
			}

			_crystals.Clear();

			if (_boss != null && _boss.IsDead == false && _boss.BuffContainer != null)
			{
				_boss.BuffContainer.Remove(EDT.Buff.BUFF_FallenKing_Shield);
			}
		}

		// ── 기사 병사 ─────────────────────────────────────────────────

		private void tickSoldiers(float dt)
		{
			removeDead(_soldiers);

			bool soldiersOut = _soldiers.Count > 0 || _pendingSoldiers > 0;
			if (soldiersOut == true)
			{
				tickSoldierLife(dt);
				return;
			}

			// 보호막 중에는 소환 시계가 멈춘다 — 보호막과 병사가 겹치지 않게.
			if (_shielded == true || _pendingCrystals > 0)
			{
				return;
			}

			_summonTimer -= dt;
			if (_summonTimer > 0f)
			{
				return;
			}

			_summonTimer = SummonInterval;
			_soldierTimer = SoldierLifetime;
			_blasting = false;

			int count = (_royalGuard == true) ? RoyalGuardCount : SoldierCount;
			float startAngle = Random.Range(0f, 360f);
			for (int i = 0; i < count; i++)
			{
				float angle = (startAngle + i * 360f / count) * Mathf.Deg2Rad;
				Vector2 offset = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * SoldierSpawnRadius;
				_pendingSoldiers++;
				spawnSoldierAsync(resolvePosition(_boss.CachedPos + offset)).Forget();
			}
		}

		// 15초가 지나면 남은 병사를 세우고 발밑에 자폭 예고를 깐다. 예고가 다 차면 터지고(장판이 피해를 건다) 병사는 사라진다.
		// 예고 중에 잡힌 병사의 장판은 BossTelegraphField 가 효과 없이 걷는다.
		private void tickSoldierLife(float dt)
		{
			_soldierTimer -= dt;
			if (_soldierTimer > 0f || _pendingSoldiers > 0)
			{
				return;
			}

			if (_blasting == false)
			{
				_blasting = true;
				_soldierTimer = BlastTelegraph + BlastDespawnDelay;
				for (int i = 0; i < _soldiers.Count; i++)
				{
					Monster soldier = _soldiers[i];
					soldier.BlockMove(BlastBlockKey);
					soldier.Mover.Stop();
					BossTelegraphField.Spawn(soldier, EDT.Skill.None, SkillEffect.SE_FallenKing_SoldierBlast_Damage,
						BossTelegraphField.Shape.Circle, soldier.CachedPos, Vector2.right, BlastRadius, 0f, BlastTelegraph);
				}

				return;
			}

			// 장판이 터진 뒤 — 남은 병사를 걷는다.
			for (int i = 0; i < _soldiers.Count; i++)
			{
				_soldiers[i].UnblockMove(BlastBlockKey);
				despawn(_soldiers[i]);
			}

			_soldiers.Clear();
			_blasting = false;
		}

		private async UniTaskVoid spawnSoldierAsync(Vector3 pos)
		{
			Monster soldier = await MonsterSpawnManager.Instance.SpawnOneShotAsync(SoldierId, _level, pos, 0);
			_pendingSoldiers--;
			if (soldier == null)
			{
				return;
			}

			if (_stopped == true)
			{
				despawn(soldier);
				return;
			}

			applyRoyalGuard(soldier);
			_soldiers.Add(soldier);
		}

		// 풀에서 다시 꺼낸 병사의 이전 강화를 걷고, 왕의 호위면 체력을 올려 새 최대치로 채운다.
		private void applyRoyalGuard(Monster soldier)
		{
			if (soldier.Stats == null)
			{
				return;
			}

			soldier.Stats.RemoveAllFromSource(RoyalGuardSource);
			if (_royalGuard == false)
			{
				return;
			}

			soldier.Stats.AddModifier(StatDetail.StatDetail_MaxHp_Amp, RoyalGuardHpAmp, RoyalGuardSource);
			if (soldier.Vitals != null)
			{
				soldier.Vitals.FullHeal();
			}
		}

		// ── 보호막 + 수정 ─────────────────────────────────────────────

		// 2페이즈 전환 시전이 나가면 그 시전이 끝나는 시점에 첫 보호막을 두른다.
		private void onSkillCast(SkillCastEvent e)
		{
			if (e.Caster != _boss || e.SkillId != EDT.Skill.Skill_Monster_FallenKing_PhaseShift)
			{
				return;
			}

			Table_Skill.Row row = Table_Skill.Get(e.SkillId);
			_phase2 = true;
			_shieldTimer = (row != null) ? row.CastingParam : 0f;
		}

		private void tickShield(float dt)
		{
			if (_phase2 == false)
			{
				return;
			}

			if (_shielded == true)
			{
				removeDead(_crystals);
				if (_crystals.Count == 0 && _pendingCrystals == 0)
				{
					breakShield();
				}

				return;
			}

			_shieldTimer -= dt;

			// 병사가 남아 있으면 기다린다 — 병사 처리가 끝난 뒤에 두른다.
			if (_shieldTimer > 0f || _soldiers.Count > 0 || _pendingSoldiers > 0)
			{
				return;
			}

			// 전환 무적이 남아 있으면 기다린다 — 무적 대상에는 효과가 걸리지 않아 보호막 수치가 빠진 채 남는다.
			if (_boss.BuffContainer != null && _boss.BuffContainer.Has(EDT.Buff.BUFF_Invincible) == true)
			{
				return;
			}

			raiseShield();
		}

		private void raiseShield()
		{
			if (_boss.BuffContainer != null)
			{
				_boss.BuffContainer.Apply(EDT.Buff.BUFF_FallenKing_Shield, ShieldDuration, 1, _boss, EDT.Skill.None);
			}

			_shielded = true;

			float startAngle = Random.Range(0f, 360f);
			for (int i = 0; i < CrystalCount; i++)
			{
				float angle = (startAngle + i * 360f / CrystalCount) * Mathf.Deg2Rad;
				Vector2 offset = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * CrystalRadius;
				_pendingCrystals++;
				spawnCrystalAsync(resolvePosition(_arenaCenter + offset)).Forget();
			}
		}

		// 보호막을 벗기고 기믹 성공 기절을 건다 — 보스는 상태이상 면역이지만 BUFF_BreakStun 은 IgnoreImmune 이다.
		private void breakShield()
		{
			_shielded = false;
			_shieldTimer = ShieldInterval;

			if (_boss.BuffContainer != null)
			{
				_boss.BuffContainer.Remove(EDT.Buff.BUFF_FallenKing_Shield);
			}

			// 기믹에 성공했는데 이미 깔린 장판에 맞지 않게 먼저 걷는다.
			BossTelegraphField.CancelAll(_boss);

			_selfBuffer.Clear();
			_selfBuffer.Add(_boss);
			SkillEffectApplier.Apply(SkillEffect.SE_FallenKing_ShieldBreak_Stun, _boss, EDT.Skill.None, _selfBuffer, 0);
			_selfBuffer.Clear();
		}

		private async UniTaskVoid spawnCrystalAsync(Vector3 pos)
		{
			Monster crystal = await MonsterSpawnManager.Instance.SpawnOneShotAsync(CrystalId, _level, pos, 0);
			_pendingCrystals--;
			if (crystal == null)
			{
				return;
			}

			if (_stopped == true)
			{
				despawn(crystal);
				return;
			}

			_crystals.Add(crystal);
		}

		// ── 공통 ──────────────────────────────────────────────────────

		private static void removeDead(List<Monster> list)
		{
			for (int i = list.Count - 1; i >= 0; i--)
			{
				if (list[i] == null || list[i].IsDead == true)
				{
					list.RemoveAt(i);
				}
			}
		}

		// 처치가 아닌 풀 반환 — 처치 카운트·경험치가 생기지 않는다.
		private static void despawn(Monster monster)
		{
			if (monster == null || monster.IsDead == true || MonsterSpawnManager.HasInstance == false)
			{
				return;
			}

			MonsterSpawnManager.Instance.Despawn(monster);
		}

		private static Vector3 resolvePosition(Vector2 desired)
		{
			if (MapManager.HasInstance == false)
			{
				return desired;
			}

			return MapManager.Instance.ResolveSpawnPosition(desired, SpawnClearance);
		}
	}
}
