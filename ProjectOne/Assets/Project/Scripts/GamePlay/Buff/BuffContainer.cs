using System.Collections.Generic;
using EDT;
using ProjectOne.Skill;
using ProjectOne.Unit;

namespace ProjectOne.Buff
{
	// 유닛에 걸린 버프/디버프 관리 (POCO)
	// - 재적용 처리는 Table_Buff.StackPolicy 가 결정한다 (설계 2.12)
	// - UnitBase.ManualTick 에서 Tick(dt) 위임 호출
	//
	// Independent 정책은 같은 ID의 인스턴스가 여러 개 공존하므로 ID 키 딕셔너리로 표현할 수 없다.
	// 그래서 리스트를 1차 저장소로 두고, 딕셔너리는 "대표 인스턴스" 조회용 인덱스로만 쓴다.
	public sealed class BuffContainer
	{
		readonly UnitBase _owner;
		readonly List<BuffRuntime> _ordered = new List<BuffRuntime>(8);
		readonly Dictionary<EDT.Buff, BuffRuntime> _firstById = new Dictionary<EDT.Buff, BuffRuntime>();
		readonly List<EDT.Buff> _activeView = new List<EDT.Buff>(8);
		readonly List<EDT.Buff> _debuffView = new List<EDT.Buff>(8);
		readonly List<BuffRuntime> _toRemove = new List<BuffRuntime>(4);

		public BuffContainer(UnitBase owner)
		{
			_owner = owner;
		}

		public UnitBase Owner
		{
			get { return _owner; }
		}

		// 버프가 컨테이너에서 빠진 직후 1회 발행한다.
		// 만료 · Remove · TryConsume 세 경로가 전부 removeAt 을 지나므로 새는 곳이 없다.
		public event System.Action<BuffRuntime> BuffRemoved;

		// 면역에 막히는 버프인가 (IgnoreImmune 은 호출자가 먼저 거른다).
		//   엘리트 · 보스(IsCrowdControlImmune) : 행동을 막는 버프(BlockFlags 보유)
		//   상태이상 면역(IsStatusImmune)       : 행동을 막는 버프 + 둔화(냉각). 표식 · 취약 · 출혈 같은 빌드 디버프는 통한다
		private bool isBlockedByImmunity(Table_Buff.Row row)
		{
			bool blocksAction = row.BlockFlags != null && row.BlockFlags.Length > 0;
			if (blocksAction == true && _owner.IsCrowdControlImmune == true)
			{
				return true;
			}

			if (_owner.IsStatusImmune == false)
			{
				return false;
			}

			return blocksAction == true || row.ID == EDT.Buff.BUFF_Rune_Frost;
		}

