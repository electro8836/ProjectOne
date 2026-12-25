using UnityEngine;
using Cysharp.Threading.Tasks;
using ProjectOne.Field;
using ProjectOne.Map;
using ProjectOne.Shared;

namespace ProjectOne.Unit
{
	// 처치되면 작은 몬스터 여럿으로 나뉜다 (월드진행 설계 5.5 유적의 돌덩이 정령). 몬스터 프리펩에 붙인다.
	// 필드 방에서만 나뉜다 — 균열 통로는 판 정산이 스폰한 마릿수를 기준으로 처치를 받는다.
	// 나뉜 몬스터는 지역 드랍을 주지 않는다.
	public sealed class SplitOnDeath : MonoBehaviour
	{
		private const float SpawnClearance = 0.3f;

		[Tooltip("나뉘어 나오는 몬스터 (Monster.ID)")]
		[SerializeField]
		private int _monsterId;

		[SerializeField]
		private int _count = 2;

		[Tooltip("쓰러진 자리에서 좌우로 벌어지는 거리")]
		[SerializeField]
		private float _spread = 0.35f;

		private void Start()
		{
			// 처음 쓰러질 때 바로 나오도록 풀을 미리 만든다.
			MonsterPoolHub.Instance.GetOrCreatePoolAsync(_monsterId).Forget();
		}

		// Monster.Die 가 처치 순간에 부른다. 스폰 요청이 같은 순간에 활성 수에 잡혀야 조우가 먼저 끝나지 않는다.
		public void Split(Vector2 center, int level, RoomMutation mutation)
		{
			if (FieldDirector.HasInstance == false)
			{
				return;
			}

			for (int i = 0; i < _count; i++)
			{
				float angle = 2f * Mathf.PI * i / _count;
				Vector2 pos = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * _spread;
				spawnAsync(level, MapManager.Instance.ResolveSpawnPosition(new Vector3(pos.x, pos.y, 0f), SpawnClearance), mutation).Forget();
			}
		}

		private async UniTaskVoid spawnAsync(int level, Vector3 pos, RoomMutation mutation)
		{
			Monster monster = await MonsterSpawnManager.Instance.SpawnOneShotAsync(_monsterId, level, pos);
			if (monster == null)
			{
				return;
			}

			monster.SetMutation(mutation);
			monster.Brain.Blackboard.ChaseAnywhere = true;
		}
	}
}
