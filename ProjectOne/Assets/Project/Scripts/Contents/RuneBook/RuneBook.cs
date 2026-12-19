using EDT;
using UnityEngine;
using ProjectOne.Currency;
using ProjectOne.Dungeon;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Shared;

namespace ProjectOne.RuneBooks
{
	// 룬 보유·슬롯 도메인 (스킬성장 설계 4~7장).
	//
	// 보유 항목은 저장 DTO(OwnedRuneDto) 그대로 들고 있다 — 판정·변경 규칙을 서버와 같은 RuneRules 로 돌리기 위해서다.
	// 슬롯(최대 6칸, 용병 계급이 5·6번째를 연다)은 무기와 무관하게 계정에 하나다.
	public sealed class RuneBook
	{
		private readonly RuneDto _data = new RuneDto();
		private readonly int[] _slots = new int[RuneRules.SlotCount];

		// 서버에 아직 저장하지 않은 슬롯 변경 — 화면 닫기·일시정지·종료 때 묶어서 보낸다(SaveRuneSlots).
		private bool _slotDirty;

		public RuneBook(RuneDto dto)
		{
			buildFromDto(dto);
		}

		// ── 조회 ──────────────────────────────────────────────────────

		public int OwnedCount
		{
			get { return _data.owned.Count; }
		}

		public bool IsOwned(int id)
		{
			return Find(id) != null;
		}

		// 보유 항목을 읽기만 한다. 없으면 null.
		public OwnedRuneDto Find(int id)
		{
			return RuneRules.Find(_data, id);
		}

		// 태생 등급 — 테이블이 정하고 바뀌지 않는다. 잠긴 칸도 등급색은 보여야 한다.
		public ItemGradeType GetGrade(int id)
		{
			Table_Rune.Row row = RuneRules.Get(id);
			return row != null ? row.Grade : ItemGradeType.None;
		}

		// 성급. 미보유는 0.
		public int GetStar(int id)
		{
			OwnedRuneDto owned = Find(id);
			return owned != null ? owned.star : 0;
		}

		public int GetLevel(int id)
		{
			OwnedRuneDto owned = Find(id);
			return owned != null ? owned.level : 0;
		}

		public int GetSlot(int index)
		{
			if (index < 0 || index >= _slots.Length)
			{
				return 0;
			}

			return _slots[index];
		}

		// 룬이 끼워진 칸. 없으면 -1.
		public int IndexOfSlot(int id)
		{
			if (id == 0)
			{
				return -1;
			}

			for (int i = 0; i < _slots.Length; i++)
			{
				if (_slots[i] == id)
				{
					return i;
				}
			}

			return -1;
		}

		// ── 슬롯 ──────────────────────────────────────────────────────

		// 던전·수호자 조우 안에서는 슬롯을 바꿀 수 없다 — 입장 시점의 구성으로 끝까지 싸운다 (설계 7.2).
		public static bool IsSlotLocked
		{
			get
			{
				if (DungeonDirector.HasInstance == true)
				{
					return true;
				}

				return FieldDirector.HasInstance == true && FieldDirector.Instance.InEncounter == true;
			}
		}

		// 지금 계급이 연 칸 수 (설계 7.4)
		public static int UnlockedSlotCount
		{
			get { return RuneRules.GetUnlockedSlotCount(ProjectOne.UserData.Account.Instance.Mercenary.Rank); }
		}

		// 슬롯 조작이 막힌 이유 — 판정의 유일한 출처다. TrySetSlot 과 UI 가 모두 이 함수만 본다.
		public RuneSlotBlock GetSlotBlock(int index, int id)
		{
			if (index < 0 || index >= _slots.Length)
			{
				return RuneSlotBlock.InvalidSlot;
			}

			if (index >= UnlockedSlotCount)
			{
				return RuneSlotBlock.NotUnlocked;
			}

			if (IsSlotLocked == true)
			{
				return RuneSlotBlock.Locked;
			}

			if (id != 0 && IsOwned(id) == false)
			{
				return RuneSlotBlock.NotOwned;
			}

			return RuneSlotBlock.None;
		}

		// 칸에 룬을 넣는다(0 이면 비운다). 다른 칸에 있던 룬이면 두 칸을 맞바꾼다.
		public bool TrySetSlot(int index, int id)
		{
			if (GetSlotBlock(index, id) != RuneSlotBlock.None || _slots[index] == id)
			{
				return false;
			}

			int existing = IndexOfSlot(id);
			if (existing >= 0)
			{
				_slots[existing] = _slots[index];
			}

			_slots[index] = id;
			_slotDirty = true;
			notifyChanged(id, true);
			return true;
		}

