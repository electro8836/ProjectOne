using System.Collections.Generic;
using EDT;
using UnityEngine;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Items;
using ProjectOne.Network;
using ProjectOne.Ranking;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.UserData;

namespace ProjectOne.Quests
{
	// 퀘스트 진행 도메인 모델 — Account 가 소유한다 (Inventory / Loadout / RuneBook 과 같은 층위).
	//
	// 핵심 규칙
	// - 진행 중 퀘스트는 항상 1개다. 메인/서브 구분이 없고 포기할 수 없다.
	// - ID 오름차순이 곧 진행 순서다. 이전 퀘스트를 클리어해야 다음 퀘스트가 열린다.
	//
	// 목표 판정은 counter 를 쌓는 카운터형(EquipCraft / WorldBossKill)만 상태를 갖고,
	// 나머지는 조건 충족형이라 매번 재평가한다 — 그래야 이미 조건을
	// 만족한 채로 퀘스트가 열려도 즉시 달성된다.
	public sealed class QuestBook
	{
		// 자동 완료가 실패한 뒤 다시 요청하기까지의 시간(초) — 실패가 이어질 때마다 두 배, 최대 32배.
		// 자동 완료는 장비를 줍거나 방 상태가 바뀔 때마다 시도하므로, 막지 않으면 거절될 요청이 계속 나간다.
		private const float AutoRetrySeconds = 30f;
		private const int MaxAutoRetryShift = 5;

		private int _completeFailCount;
		private float _autoRetryAt;

		private int _clearedQuestId;

		private readonly QuestProgress _current = new QuestProgress();

		// 지급 결과 버퍼 — 완료 응답은 메인 스레드 단일 경로라 재사용해도 안전하다.
		private static readonly List<GrantedReward> _granted = new List<GrantedReward>(8);

		// 완료 요청을 보낸 퀘스트 — 응답 전 재요청(자동 완료 재판정·연타)을 막는다. 0 = 없음.
		private int _pendingCompleteId;

		// 카운터가 서버에 미반영인지 — 앱 일시정지·종료 때 SaveQuestProgress 로 보낸다.
		private bool _counterDirty;

		public QuestBook(QuestDto dto)
		{
			LoadFrom(dto);
		}

		public int ClearedQuestId
		{
			get { return _clearedQuestId; }
		}

		public QuestProgress Current
		{
			get { return _current; }
		}

		public bool IsCounterDirty
		{
			get { return _counterDirty; }
		}

		// 전송 시점에 dirty 해제 — 실패하면 MarkCounterDirty 로 되살린다.
		public void MarkCounterSynced()
		{
			_counterDirty = false;
		}

		public void MarkCounterDirty()
		{
			_counterDirty = true;
		}

		// ── 조회 ──────────────────────────────────────────────────────

		// 진행 중 퀘스트의 굽힌 데이터. 진행 중이 아니거나 파싱 실패면 null.
		public QuestCatalog.BakedQuest GetCurrentBaked()
		{
			if (_current.IsActive == false)
			{
				return null;
			}

			QuestCatalog.BakedQuest baked = QuestCatalog.Get(_current.questId);
			if (baked == null || baked.isValid == false)
			{
				return null;
			}

			return baked;
		}

		// 진행 중 메인 퀘스트가 가리키는 방 — 화살표 · 지도가 강조한다 (월드진행 설계 8장). 방 목표가 아니면 0.
		public int GetTargetRoomId()
		{
			QuestCatalog.BakedQuest baked = GetCurrentBaked();
			if (baked == null)
			{
				return 0;
			}

			QuestTarget target = baked.target;
			if (target.type == QuestTargetType.RoomClear)
			{
				return target.roomId;
			}

			if (target.type == QuestTargetType.FloorBossKill)
			{
				Table_FieldRoom.Row final = FieldRoomRules.FindFinalRoom(target.fieldId);
				return (final != null) ? final.ID : 0;
			}

			return 0;
		}

		// ── 목표 판정 ─────────────────────────────────────────────────

		public bool IsObjectiveMet(int questId)
		{
			if (_current.IsActive == false || _current.questId != questId)
			{
				return false;
			}

			QuestCatalog.BakedQuest baked = GetCurrentBaked();
			if (baked == null)
			{
				return false;
			}

			return GetCurrentCount(baked) >= GetRequiredCount(baked);
		}

