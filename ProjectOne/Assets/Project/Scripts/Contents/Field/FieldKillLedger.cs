using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.Shared;
using ProjectOne.Utils;

namespace ProjectOne.Field
{
	// 필드 처치 원장 — 시드 기반 배치 정산의 클라 쪽 기록.
	//
	// 처치마다 killIndex 를 발급하고, 그 처치에서 떨어진 드랍이 **모두 정리될 때까지**(주움·소멸·씬 이탈) 붙잡아 둔다.
	// 정리된 처치는 killIndex 순서대로 앞에서부터 묶어 서버로 보낸다 — 서버는 nextKillIndex 부터 연속된 배치만 받는다.
	// 서버는 같은 시드로 추첨을 재현해 pickedMask 의 보상만 지급하므로, 클라가 결과를 위조할 수 없다.
	// 게이지 상자도 처치에 실어 같은 방식으로 정산한다(TryOpenBox).
	//
	// 정산되지 않은 처치는 기기에도 남긴다(SaveIfDirty) — 앱이 튕기면 다음 로그인에서 이어 정산한다.
	//
	// 로그인 세션(서버 발급 seed)이 없으면 비활성이다 — 그때는 처치 보상이 예전처럼 로컬로만 지급된다.
	public sealed class FieldKillLedger : Singleton<FieldKillLedger>
	{
		// pickedMask(long) 의 비트 수 — 처치 1건에서 추적할 수 있는 보상 수 상한.
		public const int MaxTrackedRewards = 64;

		// 드랍 수명(60초) 뒤에도 정리 신호가 오지 않은 처치는 미획득으로 확정한다(신호 누락 대비 안전망).
		private const float ForceResolveSeconds = 90f;

		private sealed class KillRecord
		{
			public FieldKillDto dto;
			public int rewardCount;
			public long resolvedMask;
			public int exp;
			public float createdAt;
			public bool sending;

			// 한 번이라도 서버에 보냈다 — 응답이 유실됐어도 이미 반영됐을 수 있어 상자를 더 실으면 안 된다.
			public bool sent;

			// 상자에서 나온 보상 수 — 장비 UID 번호를 이어 붙인다.
			public int boxRewardCount;
		}

		private readonly List<KillRecord> _kills = new List<KillRecord>();

		// 서버에 아직 반영되지 않은 사냥 중 사망 — 정산에 실어 보낸다. 기기에는 남기지 않는다(튕기면 그 사망은 깎지 않는다).
		private readonly List<FieldDeathDto> _deaths = new List<FieldDeathDto>();
		private int _nextDeathIndex;

		// 기기 기록의 주인 — 다른 계정으로 로그인하면 쓰지 않는다.
		private string _userKey = string.Empty;

		// 마지막 저장 뒤로 바뀐 것이 있다.
		private bool _dirty;

		// 바로 정산할 처치(대박 드랍)의 번호. 없으면 -1.
		private int _urgentKillIndex = -1;

		// 정산에 실패한 뒤 대박 처치를 다시 보내기까지의 시간(초) — 막지 않으면 확인할 때마다 요청이 나간다.
		private const float UrgentRetrySeconds = 30f;
		private float _urgentRetryAt;

		private long _seed;
		private int _epoch;
		private int _nextKillIndex;
		private bool _active;

		private FieldKillLedger() { }

		public bool IsActive
		{
			get { return _active; }
		}

		public long Seed
		{
			get { return _seed; }
		}

		public int Epoch
		{
			get { return _epoch; }
		}

		public int NextKillIndex
		{
			get { return _nextKillIndex; }
		}

		// 아직 서버에 반영되지 않은 처치 경험치 합 — 서버 권위 경험치로 덮을 때 더해 줘야 줄어들지 않는다.
		public int UnsettledExp()
		{
			int sum = 0;
			for (int i = 0; i < _kills.Count; i++)
			{
				sum += _kills[i].exp;
			}

			return sum;
		}

