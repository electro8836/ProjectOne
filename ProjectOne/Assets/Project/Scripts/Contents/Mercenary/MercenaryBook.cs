using System;
using System.Collections.Generic;
using EDT;
using ProjectOne.Event;
using ProjectOne.Shared;

namespace ProjectOne.Mercenaries
{
	// 용병단 도메인 모델 — 계급 · 공적과 의뢰 게시판 (계급 설계 2·4장). 서버(USER_MERCENARY)가 권위값을 가진다.
	// 계급 스탯은 MercenaryAspect 가 히어로에 건다.
	//
	// 의뢰 진행도는 여기서 표시용으로 같이 센다 — 서버도 같은 처치·제단을 정산 때 ContractRules 로 센다.
	// 뽑기 · 수락 · 포기 · 보고 · 교체 · 수배 처치는 서버 응답(ApplyServer)으로만 바뀐다.
	public sealed class MercenaryBook
	{
		private MercenaryDto _dto;

		public MercenaryBook(MercenaryDto dto)
		{
			_dto = (dto != null) ? dto : new MercenaryDto();
			if (_dto.contracts == null)
			{
				_dto.contracts = new List<ContractSlotDto>();
			}
		}

		// 현재 계급 — MercenaryRank.ID (1 = F).
		public int Rank
		{
			get { return MercenaryRules.GetRank(_dto); }
		}

		// 현재 계급 행. 테이블이 비었으면 null.
		public Table_MercenaryRank.Row Row
		{
			get { return Table_MercenaryRank.Get(Rank); }
		}

		// 다음 계급 행. 마지막 계급이면 null.
		public Table_MercenaryRank.Row NextRow
		{
			get { return Table_MercenaryRank.Get(Rank + 1); }
		}

		// 누적 공적 — 승급 시험 도전 조건 (계급 설계 4.7).
		public int Merit
		{
			get { return _dto.merit; }
		}

		// 지금 계급 시험의 필요 누적 공적. 마지막 계급이면 0.
		public int RequiredMerit
		{
			get { return MercenaryRules.GetRequiredMerit(Rank); }
		}

		public bool HasEnoughMerit
		{
			get { return MercenaryRules.HasEnoughMerit(_dto); }
		}

		// ── 의뢰 ──────────────────────────────────────────────────────

		public IReadOnlyList<ContractSlotDto> Contracts
		{
			get { return _dto.contracts; }
		}

		public int AcceptedCount
		{
			get { return ContractRules.GetAcceptedCount(_dto); }
		}

		public int AcceptLimit
		{
			get { return ContractRules.GetAcceptLimit(_dto); }
		}

		public bool CanAccept(int slot)
		{
			return ContractRules.CanAccept(_dto, slot);
		}

		// 보고할 수 있는 의뢰가 하나라도 있는가 — 모험 탭·[용병] 토글 알림 점.
		public bool HasReportable
		{
			get
			{
				for (int i = 0; i < _dto.contracts.Count; i++)
				{
					if (ContractRules.IsComplete(_dto.contracts[i]) == true)
					{
						return true;
					}
				}

				return false;
			}
		}

		// 이 방에 걸린 받은 의뢰 칸 — 없으면 -1. 방 정보 팝업 · 격자 표시 · 수배 출현이 쓴다.
		public int FindAcceptedSlot(int roomId)
		{
			for (int i = 0; i < _dto.contracts.Count; i++)
			{
				ContractSlotDto slot = _dto.contracts[i];
				if (slot != null && slot.accepted == true && slot.roomId == roomId && ContractRules.IsFilled(slot) == true)
				{
					return i;
				}
			}

			return -1;
		}

		public ContractSlotDto GetSlot(int slot)
		{
			return (slot >= 0 && slot < _dto.contracts.Count) ? _dto.contracts[slot] : null;
		}

		public int FreeSwapsLeft
		{
			get { return ContractRules.GetFreeSwapsLeft(_dto, today()); }
		}

		public int SwapCost
		{
			get { return ContractRules.GetSwapCost(_dto, today()); }
		}

		// 처치 1마리(서버 배치 정산 대상만) — 표시용. 걸린 방에서 나온 처치만 센다.
		public void CountKill(int roomId, int monsterId)
		{
			if (ContractRules.CountKill(_dto, roomId, monsterId) == true)
			{
				EventManager.Instance.Publish(new MercenaryChangedEvent());
			}
		}

		// 제단 판 성공 — 표시용.
		public void CountAltarClear(int roomId)
		{
			if (ContractRules.CountAltarClear(_dto, roomId) == true)
			{
				EventManager.Instance.Publish(new MercenaryChangedEvent());
			}
		}

		// 보고·교체 응답으로 받은 서버 값을 반영한다. changedSlot 은 이번에 새로 뽑힌 칸이다.
		// 다른 칸은 서버가 아직 정산하지 못한 처치(드랍 정리 대기)가 있을 수 있어 진행도를 큰 쪽으로 유지한다.
		public void ApplyServer(MercenaryDto dto, int changedSlot)
		{
			if (dto == null)
			{
				return;
			}

			if (dto.contracts == null)
			{
				dto.contracts = new List<ContractSlotDto>();
			}

			for (int i = 0; i < dto.contracts.Count && i < _dto.contracts.Count; i++)
			{
				ContractSlotDto before = _dto.contracts[i];
				ContractSlotDto after = dto.contracts[i];
				if (i == changedSlot || before == null || after == null || before.contractId != after.contractId
					|| before.roomId != after.roomId || before.accepted != after.accepted)
				{
					continue;
				}

				after.progress = Math.Max(after.progress, before.progress);
			}

			_dto = dto;
			EventManager.Instance.Publish(new MercenaryChangedEvent());
		}

		private static int today()
		{
			return ResetDay.FromUtc(DateTime.UtcNow);
		}
	}
}