		// 진행도 분모 — 서버와 같은 규칙(QuestRules.GetRequiredCount).
		public static int GetRequiredCount(QuestCatalog.BakedQuest baked)
		{
			return QuestRules.GetRequiredCount(baked.target);
		}

		// 진행도 분자. 카운터형은 카운터, 나머지는 지금 상태를 재평가한다 — 목표를 넘겨도 분모에서 멈춘다.
		// 그래서 이미 조건을 채운 채로 퀘스트가 열리면 즉시 달성된다 (설계 6.4).
		public int GetCurrentCount(QuestCatalog.BakedQuest baked)
		{
			QuestTarget target = baked.target;
			int required = QuestRules.GetRequiredCount(target);

			if (QuestRules.IsCounterTarget(target.type) == true)
			{
				return Mathf.Min(_current.counter, required);
			}

			switch (target.type)
			{
				case QuestTargetType.RoomClear:
					return toCount(FieldProgress.GetState(target.roomId) == FieldRoomState.Cleared);

				case QuestTargetType.FloorBossKill:
				{
					Table_FieldRoom.Row final = FieldRoomRules.FindFinalRoom(target.fieldId);
					return toCount(final != null && FieldProgress.GetState(final.ID) == FieldRoomState.Cleared);
				}

				case QuestTargetType.ReachLevel:
					return Mathf.Min(Account.Instance.Character.Level, required);

				case QuestTargetType.ReachBattlePower:
					return Mathf.Min(MyPlayerProfile.BestBattlePower, required);

				case QuestTargetType.EquipWear:
				case QuestTargetType.EquipEnhance:
					return Mathf.Min(countEquipment(target), required);

				case QuestTargetType.RankUp:
					return toCount(Account.Instance.Mercenary.Rank >= target.rank);

				case QuestTargetType.ChallengeClear:
					return toCount(Account.Instance.Challenge.GetHighestStage(target.challengeId) >= target.stage);
			}

			return 0;
		}

		// EquipEnhance = 보유 장비 중 최고 강화 단계, EquipWear = 그 등급 이상 장비를 장착한 부위 수.
		private static int countEquipment(QuestTarget target)
		{
			IReadOnlyList<EquipmentInstance> equipments = Account.Instance.Inventory.GetAllEquipments();
			int value = 0;
			for (int i = 0; i < equipments.Count; i++)
			{
				EquipmentInstance equipment = equipments[i];
				if (target.type == QuestTargetType.EquipEnhance)
				{
					value = Mathf.Max(value, equipment.level);
				}
				else if (equipment.IsEquipped == true && equipment.grade >= target.grade)
				{
					value++;
				}
			}

			return value;
		}

		private static int toCount(bool met)
		{
			return met == true ? 1 : 0;
		}

		// 콘텐츠가 열렸는가 — 해금 기록은 따로 없고 클리어한 퀘스트 ID 로 판정한다 (설계 2.1).
		public bool IsUnlocked(UnlockContent content)
		{
			return QuestRules.IsUnlocked(content, _clearedQuestId);
		}

		// ── 진행도 갱신 ───────────────────────────────────────────────

		// 장비 제작 1회 — EquipCraft 카운터. 진행도가 바뀌었으면 true.
		public bool AddCraft()
		{
			QuestCatalog.BakedQuest baked = GetCurrentBaked();
			if (baked == null || baked.target.type != QuestTargetType.EquipCraft || _current.counter >= baked.target.count)
			{
				return false;
			}

			_current.counter++;
			_counterDirty = true;
			return true;
		}

		// 월드보스 처치 1회 — WorldBossKill 카운터. 목표 보스가 0 이면 아무 보스. 진행도가 바뀌었으면 true.
		public bool AddWorldBossKill(int bossId)
		{
			QuestCatalog.BakedQuest baked = GetCurrentBaked();
			if (baked == null || baked.target.type != QuestTargetType.WorldBossKill || _current.counter >= baked.target.count)
			{
				return false;
			}

			if (baked.target.worldBossId != 0 && baked.target.worldBossId != bossId)
			{
				return false;
			}

			_current.counter++;
			_counterDirty = true;
			return true;
		}