		// 로그인 직후·맵 이동 때 서버 세션으로 시작한다. 이전 세션의 미전송 처치는 버린다(서버도 새 세션이다).
		public void Begin(FieldSessionDto session, string userKey)
		{
			_kills.Clear();
			_deaths.Clear();
			_userKey = userKey;
			_dirty = false;
			_urgentKillIndex = -1;
			_urgentRetryAt = 0f;
			FieldKillStore.Delete();

			_active = session != null && session.seed != 0;
			if (_active == false)
			{
				return;
			}

			_seed = session.seed;
			_epoch = session.epoch;
			_nextKillIndex = session.nextKillIndex;
			_nextDeathIndex = session.nextDeathIndex;
		}

		// 처치 1건을 등록하고 killIndex 를 소비한다. 호출 전에 NextKillIndex 로 시드를 만들어 굴려 둔다.
		public void Register(FieldKillDto dto, int rewardCount, int exp)
		{
			KillRecord record = new KillRecord();
			record.dto = dto;
			record.rewardCount = rewardCount > MaxTrackedRewards ? MaxTrackedRewards : rewardCount;
			record.exp = exp;
			record.createdAt = Time.realtimeSinceStartup;
			_kills.Add(record);

			_nextKillIndex = dto.killIndex + 1;
			_dirty = true;
		}

		// 드랍 하나의 결과를 기록한다. 이미 정리된 보상이면 false — 호출자는 지급하지 않는다
		// (서버에 미획득으로 이미 확정됐거나 보낸 뒤라 로컬만 받으면 어긋난다).
		public bool TryResolve(int killIndex, int rewardIndex, bool picked)
		{
			KillRecord record = find(killIndex);
			if (record == null || rewardIndex < 0 || rewardIndex >= record.rewardCount || record.sending == true)
			{
				return false;
			}

			long bit = 1L << rewardIndex;
			if ((record.resolvedMask & bit) != 0)
			{
				return false;
			}

			record.resolvedMask |= bit;
			if (picked == true)
			{
				record.dto.pickedMask |= bit;
				_dirty = true;
			}

			return true;
		}

		// 게이지 상자를 연다 — 그 방의 마지막 처치에 싣는다. 실을 처치가 없으면(모두 보냄) false, 다음 처치 때 다시 부른다.
		// killIndex·ordinal 은 추첨 시드, firstRewardIndex 는 장비 UID 번호의 시작이다(FieldBoxRules).
		public bool TryOpenBox(int roomId, int day, out int killIndex, out int ordinal, out int firstRewardIndex)
		{
			killIndex = -1;
			ordinal = 0;
			firstRewardIndex = 0;
			if (_kills.Count == 0)
			{
				return false;
			}

			KillRecord record = _kills[_kills.Count - 1];
			if (record.sent == true || record.dto.roomId != roomId || record.dto.boxCount >= FieldBoxRules.MaxBoxesPerKill)
			{
				return false;
			}

			// 한 처치의 상자는 같은 날 것으로 센다.
			if (record.dto.boxCount > 0 && record.dto.boxDay != day)
			{
				return false;
			}

			killIndex = record.dto.killIndex;
			ordinal = record.dto.boxCount;
			firstRewardIndex = FieldBoxRules.FirstRewardIndex + record.boxRewardCount;
			record.dto.boxCount++;
			record.dto.boxDay = day;
			_dirty = true;
			return true;
		}

		// 방금 연 상자에서 나온 보상 수를 적는다.
		public void AddBoxRewards(int killIndex, int count)
		{
			KillRecord record = find(killIndex);
			if (record != null)
			{
				record.boxRewardCount += count;
			}
		}

		// 드랍이 정리되지 않아 아직 보낼 수 없는 처치 가운데 이미 받은 보상(주운 드랍·연 상자)이 있는가.
		// 그 보상은 이미 지갑·가방에 있어, 서버가 모르는 채로 쓰면(강화·분해 등) 거절된다.
		public bool HasBlockedGrant()
		{
			for (int i = countResolved(); i < _kills.Count; i++)
			{
				if (_kills[i].dto.boxCount > 0 || _kills[i].dto.pickedMask != 0)
				{
					return true;
				}
			}

			return false;
		}