		// duration / stackMax 는 부여하는 SkillEffect 가 정한다 (설계 8.3).
		// valueScale 은 버프가 거는 StatChange 의 Value 에 곱해지는 배율이다 — 같은 버프를 세기만 달리 걸 때 쓴다.
		// tickScale 은 이 인스턴스의 지속 피해에 곱해지는 배율이다 — 다음 룬 2배처럼 건 발동의 피해 배율을 잇는다.
		public void Apply(EDT.Buff id, float duration, int stackMax, UnitBase source, EDT.Skill sourceSkill, float valueScale = 1f, float tickScale = 1f)
		{
			if (id == EDT.Buff.None)
			{
				return;
			}

			Table_Buff.Row row = Table_Buff.Get(id);
			if (row == null)
			{
				UnityEngine.Debug.LogError($"[BuffContainer] Table_Buff.Get({id}) == null");
				return;
			}

			// 상태이상 면역 — 엘리트/보스는 행동을 막는 버프(BlockFlags 보유)에 걸리지 않는다.
			// 받는 피해 증가처럼 스탯만 건드리는 디버프는 그대로 걸린다 — 디버프 빌드가 통해야 한다.
			// 반드시 걸려야 하는 것만 Buff.IgnoreImmune 로 예외 처리한다 (브레이크 강제 기절).
			if (row.IgnoreImmune == false && _owner != null && isBlockedByImmunity(row) == true)
			{
				return;
			}

			BuffRuntime existing;
			if (_firstById.TryGetValue(id, out existing) == false)
			{
				addNew(id, duration, source, sourceSkill, valueScale, tickScale);
				return;
			}

			switch (row.StackPolicy)
			{
				case BuffStackPolicy.Refresh:
					// 지속시간만 갱신 — 둔화·기절·스탯 버프. 지속 피해 배율은 마지막에 건 발동을 따른다.
					existing.Refresh(duration);
					existing.SetTickScale(tickScale);
					break;

				case BuffStackPolicy.Independent:
					// 스택마다 독립 인스턴스 — 화상·출혈
					if (stackMax > 0 && countOf(id) >= stackMax)
					{
						// 상한에 도달하면 가장 오래된 것을 갱신해 회전시킨다. 지속 피해 배율도 새로 건 발동을 따른다.
						existing.Refresh(duration);
						existing.SetTickScale(tickScale);
						break;
					}

					addNew(id, duration, source, sourceSkill, valueScale, tickScale);
					break;

				case BuffStackPolicy.IndependentShared:
					// 중첩은 독립 인스턴스로 쌓아 효과가 실제로 겹치게 하되, 수명은 하나로 묶는다 —
					// 새로 쌓일 때마다 이미 붙어 있던 것들의 지속시간까지 함께 초기화한다 (쌍검 공속).
					// 상한에 닿으면 인스턴스를 늘리지 않고 시간만 되돌린다.
					if (stackMax <= 0 || countOf(id) < stackMax)
					{
						addNew(id, duration, source, sourceSkill, valueScale, tickScale);
					}

					refreshAll(id, duration);
					break;

				case BuffStackPolicy.Extend:
					// 남은 시간에 가산 — 보호막
					existing.Extend(duration);
					existing.AddStack(stackMax);
					break;

				case BuffStackPolicy.Ignore:
					// 이미 있으면 무시 — 고유 각인
					break;

				default:
					UnityEngine.Debug.LogError($"[BuffContainer] StackPolicy 가 None 입니다 — Buff:{id}");
					existing.Refresh(duration);
					break;
			}
		}

		// 걸린 버프를 전부 걷는다 — 풀 재사용(OnSpawnReset)이 이전 생의 상태를 물고 오지 않게.
		// removeAt 을 그대로 지나므로 행동차단 해제 · StatModifier 회수 · BuffRemoved 통지가 모두 정상 수행된다.
		public void Clear()
		{
			for (int i = _ordered.Count - 1; i >= 0; i--)
			{
				removeAt(i);
			}
		}

		// 같은 ID 를 전부 제거한다.
		public void Remove(EDT.Buff id)
		{
			for (int i = _ordered.Count - 1; i >= 0; i--)
			{
				if (_ordered[i].Id == id)
				{
					removeAt(i);
				}
			}
		}

		public bool Has(EDT.Buff id)
		{
			return _firstById.ContainsKey(id);
		}

		public BuffRuntime GetRuntime(EDT.Buff id)
		{
			BuffRuntime rt;
			_firstById.TryGetValue(id, out rt);
			return rt;
		}

		// 같은 ID 인스턴스 중 가장 늦게 끝나는 것 — 표시용 남은 시간에 쓴다.
		//
		// 대표(_firstById)는 "가장 먼저 걸린 것" = 가장 빨리 끝나는 것이라, Independent 로 여러 개
		// 중첩되면 남은 시간이 가장 짧은 값으로 보이고 그것이 만료될 때 숫자가 위로 튄다.
		// 대표 선정 규칙 자체는 건드리지 않는다 — Apply 의 상한 회전과 Extend 가산이 그 의미에 기댄다.
		public BuffRuntime GetLongestRuntime(EDT.Buff id)
		{
			BuffRuntime best = null;
			for (int i = 0; i < _ordered.Count; i++)
			{
				BuffRuntime rt = _ordered[i];
				if (rt.Id != id)
				{
					continue;
				}

				// 무한 지속은 RemainingDuration 이 0 으로 고정되므로 크기 비교에 넣으면 꼴찌가 된다.
				if (rt.IsInfinite == true)
				{
					return rt;
				}

				if (best == null || rt.RemainingDuration > best.RemainingDuration)
				{
					best = rt;
				}
			}

			return best;
		}

		// 현재 중첩 수 — Independent 는 인스턴스 개수, 나머지는 대표 인스턴스의 Stack.
		public int GetStack(EDT.Buff id)
		{
			BuffRuntime rt;
			if (_firstById.TryGetValue(id, out rt) == false)
			{
				return 0;
			}

			int instances = countOf(id);
			return instances > 1 ? instances : rt.Stack;
		}

