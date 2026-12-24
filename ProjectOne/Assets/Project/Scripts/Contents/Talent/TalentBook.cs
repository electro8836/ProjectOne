using System.Collections.Generic;
using EDT;
using ProjectOne.Dungeon;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Shared;
using ProjectOne.Unit;
using ProjectOne.UserData;

namespace ProjectOne.Talents
{
	// 특성 도메인 모델 — 특성마다 넣은 점수와 각인 계열 · 노드 (특성 설계). 서버(USER_TALENT)가 권위값을 가진다.
	//
	// 변경은 여기서 바로 반영하고, 화면 닫기 · 일시정지 · 종료 때 최종 상태를 한 번에 보낸다(NetworkManager.FlushTalentIfDirty).
	// 판정은 서버와 같은 TalentRules 로 한다.
	public sealed class TalentBook
	{
		public const string AspectSource = "Talent";

		private readonly TalentDto _data;

		// 저장 응답을 기다리는 상태. 없으면 null.
		private TalentDto _sending;

		private bool _dirty;

		public TalentBook(TalentDto dto)
		{
			_data = clone(dto);
		}

		// ── 조회 ──────────────────────────────────────────────────────

		// 지금 활성 상태. 읽기만 한다 — 변경은 아래 메서드로만 한다.
		public TalentDto Dto
		{
			get { return _data; }
		}

		public int RemainPoint
		{
			get { return TalentRules.GetRemainPoint(_data, Account.Instance.Character.Level); }
		}

		public int RemainEngravePoint
		{
			get { return TalentRules.GetRemainEngravePoint(_data, Account.Instance.Quests.ClearedQuestId); }
		}

		public EngraveLine Line
		{
			get { return (EngraveLine)_data.line; }
		}

		// 승급 시험 · 월드보스 · 제단이 진행되는 동안에는 보기만 된다 (설계 7장).
		public static bool IsLocked
		{
			get
			{
				if (DungeonDirector.HasInstance == true)
				{
					return true;
				}

				return FieldDirector.HasInstance == true && FieldDirector.Instance.InAltar == true;
			}
		}

		public TalentNodeState GetState(int nodeId)
		{
			return TalentRules.GetState(_data, nodeId, Account.Instance.Quests.ClearedQuestId);
		}

		// ── 변경 ──────────────────────────────────────────────────────

		// 특성에 1점을 넣는다.
		public bool TryAddPoint(int traitId)
		{
			Table_TalentTrait.Row row = Table_TalentTrait.Get(traitId);
			if (IsLocked == true || row == null || RemainPoint <= 0 || TalentRules.GetTraitPoint(_data, traitId) >= row.MaxPoint)
			{
				return false;
			}

			addPoint(traitId);
			onChanged();
			return true;
		}

		// 각인 노드를 켠다.
		public bool TryActivate(int nodeId)
		{
			if (IsLocked == true || GetState(nodeId) != TalentNodeState.Available)
			{
				return false;
			}

			_data.engraveNodes.Add(nodeId);
			onChanged();
			return true;
		}

		// 계열을 고르면 시작 노드가 찍힌 상태로 시작한다 (설계 4.1). 다른 계열로 바꾸려면 먼저 초기화한다.
		public bool TrySelectLine(EngraveLine line)
		{
			int startNode = TalentRules.GetLineStartNode(line);
			if (IsLocked == true || startNode == 0 || Line != EngraveLine.None || Account.Instance.Quests.IsUnlocked(UnlockContent.Engrave) == false)
			{
				return false;
			}

			_data.line = (int)line;
			_data.engraveNodes.Add(startNode);
			onChanged();
			return true;
		}

		public bool TryResetTraits()
		{
			if (IsLocked == true || _data.traits.Count == 0)
			{
				return false;
			}

			_data.traits.Clear();
			onChanged();
			return true;
		}

		// 계열 선택 전으로 돌아간다.
		public bool TryResetEngrave()
		{
			if (IsLocked == true || Line == EngraveLine.None)
			{
				return false;
			}

			_data.line = (int)EngraveLine.None;
			_data.engraveNodes.Clear();
			onChanged();
			return true;
		}

		// ── 서버 저장 ─────────────────────────────────────────────────

		public bool IsDirty
		{
			get { return _dirty; }
		}

		// 보낼 최종 상태를 꺼내고 표시를 지운다. 전송 중에 또 바뀌면 다시 표시되어 다음 저장에 실린다.
		public TalentDto TakeDirty()
		{
			_dirty = false;
			_sending = clone(_data);
			return _sending;
		}

		// 저장 응답. 실패하면 다시 표시해 다음 트리거에 재전송한다.
		public void OnSaved(bool success)
		{
			// 응답을 기다리는 사이 재로그인으로 새로 만들어졌다 — 서버 값으로 채워진 상태라 할 일이 없다.
			if (_sending == null)
			{
				return;
			}

			if (success == false)
			{
				_dirty = true;
			}

			_sending = null;
		}

		// ── 내부 ──────────────────────────────────────────────────────

		private void addPoint(int traitId)
		{
			for (int i = 0; i < _data.traits.Count; i++)
			{
				if (_data.traits[i].id == traitId)
				{
					_data.traits[i].point++;
					return;
				}
			}

			TraitPointDto entry = new TraitPointDto();
			entry.id = traitId;
			entry.point = 1;
			_data.traits.Add(entry);
		}

		private void onChanged()
		{
			_dirty = true;
			reapplyHero();
			EventManager.Instance.Publish(new TalentChangedEvent());
		}

		private static void reapplyHero()
		{
			if (UnitManager.HasInstance == false)
			{
				return;
			}

			IReadOnlyList<UnitBase> heroes = UnitManager.Instance.GetByType(UnitType.Hero);
			for (int i = 0; i < heroes.Count; i++)
			{
				HeroAspectRegistry.Instance.Reapply(heroes[i] as Hero, AspectSource);
			}
		}

		private static TalentDto clone(TalentDto dto)
		{
			TalentDto copy = new TalentDto();
			if (dto == null)
			{
				return copy;
			}

			copy.line = dto.line;
			int count = (dto.traits != null) ? dto.traits.Count : 0;
			for (int i = 0; i < count; i++)
			{
				TraitPointDto entry = new TraitPointDto();
				entry.id = dto.traits[i].id;
				entry.point = dto.traits[i].point;
				copy.traits.Add(entry);
			}

			if (dto.engraveNodes != null)
			{
				copy.engraveNodes.AddRange(dto.engraveNodes);
			}

			return copy;
		}
	}
}