		// 이 처치를 주기를 기다리지 않고 정산한다 — 대박 드랍.
		public void MarkUrgent(int killIndex)
		{
			if (killIndex > _urgentKillIndex)
			{
				_urgentKillIndex = killIndex;
			}
		}

		// 바로 정산할 처치를 지금 보낼 수 있는가 — 그 앞의 드랍이 모두 정리돼야 순서대로 보낼 수 있다.
		public bool IsUrgentReady()
		{
			if (_urgentKillIndex < 0 || _kills.Count == 0 || _kills[0].sending == true || Time.realtimeSinceStartup < _urgentRetryAt)
			{
				return false;
			}

			return countResolved() > _urgentKillIndex - _kills[0].dto.killIndex;
		}

		// 바뀐 것이 있으면 기기에 남긴다.
		public void SaveIfDirty()
		{
			if (_dirty == false || _active == false)
			{
				return;
			}

			if (_kills.Count == 0)
			{
				FieldKillStore.Delete();
			}
			else
			{
				FieldKillStore.Save(_userKey, _seed, pack(_kills.Count));
			}

			// 저장에 실패하면 여기까지 오지 않는다 — 다음 주기에 다시 저장한다.
			_dirty = false;
		}

		// 그 계정의 미정산 처치를 세션 시드와 함께 꺼내 본다 — 앱을 켠 채 타이틀로 돌아와 다시 로그인할 때 쓴다(DataLoadState).
		public bool TryPeekUnsettled(string userKey, out long sessionSeed, out FieldKillBatchDto kills)
		{
			sessionSeed = 0;
			kills = null;
			if (_active == false || _userKey != userKey || _kills.Count == 0)
			{
				return false;
			}

			sessionSeed = _seed;
			kills = PeekUnsettled();
			return true;
		}

		// 남은 드랍을 전부 미획득으로 확정한다 — 씬 이탈(드랍 풀 파괴)·앱 종료 시점.
		public void ResolveAll()
		{
			for (int i = 0; i < _kills.Count; i++)
			{
				_kills[i].resolvedMask = fullMask(_kills[i].rewardCount);
			}
		}

		// 앞에서부터 연속으로 정리된 처치를 묶는다. 전송 중인 배치가 있거나 보낼 것이 없으면 null.
		public FieldKillBatchDto BuildBatch()
		{
			if (_active == false || _kills.Count == 0 || _kills[0].sending == true)
			{
				return null;
			}

			int count = Mathf.Min(countResolved(), FieldKillBatch.MaxPerSettle);
			if (count == 0)
			{
				return null;
			}

			for (int i = 0; i < count; i++)
			{
				_kills[i].sending = true;
				_kills[i].sent = true;
			}

			// 즉시 전송은 한 번만 한다 — 실패하면 다음 주기가 다시 보낸다.
			if (_urgentKillIndex < _kills[0].dto.killIndex + count)
			{
				_urgentKillIndex = -1;
			}

			return pack(count);
		}

		// 로딩(세션 교체) 시점 — 남은 처치를 전부 꺼낸다. ResolveAll 직후라 모두 정리된 상태다.
		// 전송 중인 주기 배치도 함께 보낸다(서버가 번호로 거른다). 그 배치가 일부만 정산되거나 실패했을 때 번호가 비면 서버가 받지 않는다.
		public FieldKillBatchDto TakeRemaining()
		{
			List<FieldKillDto> batch = new List<FieldKillDto>();
			for (int i = 0; i < _kills.Count; i++)
			{
				KillRecord record = _kills[i];
				record.sending = true;
				record.sent = true;
				batch.Add(record.dto);
			}

			return FieldKillBatch.Pack(batch);
		}