		// ── 완료 ──────────────────────────────────────────────────────

		// 완료는 서버 권위다 — 목표를 달성했으면 요청만 보내고, 보상 지급·체인 전진은 응답에서 한다.
		// 요청을 보냈으면 true. 자동 완료(TryAutoComplete)와 수령 버튼(QuestInfo)이 모두 이 경로를 탄다.
		public bool TryComplete(int questId)
		{
			if (_pendingCompleteId != 0 || NetworkManager.Instance.IsLoggedIn == false)
			{
				return false;
			}

			QuestCatalog.BakedQuest baked = GetCurrentBaked();
			if (baked == null || _current.questId != questId || IsObjectiveMet(questId) == false)
			{
				return false;
			}

			QuestCompleteRequest request = new QuestCompleteRequest();
			request.questId = questId;
			request.counter = _current.counter;

			_pendingCompleteId = questId;
			NetworkManager.Instance.RequestQuestComplete(request, onCompleted);
			return true;
		}

		// 자동 완료(QuestTracker) — 방금 실패했으면 기다렸다가 다시 요청한다. 수령 버튼은 기다리지 않는다.
		public void TryAutoComplete(int questId)
		{
			if (Time.realtimeSinceStartup < _autoRetryAt)
			{
				return;
			}

			TryComplete(questId);
		}

		// 퀘스트 보상은 고정값이다 — 서버가 굴려 지급한 결과를 그대로 반영한다.
		// 실패하면 그대로 둔다 — 수령 버튼을 다시 누르면 다시 요청한다.
		private void onCompleted(bool success, QuestCompleteResponse data, string error)
		{
			int questId = _pendingCompleteId;
			_pendingCompleteId = 0;

			if (success == false || data == null)
			{
				_autoRetryAt = Time.realtimeSinceStartup + AutoRetrySeconds * (1 << Mathf.Min(_completeFailCount, MaxAutoRetryShift));
				_completeFailCount++;
				Debug.LogWarning($"[QuestBook] 퀘스트 완료 실패 — Quest:{questId}: {error}");
				return;
			}

			_completeFailCount = 0;
			_autoRetryAt = 0f;

			_granted.Clear();
			RewardGranter.FromServer(data.rewards, data.equipments, _granted);
			RewardGranter.ApplyAll(_granted, false);

			// 체인은 여기서만 전진한다. NPC 등장 조건·콘텐츠 해금도 이 값을 본다.
			_clearedQuestId = questId;
			_current.Clear();
			_counterDirty = false;

			Table_Quest.Row row = Table_Quest.Get(questId);
			EventManager.Instance.Publish(new QuestChangeEvent(questId));

			if (row != null && row.UnlockContent != UnlockContent.None)
			{
				EventManager.Instance.Publish(new ContentUnlockedEvent(row.UnlockContent));
			}

			// 다음 퀘스트를 바로 연다 — 서버도 같은 규칙(QuestRules.GetNextQuestId)으로 열어 두었다.
			RefreshCurrent();
		}

		// ── 진행 퀘스트 갱신 ──────────────────────────────────────────

		// 진행 중 퀘스트가 없으면 체인에서 다음 것을 연다.
		// 마지막까지 다 깼으면 아무 일도 하지 않는다 — Current 가 비어 있는 채로 남는다.
		public void RefreshCurrent()
		{
			if (_current.IsActive == true)
			{
				return;
			}

			QuestCatalog.BakedQuest next = QuestCatalog.GetNext(_clearedQuestId);
			if (next == null)
			{
				return;
			}

			_current.Begin(next.row.ID);
			EventManager.Instance.Publish(new QuestChangeEvent(next.row.ID));
		}

		// ── 직렬화 ────────────────────────────────────────────────────

		public QuestDto ToDto()
		{
			QuestDto dto = new QuestDto();
			dto.clearedQuestId = _clearedQuestId;
			dto.current = _current.ToDto();
			return dto;
		}

		public void LoadFrom(QuestDto dto)
		{
			_completeFailCount = 0;
			_autoRetryAt = 0f;

			if (dto == null)
			{
				_clearedQuestId = 0;
				_current.Clear();
				return;
			}

			_clearedQuestId = dto.clearedQuestId;
			_current.LoadFrom(dto.current);
		}
	}
}