		// 스택 차감 — 부족하면 false. BuffConsume 효과의 게이트다 (설계 5.9).
		public bool TryConsume(EDT.Buff id, int count)
		{
			if (count <= 0)
			{
				return false;
			}

			if (GetStack(id) < count)
			{
				return false;
			}

			int remaining = count;

			// 독립 인스턴스부터 오래된 순으로 제거한다.
			for (int i = 0; i < _ordered.Count && remaining > 0; )
			{
				if (_ordered[i].Id != id)
				{
					i++;
					continue;
				}

				if (_ordered[i].Stack > 1)
				{
					_ordered[i].ConsumeStack(1);
					remaining--;
					continue;
				}

				removeAt(i);
				remaining--;
			}

			return remaining == 0;
		}

		public IReadOnlyList<EDT.Buff> GetActive()
		{
			_activeView.Clear();
			for (int i = 0; i < _ordered.Count; i++)
			{
				_activeView.Add(_ordered[i].Id);
			}

			return _activeView;
		}

		// DEBUFF 모션을 내는 버프가 하나라도 걸려 있는가.
		//
		// 활성 버프는 보통 한 자릿수라 순회로 충분하다 — 스택 정책마다 캐시 무효화 시점이
		// 달라 카운터를 따로 들면 어긋나기 쉽다(먼저 끝난 스턴이 남은 스턴의 연출을 꺼버린다).
		public bool HasDebuffMotion
		{
			get
			{
				for (int i = 0; i < _ordered.Count; i++)
				{
					if (_ordered[i].PlaysDebuffMotion == true)
					{
						return true;
					}
				}

				return false;
			}
		}

		public IReadOnlyList<EDT.Buff> GetDebuffs()
		{
			_debuffView.Clear();
			for (int i = 0; i < _ordered.Count; i++)
			{
				if (_ordered[i].IsDebuff == true)
				{
					_debuffView.Add(_ordered[i].Id);
				}
			}

			return _debuffView;
		}

		public void Tick(float dt)
		{
			_toRemove.Clear();
			for (int i = 0; i < _ordered.Count; i++)
			{
				BuffRuntime rt = _ordered[i];
				rt.Tick(dt);
				if (rt.IsExpired == true)
				{
					_toRemove.Add(rt);
				}
			}

			for (int i = 0; i < _toRemove.Count; i++)
			{
				int index = _ordered.IndexOf(_toRemove[i]);
				if (index >= 0)
				{
					removeAt(index);
				}
			}

			_toRemove.Clear();
		}

		// ── 내부 ──────────────────────────────────────────────────────

		void addNew(EDT.Buff id, float duration, UnitBase source, EDT.Skill sourceSkill, float valueScale, float tickScale)
		{
			BuffRuntime rt = new BuffRuntime(id, _owner, source, duration, sourceSkill, valueScale, tickScale);
			_ordered.Add(rt);
			if (_firstById.ContainsKey(id) == false)
			{
				_firstById[id] = rt;
			}
		}

		void removeAt(int index)
		{
			BuffRuntime rt = _ordered[index];
			rt.Dispose();
			_ordered.RemoveAt(index);

			// 대표 인스턴스가 사라졌으면 남은 것 중 하나로 갈아끼운다.
			BuffRuntime first;
			if (_firstById.TryGetValue(rt.Id, out first) == true && first == rt)
			{
				_firstById.Remove(rt.Id);
				for (int i = 0; i < _ordered.Count; i++)
				{
					if (_ordered[i].Id == rt.Id)
					{
						_firstById[rt.Id] = _ordered[i];
						break;
					}
				}
			}

			// 인덱스 정리가 끝난 뒤에 알린다 — 구독자가 컨테이너를 다시 조회해도 일관된 상태를 본다.
			if (BuffRemoved != null)
			{
				BuffRemoved(rt);
			}
		}

		// 같은 ID 인스턴스 전부의 지속시간을 되돌린다 (IndependentShared 의 수명 공유).
		void refreshAll(EDT.Buff id, float duration)
		{
			for (int i = 0; i < _ordered.Count; i++)
			{
				if (_ordered[i].Id == id)
				{
					_ordered[i].Refresh(duration);
				}
			}
		}

		int countOf(EDT.Buff id)
		{
			int n = 0;
			for (int i = 0; i < _ordered.Count; i++)
			{
				if (_ordered[i].Id == id)
				{
					n++;
				}
			}

			return n;
		}
	}
}