		// 방 클리어·실패 요청에 실을 미정산 처치 — 드랍 정리 여부와 상관없이 전부(전송 중 포함, 서버가 번호로 거른다).
		public FieldKillBatchDto PeekUnsettled()
		{
			for (int i = 0; i < _kills.Count; i++)
			{
				_kills[i].sent = true;
			}

			return pack(_kills.Count);
		}

		// 서버 응답 — serverNextKillIndex 미만은 서버에 반영(또는 거절로 폐기)됐으므로 지운다.
		public void OnSettled(int serverNextKillIndex)
		{
			int removeCount = 0;
			while (removeCount < _kills.Count && _kills[removeCount].dto.killIndex < serverNextKillIndex)
			{
				removeCount++;
			}

			if (removeCount > 0)
			{
				_kills.RemoveRange(0, removeCount);
				_dirty = true;
			}

			clearSending();
		}

		// 사냥 중 사망 — 서버가 그 앞 처치까지 게이지를 쌓은 뒤 깎도록 지금의 다음 처치 번호를 함께 적는다.
		public void RecordDeath(int roomId)
		{
			if (_active == false)
			{
				return;
			}

			FieldDeathDto death = new FieldDeathDto();
			death.deathIndex = _nextDeathIndex;
			death.killIndex = _nextKillIndex;
			death.roomId = roomId;
			_deaths.Add(death);
			_nextDeathIndex++;
		}

		// 정산에 실을 사망 — 서버가 번호로 이미 반영한 것을 거르므로 아직 확인받지 못한 것을 전부 싣는다. 없으면 null.
		public FieldDeathDto[] PeekDeaths()
		{
			return (_deaths.Count > 0) ? _deaths.ToArray() : null;
		}

		// 서버 응답 — serverNextDeathIndex 미만은 반영(또는 처치와 함께 폐기)됐으므로 지운다.
		public void OnDeathsSettled(int serverNextDeathIndex)
		{
			int removeCount = 0;
			while (removeCount < _deaths.Count && _deaths[removeCount].deathIndex < serverNextDeathIndex)
			{
				removeCount++;
			}

			if (removeCount > 0)
			{
				_deaths.RemoveRange(0, removeCount);
			}
		}

		// 통신 실패 — 아무것도 반영되지 않았으므로 다음 기회에 같은 배치를 다시 보낸다.
		public void OnSendFailed()
		{
			_urgentRetryAt = Time.realtimeSinceStartup + UrgentRetrySeconds;
			clearSending();
		}

		// ── 내부 ──────────────────────────────────────────────────────

		private FieldKillBatchDto pack(int count)
		{
			List<FieldKillDto> batch = new List<FieldKillDto>(count);
			for (int i = 0; i < count; i++)
			{
				batch.Add(_kills[i].dto);
			}

			return FieldKillBatch.Pack(batch);
		}

		// 앞에서부터 드랍이 모두 정리된 처치 수. 정리 신호가 너무 오래 오지 않은 처치는 여기서 미획득으로 확정한다.
		private int countResolved()
		{
			float now = Time.realtimeSinceStartup;
			int count = 0;
			for (int i = 0; i < _kills.Count; i++)
			{
				KillRecord record = _kills[i];
				if (now - record.createdAt >= ForceResolveSeconds)
				{
					record.resolvedMask = fullMask(record.rewardCount);
				}

				if (record.resolvedMask != fullMask(record.rewardCount))
				{
					break;
				}

				count++;
			}

			return count;
		}

		private KillRecord find(int killIndex)
		{
			if (_kills.Count == 0)
			{
				return null;
			}

			int offset = killIndex - _kills[0].dto.killIndex;
			if (offset < 0 || offset >= _kills.Count)
			{
				return null;
			}

			return _kills[offset];
		}

		private void clearSending()
		{
			for (int i = 0; i < _kills.Count; i++)
			{
				_kills[i].sending = false;
			}
		}

		private static long fullMask(int rewardCount)
		{
			if (rewardCount <= 0)
			{
				return 0;
			}

			if (rewardCount >= MaxTrackedRewards)
			{
				return -1L;
			}

			return (1L << rewardCount) - 1;
		}
	}
}