		// 앞쪽 빈 칸에 넣는다. 넣은 칸 번호, 빈 칸이 없거나 막혔으면 -1.
		public int TryEquipToEmpty(int id)
		{
			if (IndexOfSlot(id) >= 0)
			{
				return IndexOfSlot(id);
			}

			int unlocked = UnlockedSlotCount;
			for (int i = 0; i < unlocked; i++)
			{
				if (_slots[i] == 0)
				{
					return TrySetSlot(i, id) == true ? i : -1;
				}
			}

			return -1;
		}

		public bool Unequip(int id)
		{
			int index = IndexOfSlot(id);
			return index >= 0 && TrySetSlot(index, 0) == true;
		}

		// ── 지급 ──────────────────────────────────────────────────────

		// 처음 얻으면 해금, 이미 있으면 수량 (설계 4.3). 새로 해금했으면 빈 칸에 자동으로 넣는다 (설계 4.5).
		public void Grant(int id, int amount)
		{
			if (RuneRules.Get(id) == null || amount <= 0)
			{
				return;
			}

			bool unlocked = RuneRules.ApplyGrant(_data, id, amount);
			if (unlocked == true && IsSlotLocked == false && hasEmptySlot() == true)
			{
				TryEquipToEmpty(id);
				return;
			}

			notifyChanged(id, IndexOfSlot(id) >= 0);
		}

		// ── 강화 ──────────────────────────────────────────────────────

		// 강화가 막힌 이유. 버튼 잠금도 RuneLevelUpBatcher.TryLevelUp 도 이것만 본다.
		public RuneLevelUpBlock GetLevelUpBlock(int id)
		{
			return RuneRules.GetLevelUpBlock(Find(id), CurrencyManager.Instance.GetAmount(RuneRules.LevelUpCurrency));
		}

		// 강화 실행은 서버 권위다 — RuneLevelUpBatcher 가 즉시 적용하고 묶어 보낸다(적용·되돌림 모두 이 경로).
		internal void SetLevel(int id, int level)
		{
			OwnedRuneDto owned = Find(id);
			if (owned == null)
			{
				return;
			}

			owned.level = level;
			notifyChanged(id, IndexOfSlot(id) >= 0);
		}

		// ── 성급 승급 ─────────────────────────────────────────────────

		public RunePromoteBlock GetPromoteBlock(int id)
		{
			return RuneRules.GetPromoteBlock(Find(id), CurrencyManager.Instance.GetAmount(RuneRules.PromoteCurrency));
		}

		// 강화·승급 응답 — 차감량을 빼고 룬을 서버 최종 상태로 덮는다.
		public void ApplyGrowthResponse(RuneGrowthResponse response, bool spendCurrency)
		{
			if (spendCurrency == true)
			{
				spend(response.spent);
			}

			if (response.rune == null)
			{
				return;
			}

			OwnedRuneDto owned = Find(response.rune.runeId);
			if (owned == null)
			{
				Debug.LogWarning($"[RuneBook] 응답 룬을 찾을 수 없습니다 — rune:{response.rune.runeId}");
				return;
			}

			owned.star = response.rune.star;
			owned.level = response.rune.level;
			owned.count = response.rune.count;
			notifyChanged(owned.runeId, IndexOfSlot(owned.runeId) >= 0);
		}

		// 소환 응답 — 차감량을 빼고, 나온 룬을 서버와 같은 규칙(RuneRules.ApplyGrant)으로 하나씩 더한다.
		// 서버 상태로 덮지 않는다 — 아직 보내지 않은 강화 묶음 · 정산 전 필드 지급이 옛 값으로 되돌아가지 않게.
		// 새로 해금한 룬은 빈 칸에 넣는다 (설계 4.5).
		public void ApplySummonResponse(RuneSummonResponse response)
		{
			spend(response.spent);
			if (response.runeIds == null)
			{
				return;
			}

			for (int i = 0; i < response.runeIds.Length; i++)
			{
				int id = response.runeIds[i];
				if (RuneRules.Get(id) == null)
				{
					continue;
				}

				bool unlocked = RuneRules.ApplyGrant(_data, id, 1);
				if (unlocked == true && IsSlotLocked == false && hasEmptySlot() == true)
				{
					TryEquipToEmpty(id);
				}
			}

			EventManager.Instance.Publish(new RuneBookChangeEvent(0));
		}

