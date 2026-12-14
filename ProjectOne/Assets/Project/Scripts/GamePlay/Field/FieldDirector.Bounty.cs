using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;
using ProjectOne.Map;
using ProjectOne.Network;
using ProjectOne.Shared;
using ProjectOne.UI;
using ProjectOne.Unit;
using ProjectOne.UserData;
using ProjectOne.Localizing;

namespace ProjectOne.Field
{
	// 수배 몬스터 (계급 설계 4.6 · 월드진행 설계 9장).
	//
	//   출현 : 받은 수배 의뢰가 걸린 방에서 출현 처치 수를 채우면 서버에 수배 런을 받고 한 마리 띄운다.
	//          레벨 = 방 몬스터 레벨 + 등급 가산, 특성은 의뢰에 적힌 대로.
	//   처치 : 서버에 수배 정산을 보낸다. 출현 처치가 아직 정산되지 않았으면(pending) 잠시 뒤 다시 보낸다.
	//   이탈 : 방을 떠나거나 죽어 몬스터가 정리되면 진행은 그대로 두고, 다시 들어오면 체력이 가득 찬 채로 새로 나온다.
	// 로그인하지 않은 상태에서는 의뢰가 없으므로 나오지 않는다.
	public sealed partial class FieldDirector
	{
		private const Localization BountyAppeared = Localization.Contract_BountyAppeared;

		// 수배 정산 재시도 간격(실제 시간 초)과 횟수 — 줍지 않은 바닥 드랍의 강제 정리(FieldKillLedger 90초) + 배치 전송을 넘길 만큼
		private const float BountyRetrySeconds = 5f;
		private const int BountyMaxRetries = 30;

		private Monster _bountyMonster;
		private int _bountySlot = -1;
		private int _bountyRunId;
		private bool _bountyStarting;
		private float _bountyRetryAt;

		// 처치를 보내 놓고 서버 확인을 기다리는 런 — 기다리는 동안 같은 의뢰의 수배를 다시 띄우지 않는다
		private int _bountySettleRunId;
		private int _bountySettleTries;
		private float _bountySettleAt;
		private bool _bountySettling;

		// 방의 몬스터 보충과 함께 매 프레임 — 띄울 차례면 런을 받는다.
		private void updateBounty(Vector2 heroPos)
		{
			if (_bountySettleRunId > 0)
			{
				updateBountySettle();
				return;
			}

			if (_bountyStarting == true || Time.time < _bountyRetryAt || isBountyAlive() == true || NetworkManager.Instance.IsLoggedIn == false)
			{
				return;
			}

			int slot = Account.Instance.Mercenary.FindAcceptedSlot(_current.Data.ID);
			if (slot < 0 || ContractRules.IsBountyReady(Account.Instance.Mercenary.GetSlot(slot)) == false)
			{
				return;
			}

			_bountyStarting = true;
			_bountySlot = slot;
			NetworkManager.Instance.RequestContractBountyStart(slot, onBountyStartResponse);
		}

		private void onBountyStartResponse(bool success, ContractBountyStartResponse data, string error)
		{
			if (this == null)
			{
				return;
			}

			if (success == false || data == null)
			{
				Debug.LogWarning($"[FieldDirector] 수배 런 발급 실패: {error}");
				_bountyRetryAt = Time.time + RetrySeconds;
				_bountyStarting = false;
				return;
			}

			// 응답을 기다리는 사이 방을 옮겼으면 띄우지 않는다 — 돌아오면 다시 받는다.
			ContractSlotDto slot = Account.Instance.Mercenary.GetSlot(_bountySlot);
			if (_current == null || slot == null || slot.roomId != _current.Data.ID || _transitioning == true)
			{
				_bountyStarting = false;
				return;
			}

			_bountyRunId = data.runId;
			spawnBountyAsync(slot).Forget();
		}

		private async UniTaskVoid spawnBountyAsync(ContractSlotDto slot)
		{
			Vector2 point = pickSpawnPoint(_hero.transform.position, -1);
			Vector3 pos = MapManager.Instance.ResolveSpawnPosition(new Vector3(point.x, point.y, 0f), SpawnUnitRadius);
			Monster monster = await MonsterSpawnManager.Instance.SpawnOneShotAsync(slot.bountyMonsterId, ContractRules.GetBountyLevel(slot), pos);
			_bountyStarting = false;
			if (this == null || monster == null)
			{
				return;
			}

			monster.SetBounty(slot.bountyTraits);
			if (monster.Brain != null)
			{
				monster.Brain.Blackboard.ChaseAnywhere = true;
			}

			_bountyMonster = monster;
			UIManager.Instance.ShowAlertMessage(Loc.Get(BountyAppeared));
		}

		// 방을 옮기거나 몬스터가 정리되면(풀 반환) 끊는다.
		private bool isBountyAlive()
		{
			if (_bountyMonster == null)
			{
				return false;
			}

			if (_bountyMonster.IsDead == true || _bountyMonster.gameObject.activeInHierarchy == false)
			{
				_bountyMonster = null;
				return false;
			}

			return true;
		}

		// 방이 바뀌면 — 띄운 수배는 ClearAlive 가 치웠다.
		private void resetBounty()
		{
			_bountyMonster = null;
		}

		private void onBountyKilled()
		{
			_bountyMonster = null;
			if (_bountyRunId <= 0)
			{
				return;
			}

			_bountySettleRunId = _bountyRunId;
			_bountyRunId = 0;
			_bountySettleTries = 0;
			_bountySettleAt = 0f;
		}

		private void updateBountySettle()
		{
			if (_bountySettling == true || Time.realtimeSinceStartup < _bountySettleAt)
			{
				return;
			}

			_bountySettling = true;
			_bountySettleTries++;
			NetworkManager.Instance.RequestContractBountySettle(_bountySettleRunId, onBountySettleResponse);
		}

		private void onBountySettleResponse(bool success, ContractBountySettleResponse data, string error)
		{
			_bountySettling = false;
			if (success == true && data != null && data.pending == false)
			{
				_bountySettleRunId = 0;
				Account.Instance.Mercenary.ApplyServer(data.mercenary, -1);
				return;
			}

			// 출현 처치가 정산되기를 기다린다. 끝내 확인되지 않으면 포기한다 — 다시 들어오면 수배가 다시 나온다.
			if (success == false || _bountySettleTries >= BountyMaxRetries)
			{
				Debug.LogWarning($"[FieldDirector] 수배 정산 실패(시도 {_bountySettleTries}): {error}");
				_bountySettleRunId = 0;
				return;
			}

			if (this != null)
			{
				_bountySettleAt = Time.realtimeSinceStartup + BountyRetrySeconds;
			}
		}
	}
}
