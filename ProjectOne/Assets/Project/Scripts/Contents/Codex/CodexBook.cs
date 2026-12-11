using System;
using System.Collections.Generic;
using UnityEngine;
using ProjectOne.Event;
using ProjectOne.Network;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.Unit;
using ProjectOne.UserData;

namespace ProjectOne.CodexBooks
{
	// 도감 도메인 모델 — 몬스터 처치 수 · 수령 기록 (도감 설계). 서버(USER_CODEX)가 권위값을 가진다.
	// 장비 등록 집합은 인벤토리(InventoryDto.codexEquipments)에 있다. 완성 보너스 스탯은 CodexAspect 가 히어로에 건다.
	//
	// 처치 수는 표시용으로 여기서 먼저 센다 — 서버도 같은 처치를 정산(FieldSettle · WorldBossSettle) 때 센다.
	// 수령은 서버 응답으로만 바뀐다.
	// 수령 결과 — Pending 은 서버에 아직 정산되지 않은 기록뿐이라 받을 것이 없었던 경우다.
	public enum CodexClaimResult
	{
		Success,
		Pending,
		Failed
	}

	public sealed class CodexBook
	{
		public const string AspectSource = "Codex";

		// 서버가 받을 것이 없다고 답한 경우(CodexClaim 의 오류 문구).
		// 주운 장비 · 처치가 아직 정산(FieldSettle) 전이면 화면에는 받을 것이 보여도 서버에는 없다.
		private const string NothingToClaimError = "nothing to claim";

		private CodexDto _dto;

		// 수령 응답 대기 중 — 중복 요청을 막는다.
		private bool _claiming;

		// 수령 결과를 받을 곳(화면). 한 번에 하나다.
		private Action<CodexClaimResult, List<GrantedReward>> _claimCallback;
		private readonly List<GrantedReward> _granted = new List<GrantedReward>();

		public CodexBook(CodexDto dto)
		{
			_dto = (dto != null) ? dto : new CodexDto();
			ensureLists(_dto);
		}

		public bool IsClaiming
		{
			get { return _claiming; }
		}

		// ── 조회 ──────────────────────────────────────────────────────

		public int GetKillCount(int monsterId)
		{
			return CodexRules.GetKillCount(_dto, monsterId);
		}

		public bool IsMonsterRegistered(int monsterId)
		{
			return GetKillCount(monsterId) > 0;
		}

		public bool IsEquipmentRegistered(int itemId)
		{
			return Account.Instance.Inventory.IsCodexEquipment(itemId);
		}

		// 받은 처치 단계(0 ~ MaxStep).
		public int GetClaimedStep(int monsterId)
		{
			CodexKillDto kill = CodexRules.FindKill(_dto, monsterId);
			return (kill != null) ? kill.claimedStep : 0;
		}

		public bool IsCompletionClaimed(int completionId)
		{
			return _dto.completions.Contains(completionId);
		}

		public bool IsWorldComplete(int worldId)
		{
			return CodexRules.IsWorldComplete(_dto, worldId);
		}

		public bool IsTierComplete(int tier)
		{
			return CodexRules.IsTierComplete(Account.Instance.Inventory.CodexEquipments, tier);
		}

		// 받을 것이 하나라도 있는가 — 메뉴 알림 점 · [모두 받기] 버튼.
		public bool HasClaimable
		{
			get { return CodexRules.HasClaimable(_dto, Account.Instance.Inventory.CodexEquipments); }
		}

		// 칸 하나에 받을 것이 있는가 — 등록 보상 또는 도달한 처치 단계.
		public bool IsMonsterClaimable(int monsterId)
		{
			CodexKillDto kill = CodexRules.FindKill(_dto, monsterId);
			if (kill == null || kill.count <= 0)
			{
				return false;
			}

			return kill.registerClaimed == false || CodexRules.GetReachedStep(monsterId, kill.count) > kill.claimedStep;
		}

		public bool IsEquipmentClaimable(int itemId)
		{
			return IsEquipmentRegistered(itemId) == true && _dto.claimedEquipments.Contains(itemId) == false;
		}

		public CodexDto Dto
		{
			get { return _dto; }
		}

		// ── 기록 ──────────────────────────────────────────────────────

		// 처치 1마리 — 표시용. 서버 정산 대상 처치만 부른다.
		public void CountKill(int monsterId)
		{
			if (CodexRules.AddKill(_dto, monsterId, 1) == true)
			{
				EventManager.Instance.Publish(new CodexChangedEvent());
			}
		}

		// ── 수령 ──────────────────────────────────────────────────────

		// [모두 받기]. 결과는 callback(결과, 지급 목록)으로 받는다. 이미 요청 중이면 false.
		public bool RequestClaim(Action<CodexClaimResult, List<GrantedReward>> callback)
		{
			if (_claiming == true)
			{
				return false;
			}

			_claiming = true;
			_claimCallback = callback;
			NetworkManager.Instance.RequestCodexClaim(onClaimResponse);
			return true;
		}

		private void onClaimResponse(bool success, CodexClaimResponse data, string error)
		{
			_claiming = false;
			Action<CodexClaimResult, List<GrantedReward>> callback = _claimCallback;
			_claimCallback = null;
			_granted.Clear();

			if (success == false || data == null || data.success == false)
			{
				bool pending = (error != null && error.Contains(NothingToClaimError) == true);
				if (pending == false)
				{
					Debug.LogWarning($"[CodexBook] 도감 수령 실패: {error}");
				}

				if (callback != null)
				{
					callback(pending ? CodexClaimResult.Pending : CodexClaimResult.Failed, _granted);
				}

				return;
			}

			applyServer(data.codex);

			RewardGranter.FromServer(data.rewards, data.equipments, _granted);
			RewardGranter.ApplyAll(_granted, false);

			if (data.completions != null && data.completions.Length > 0)
			{
				reapplyHero();
			}

			EventManager.Instance.Publish(new CodexChangedEvent());
			if (callback != null)
			{
				callback(CodexClaimResult.Success, _granted);
			}
		}

		// 서버 값으로 덮는다. 아직 정산되지 않은 처치가 있을 수 있어 처치 수는 큰 쪽을 남긴다.
		private void applyServer(CodexDto dto)
		{
			if (dto == null)
			{
				return;
			}

			ensureLists(dto);
			for (int i = 0; i < _dto.kills.Count; i++)
			{
				CodexKillDto local = _dto.kills[i];
				if (local == null)
				{
					continue;
				}

				CodexKillDto server = CodexRules.FindKill(dto, local.monsterId);
				if (server == null)
				{
					server = new CodexKillDto();
					server.monsterId = local.monsterId;
					dto.kills.Add(server);
				}

				server.count = Math.Max(server.count, local.count);
			}

			_dto = dto;
		}

		// 활성 Hero 의 도감 출처만 다시 적용한다.
		private static void reapplyHero()
		{
			if (UnitManager.HasInstance == false)
			{
				return;
			}

			IReadOnlyList<UnitBase> heroes = UnitManager.Instance.GetByType(UnitType.Hero);
			for (int i = 0; i < heroes.Count; i++)
			{
				Hero hero = heroes[i] as Hero;
				if (hero != null)
				{
					HeroAspectRegistry.Instance.Reapply(hero, AspectSource);
				}
			}
		}

		private static void ensureLists(CodexDto dto)
		{
			if (dto.kills == null)
			{
				dto.kills = new List<CodexKillDto>();
			}

			if (dto.claimedEquipments == null)
			{
				dto.claimedEquipments = new List<int>();
			}

			if (dto.completions == null)
			{
				dto.completions = new List<int>();
			}
		}
	}
}