		// ── 서버 저장 ─────────────────────────────────────────────────

		public bool IsSlotDirty
		{
			get { return _slotDirty; }
		}

		// 슬롯 현재 상태를 꺼내고 표시를 지운다. 전송 중에 또 바뀌면 다시 표시되어 다음 저장에 실린다.
		public int[] TakeDirtySlots()
		{
			_slotDirty = false;
			return (int[])_slots.Clone();
		}

		// 저장 실패 — 다시 표시해 다음 트리거에 재전송한다.
		public void RestoreDirtySlots()
		{
			_slotDirty = true;
		}

		// ── 직렬화 ────────────────────────────────────────────────────

		public RuneDto ToDto()
		{
			RuneDto dto = new RuneDto();
			for (int i = 0; i < _data.owned.Count; i++)
			{
				OwnedRuneDto src = _data.owned[i];
				OwnedRuneDto copy = new OwnedRuneDto();
				copy.runeId = src.runeId;
				copy.star = src.star;
				copy.level = src.level;
				copy.count = src.count;
				dto.owned.Add(copy);
			}

			for (int i = 0; i < _slots.Length; i++)
			{
				dto.slots.Add(_slots[i]);
			}

			return dto;
		}

		// ── 내부 ──────────────────────────────────────────────────────

		private bool hasEmptySlot()
		{
			int unlocked = UnlockedSlotCount;
			for (int i = 0; i < unlocked; i++)
			{
				if (_slots[i] == 0)
				{
					return true;
				}
			}

			return false;
		}

		private void spend(CurrencyAmountDto[] spentList)
		{
			if (spentList == null)
			{
				return;
			}

			for (int i = 0; i < spentList.Length; i++)
			{
				CurrencyAmountDto spent = spentList[i];
				if (CurrencyManager.Instance.TrySpend((EDT.Currency)spent.currencyId, spent.amount) == false)
				{
					Debug.LogWarning($"[RuneBook] 서버 차감분이 로컬 보유량보다 큽니다 — currency:{spent.currencyId} amount:{spent.amount}");
				}
			}
		}

		// 장착 중인 룬이 바뀌면 히어로의 스킬 등록을 다시 굽는다 — 강화도·성급이 리졸브 값을 바꾼다 (설계 8.5).
		private void notifyChanged(int id, bool affectsHero)
		{
			if (affectsHero == true)
			{
				UserData.Account.Instance.Loadout.ReapplyHero();
			}

			EventManager.Instance.Publish(new RuneBookChangeEvent(id));
		}

		private void buildFromDto(RuneDto dto)
		{
			for (int i = 0; i < _slots.Length; i++)
			{
				_slots[i] = 0;
			}

			if (dto == null)
			{
				return;
			}

			if (dto.owned != null)
			{
				for (int i = 0; i < dto.owned.Count; i++)
				{
					OwnedRuneDto src = dto.owned[i];

					// 테이블에 없는 룬·중복 항목은 버린다 — 테이블이 줄어든 뒤의 옛 저장 데이터 방어.
					if (src == null || RuneRules.Get(src.runeId) == null || Find(src.runeId) != null)
					{
						continue;
					}

					OwnedRuneDto copy = new OwnedRuneDto();
					copy.runeId = src.runeId;
					copy.star = (src.star >= 1 && src.star <= RuneRules.MaxStar) ? src.star : 1;
					copy.level = src.level > 0 ? src.level : 1;
					copy.count = src.count > 0 ? src.count : 0;
					_data.owned.Add(copy);
				}
			}

			if (dto.slots != null)
			{
				int count = dto.slots.Count < _slots.Length ? dto.slots.Count : _slots.Length;
				for (int i = 0; i < count; i++)
				{
					int id = dto.slots[i];

					// 보유하지 않은 것·중복은 비운다(데이터 불일치 방어) — 비웠으면 정리된 상태를 저장한다.
					if (id == 0)
					{
						continue;
					}

					if (IsOwned(id) == false || IndexOfSlot(id) >= 0)
					{
						_slotDirty = true;
						continue;
					}

					_slots[i] = id;
				}
			}
		}
	}
}
