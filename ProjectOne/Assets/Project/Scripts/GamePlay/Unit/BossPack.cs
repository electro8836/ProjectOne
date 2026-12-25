using System.Collections.Generic;
using UnityEngine;
using Cysharp.Threading.Tasks;
using ProjectOne.Map;
using ProjectOne.Utils;

namespace ProjectOne.Unit
{
	// 보스가 부른 졸개 무리 — 보스에 붙어 무리를 지켜본다 (BossSummonPack 이 부른다).
	// 졸개를 다 잡으면 보스의 강화를 바로 벗기고, 보스가 쓰러지면 남은 졸개를 처치 없이 걷는다(그래야 조우가 끝난다).
	public sealed class BossPack : MonoBehaviour
	{
		private const float SpawnClearance = 0.4f;

		private readonly List<Monster> _members = new List<Monster>(4);
		private UnitBase _boss;
		private EDT.Buff _empowerBuff;
		private VFXHandle _aura;
		private bool _active;
		private int _pending;

		// 보스가 풀로 돌아갈 때마다 바뀐다 — 그 전에 부른 졸개가 늦게 도착하면 걷는다.
		private int _generation;

		public static void Summon(UnitBase boss, int monsterId, int count, float radius, EDT.Buff empowerBuff, string auraVfx)
		{
			BossPack pack = boss.GetComponent<BossPack>();
			if (pack == null)
			{
				pack = boss.gameObject.AddComponent<BossPack>();
			}

			pack.summon(boss, monsterId, count, radius, empowerBuff, auraVfx);
		}

		private void summon(UnitBase boss, int monsterId, int count, float radius, EDT.Buff empowerBuff, string auraVfx)
		{
			_boss = boss;
			_empowerBuff = empowerBuff;
			_active = true;

			if (_aura == null && string.IsNullOrEmpty(auraVfx) == false)
			{
				_aura = VFXManager.Instance.Attach(auraVfx, transform, boss.ColliderOffset);
			}

			float startAngle = Random.Range(0f, 360f);
			for (int i = 0; i < count; i++)
			{
				float angle = (startAngle + i * 360f / count) * Mathf.Deg2Rad;
				Vector2 pos = boss.HitCenter + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
				_pending++;
				spawnAsync(monsterId, boss.Level, resolvePosition(pos)).Forget();
			}
		}

		private void Update()
		{
			if (_active == false)
			{
				return;
			}

			if (_boss.IsDead == true)
			{
				despawnMembers();
				finish();
				return;
			}

			if (_aura != null && _boss.BuffContainer.Has(_empowerBuff) == false)
			{
				releaseAura();
			}

			for (int i = _members.Count - 1; i >= 0; i--)
			{
				if (_members[i] == null || _members[i].IsDead == true)
				{
					_members.RemoveAt(i);
				}
			}

			if (_members.Count == 0 && _pending == 0)
			{
				_boss.BuffContainer.Remove(_empowerBuff);
				finish();
			}
		}

		// 보스가 풀로 돌아갔다 — 졸개는 부른 쪽(방 정리)이 함께 걷으므로 여기서는 놓기만 한다.
		private void OnDisable()
		{
			_generation++;
			_members.Clear();
			_active = false;
			if (_aura != null && VFXManager.HasInstance == true)
			{
				VFXManager.Instance.ReleaseNextFrame(_aura);
			}

			_aura = null;
		}

		private async UniTaskVoid spawnAsync(int monsterId, int level, Vector3 pos)
		{
			int generation = _generation;
			Monster monster = await MonsterSpawnManager.Instance.SpawnOneShotAsync(monsterId, level, pos);
			_pending--;
			if (monster == null)
			{
				return;
			}

			if (generation != _generation || _active == false)
			{
				MonsterSpawnManager.Instance.Despawn(monster);
				return;
			}

			monster.Brain.Blackboard.ChaseAnywhere = true;
			_members.Add(monster);
		}

		private void despawnMembers()
		{
			for (int i = 0; i < _members.Count; i++)
			{
				if (_members[i] != null && _members[i].IsDead == false)
				{
					MonsterSpawnManager.Instance.Despawn(_members[i]);
				}
			}

			_members.Clear();
		}

		private void finish()
		{
			_active = false;
			releaseAura();
		}

		private void releaseAura()
		{
			if (_aura == null)
			{
				return;
			}

			// 종료 중에는 매니저가 먼저 사라졌을 수 있다.
			if (VFXManager.HasInstance == true)
			{
				VFXManager.Instance.Release(_aura);
			}

			_aura = null;
		}

		// 벽 너머로 떨어지면 보스 자리에 부른다 — 졸개는 보스를 통과한다.
		private Vector3 resolvePosition(Vector2 desired)
		{
			Vector2 from = _boss.HitCenter;
			if (MapManager.Instance.HasLineOfSight(from, desired) == false)
			{
				desired = from;
			}

			return MapManager.Instance.ResolveSpawnPosition(new Vector3(desired.x, desired.y, 0f), SpawnClearance);
		}
	}
}
