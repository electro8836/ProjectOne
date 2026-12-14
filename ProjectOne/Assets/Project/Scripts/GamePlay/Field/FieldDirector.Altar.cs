using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;
using ProjectOne.Currency;
using ProjectOne.Dungeon;
using ProjectOne.Event;
using ProjectOne.Map;
using ProjectOne.Monsters;
using ProjectOne.Network;
using ProjectOne.Resources;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.UI;
using ProjectOne.Unit;
using ProjectOne.UserData;
using ProjectOne.Localizing;

namespace ProjectOne.Field
{
	// 제단 (월드진행 설계 10장) — 제단 방의 제단 오브젝트 · [활성화] 구역 · 판 진행 · 정산.
	//
	//   활성화 : 제단 앞 [활성화] → 단계 선택 팝업 → StartAltarAsync (인장 1개, 로그인 상태면 서버가 차감·판 발급)
	//   진행   : 학살 = 제한 시간 동안 보충되는 몬스터 처치, 정예 = 정예 N마리, 파괴 = 가운데 대상 + 주기적 잡몹
	//   종료   : 시간 종료 · 목표 달성 · 사망 → 정산(성공 판정은 서버) → 결과 알림 + 보상 팝업
	//   판 중에는 문·순간이동이 잠기고 몬스터는 단계 레벨로 나온다.
	public sealed partial class FieldDirector
	{
		private const string AltarPrefabAddress = "Prefab_FieldAltar";
		private const string AltarPopupAddress = "UIPrefab_FieldAltarPopup";

		// 히어로가 제단에서 이만큼 안에 서면 [활성화] 버튼이 뜬다
		private const float AltarZoneRadius = 1.8f;

		// 판 시작 뒤 첫 몬스터가 나오기까지(초) — 제한 시간은 이때부터 흐른다
		private const float AltarSpawnDelay = 1f;

		// 정산 요청이 실패하면 다시 보내는 횟수 — 서버가 거절한 요청을 끝없이 보내지 않게 막는다
		private const int AltarSettleRetryMax = 2;

		// 파괴 대상이 놓일 자리 — 제단에서 아래(입구 쪽)로
		private static readonly Vector2 DestroyTargetOffset = new Vector2(0f, -2.5f);

		// 지금 방의 제단. 제단 방이 아니면 null.
		private Table_FieldAltar.Row _altar;
		private GameObject _altarObject;
		private bool _altarObjectLoading;
		private int _altarZoneId = -1;

		// ── 판 ──
		private bool _altarRunning;
		private bool _altarStarting;
		private bool _altarSettling;
		private Table_FieldAltarStage.Row _altarStage;
		private int _altarRunId;
		private bool _altarSpawned;
		private float _altarSpawnAt;
		private float _altarEndAt;
		private float _altarStartedAt;
		private int _altarKills;
		private bool _altarTargetDestroyed;
		private int _altarTargetMonsterId;
		private Monster _altarTarget;
		private int _altarSettleRetries;

		// 마지막으로 발행한 진행 값 — 바뀔 때만 이벤트를 낸다
		private int _shownAltarProgress = -1;
		private int _shownAltarRemain = -1;

		private UniTaskCompletionSource<FieldAltarStartResponse> _altarStartTcs;
		private readonly List<GrantedReward> _altarGranted = new List<GrantedReward>(8);

		public bool InAltarRun => _altarRunning;

		// 지금 방의 제단 ID. 제단 방이 아니면 0.
		public int CurrentAltarId => (_altar != null) ? _altar.ID : 0;

		// [활성화] 를 누를 수 있는가 — 제단 방 + 판·조우·이동·사망 처리 중이 아님
		public bool CanActivateAltar
		{
			get
			{
				return _altar != null && _current != null && isLockedDown() == false && _transitioning == false && _handlingDeath == false;
			}
		}

		// 제단 앞 [활성화] — 단계 선택 팝업을 연다. 시작은 팝업이 StartAltarAsync 로 한다.
		public void OpenAltarPopup()
		{
			if (CanActivateAltar == false)
			{
				return;
			}

			UIManager.Instance.ShowFieldAltarPopupAsync(AltarPopupAddress, _altar.ID, _destroyCt).Forget();
		}

		// 단계를 골라 판을 시작한다 — 인장 1개. 시작했으면 true (팝업이 닫힌다).
		public async UniTask<bool> StartAltarAsync(int altarId, int stage, CancellationToken ct)
		{
			if (CanActivateAltar == false || _altar.ID != altarId)
			{
				return false;
			}

			Table_FieldAltar.Row altar = _altar;
			if (FieldProgress.CanStartAltar(altar, stage) == false)
			{
				return false;
			}

			if (CurrencyManager.Instance.GetAmount(altar.ActivateCurrency) < FieldAltarRules.SealCost)
			{
				UIManager.Instance.ShowAlertMessage(Loc.Get(Localization.Altar_NotEnoughSeal));
				return false;
			}

			_altarStarting = true;
			int runId = 0;
			if (NetworkManager.Instance.IsLoggedIn == true)
			{
				_altarStartTcs = new UniTaskCompletionSource<FieldAltarStartResponse>();
				NetworkManager.Instance.RequestFieldAltarStart(altar.ID, stage, onAltarStartResponse);
				(bool canceled, FieldAltarStartResponse response) = await _altarStartTcs.Task.AttachExternalCancellation(ct).SuppressCancellationThrow();
				_altarStartTcs = null;
				if (canceled == true || response == null || response.run == null)
				{
					_altarStarting = false;
					return false;
				}

				spendCurrencies(response.spent);
				runId = response.run.runId;
			}
			else
			{
				CurrencyManager.Instance.TrySpend(altar.ActivateCurrency, FieldAltarRules.SealCost);
			}

			_altarStarting = false;
			if (_altar != altar || _current == null)
			{
				return false;
			}

			beginAltarRun(stage, runId);
			return true;
		}

		private void onAltarStartResponse(bool success, FieldAltarStartResponse data, string error)
		{
			if (success == false || data == null)
			{
				Debug.LogWarning($"[FieldDirector] 제단 활성화 거절: {error}");
				data = null;
			}

			if (_altarStartTcs != null)
			{
				_altarStartTcs.TrySetResult(data);
			}
		}

		private static void spendCurrencies(CurrencyAmountDto[] spent)
		{
			if (spent == null)
			{
				return;
			}

			for (int i = 0; i < spent.Length; i++)
			{
				if (CurrencyManager.Instance.TrySpend((EDT.Currency)spent[i].currencyId, spent[i].amount) == false)
				{
					Debug.LogWarning($"[FieldDirector] 서버 차감분이 로컬 보유량보다 큽니다 — currency:{spent[i].currencyId} amount:{spent[i].amount}");
				}
			}
		}

		// ── 제단 오브젝트 · 구역 ──────────────────────────────────────

		private bool isLockedDown()
		{
			return _encounterRunning == true || _altarRunning == true || _altarStarting == true;
		}

		// 제단 판 중이면 단계 레벨, 아니면 방 레벨
		private int spawnLevel()
		{
			if (_altarRunning == true && _altarStage != null)
			{
				return _altarStage.MonsterLevel;
			}

			return _current.Data.MonsterLevel;
		}

		private Vector2 altarPosition()
		{
			return _current.Center;
		}

		// 방이 바뀔 때 — 제단 방이면 제단을 그 방 가운데에 세우고, 아니면 숨긴다.
		private void placeAltar(FieldRoom room)
		{
			_altar = FieldAltarRules.FindByRoom(room.Data.ID);
			_altarZoneId = -1;
			if (_altar == null)
			{
				if (_altarObject != null)
				{
					_altarObject.SetActive(false);
				}

				return;
			}

			if (_altarObject != null)
			{
				_altarObject.transform.position = room.Center;
				_altarObject.SetActive(true);
				return;
			}

			if (_altarObjectLoading == false)
			{
				loadAltarObjectAsync(_destroyCt).Forget();
			}
		}

		private async UniTaskVoid loadAltarObjectAsync(CancellationToken ct)
		{
			_altarObjectLoading = true;
			GameObject go = await AddressableHelper.TryInstantiateAsync(AltarPrefabAddress, MapManager.Instance.ContainerRoot, false, ct);
			_altarObjectLoading = false;
			if (go == null)
			{
				Debug.LogWarning($"[FieldDirector] 제단 프리펩을 찾지 못했습니다: {AltarPrefabAddress}");
				return;
			}

			_altarObject = go;
			bool show = _altar != null && _current != null;
			go.SetActive(show);
			if (show == true)
			{
				go.transform.position = altarPosition();
			}
		}

		private void releaseAltarObject()
		{
			if (_altarObject != null)
			{
				AddressableHelper.ReleaseInstance(_altarObject);
				_altarObject = null;
			}
		}

		// 제단 앞에 섰는가 — 바뀔 때만 HUD 에 알린다.
		private void updateAltarZone(Vector2 pos)
		{
			int id = 0;
			if (_altar != null && CanActivateAltar == true)
			{
				if ((pos - altarPosition()).sqrMagnitude <= AltarZoneRadius * AltarZoneRadius)
				{
					id = _altar.ID;
				}
			}

			if (id == _altarZoneId)
			{
				return;
			}

			_altarZoneId = id;
			EventManager.Instance.Publish(new FieldAltarZoneEvent(id));
		}

		// ── 판 진행 ───────────────────────────────────────────────────

		private void beginAltarRun(int stage, int runId)
		{
			_altarStage = FieldAltarRules.FindStage(_altar.ID, stage);
			_altarRunId = runId;
			_altarRunning = true;
			_altarSettling = false;
			_altarSpawned = false;
			_altarKills = 0;
			_altarTargetDestroyed = false;
			_altarTarget = null;
			_altarTargetMonsterId = findTargetMonsterId(_altar);
			_altarSettleRetries = 0;
			_altarStartedAt = Time.time;
			_altarSpawnAt = Time.time + AltarSpawnDelay;
			_altarEndAt = _altarSpawnAt + Mathf.Max(_altar.TimeLimit, 1f);
			_shownAltarProgress = -1;
			_shownAltarRemain = -1;

			MonsterSpawnManager.Instance.ClearAlive();
			collectSpawnRows(_altar.SpawnGroupIDs);
			refreshDoors();

			_altarZoneId = 0;
			EventManager.Instance.Publish(new FieldAltarZoneEvent(0));
			publishAltarRun();
		}

		private static int findTargetMonsterId(Table_FieldAltar.Row altar)
		{
			if (altar.AltarType != FieldAltarType.Destroy || altar.TargetSpawnGroupID <= 0)
			{
				return 0;
			}

			IReadOnlyList<Table_MonsterSpawn.Row> rows = MonsterCatalog.GetSpawnGroup(altar.TargetSpawnGroupID);
			for (int i = 0; i < rows.Count; i++)
			{
				if (rows[i].MonsterID > 0)
				{
					return rows[i].MonsterID;
				}
			}

			return 0;
		}

		private void updateAltar()
		{
			if (_altarSettling == true)
			{
				return;
			}

			if (Time.time < _altarSpawnAt)
			{
				publishAltarRun();
				return;
			}

			if (_altarSpawned == false)
			{
				_altarSpawned = true;
				spawnAltarOpening();
				_nextSpawnAt = Time.time;
			}

			if (isAltarDone() == true)
			{
				finishAltar();
				return;
			}

			// 학살 · 파괴 — 동시 수가 모자라면 보충 간격마다 한 마리씩
			if (_altar.AltarType != FieldAltarType.Elite && Time.time >= _nextSpawnAt && MonsterSpawnManager.Instance.ActiveCount < _altar.MaxAlive)
			{
				_nextSpawnAt = Time.time + Mathf.Max(_altar.RefillSeconds, 0.1f);
				Table_MonsterSpawn.Row row = pickNormalRow();
				if (row != null)
				{
					spawnOne(row, pickSpawnPoint(_hero.CachedPos, -1));
				}
			}

			publishAltarRun();
		}

		// 판의 첫 몬스터 — 정예는 N마리를 한 번에, 파괴는 대상을 세운다. 학살은 동시 수만큼 한 번에 채운다.
		private void spawnAltarOpening()
		{
			// 보충만으로 채우면 동시 수에 닿기까지 화면이 비어 보인다 — 시작하자마자 가득 채운다.
			// 서버 상한(FieldAltarRules.GetMaxKills)이 "처음 동시 수 + 보충"이라 정산 검증과 맞는다.
			if (_altar.AltarType == FieldAltarType.Slaughter)
			{
				for (int i = 0; i < _altar.MaxAlive; i++)
				{
					Table_MonsterSpawn.Row row = pickNormalRow();
					if (row == null)
					{
						break;
					}

					spawnOne(row, pickSpawnPoint(_hero.CachedPos, -1));
				}

				return;
			}

			if (_altar.AltarType == FieldAltarType.Elite)
			{
				int[] groups = _altar.SpawnGroupIDs;
				for (int i = 0; i < _altarStage.TargetCount && groups.Length > 0; i++)
				{
					spawnGroup(groups[i % groups.Length], pickSpawnPoint(_hero.CachedPos, -1));
				}

				return;
			}

			if (_altar.AltarType == FieldAltarType.Destroy && _altarTargetMonsterId > 0)
			{
				spawnAltarTargetAsync(_destroyCt).Forget();
			}
		}

		private async UniTaskVoid spawnAltarTargetAsync(CancellationToken ct)
		{
			Vector2 desired = altarPosition() + DestroyTargetOffset;
			Vector3 pos = MapManager.Instance.ResolveSpawnPosition(new Vector3(desired.x, desired.y, 0f), 0.5f);
			Monster target = await MonsterSpawnManager.Instance.SpawnOneShotAsync(_altarTargetMonsterId, _altarStage.MonsterLevel, pos, 0);
			if (ct.IsCancellationRequested == true || _altarRunning == false)
			{
				return;
			}

			_altarTarget = target;
		}

		private bool isAltarDone()
		{
			if (Time.time >= _altarEndAt)
			{
				return true;
			}

			if (_altar.AltarType == FieldAltarType.Elite)
			{
				return _altarKills >= _altarStage.TargetCount;
			}

			if (_altar.AltarType == FieldAltarType.Destroy)
			{
				return _altarTargetDestroyed;
			}

			return false;
		}

		private void onAltarKill(MonsterKillEvent e)
		{
			if (_altarSpawned == false || _altarSettling == true)
			{
				return;
			}

			if (_altarTargetMonsterId > 0 && e.MonsterID == _altarTargetMonsterId)
			{
				_altarTargetDestroyed = true;
				return;
			}

			_altarKills++;
		}

		// 학살 = 처치 수 / 목표, 정예 = 남은 정예 / 정예 수, 파괴 = 대상 남은 체력(%) / 100
		private void publishAltarRun()
		{
			int goal = 100;
			int progress = 100;
			if (_altar.AltarType == FieldAltarType.Slaughter)
			{
				goal = _altarStage.TargetCount;
				progress = _altarKills;
			}
			else if (_altar.AltarType == FieldAltarType.Elite)
			{
				goal = _altarStage.TargetCount;
				progress = Mathf.Max(goal - _altarKills, 0);
			}
			else
			{
				progress = targetHpPercent();
			}

			float end = (Time.time < _altarSpawnAt) ? _altarSpawnAt + Mathf.Max(_altar.TimeLimit, 1f) : _altarEndAt;
			int remain = Mathf.Max(Mathf.CeilToInt(end - Time.time), 0);
			if (progress == _shownAltarProgress && remain == _shownAltarRemain)
			{
				return;
			}

			_shownAltarProgress = progress;
			_shownAltarRemain = remain;
			EventManager.Instance.Publish(new FieldAltarRunEvent(true, _altar.ID, _altarStage.Stage, progress, goal, remain));
		}

		private int targetHpPercent()
		{
			if (_altarTargetDestroyed == true)
			{
				return 0;
			}

			if (_altarTarget == null || _altarTarget.IsDead == true)
			{
				return 100;
			}

			float max = _altarTarget.Stats.GetStat(Stat.Stat_MaxHp);
			if (max <= 0f)
			{
				return 100;
			}

			return Mathf.Clamp(Mathf.CeilToInt(_altarTarget.Vitals.Hp / max * 100f), 0, 100);
		}

		// ── 정산 ──────────────────────────────────────────────────────

		// 판을 닫고 정산을 보낸다. 남은 몬스터는 걷고 바닥 보상은 줍는다.
		private void finishAltar()
		{
			_altarSettling = true;
			_altarTarget = null;
			MonsterSpawnManager.Instance.ClearAlive();
			DropManager.Instance.CollectAllRewardDrops();

			if (NetworkManager.Instance.IsLoggedIn == true)
			{
				NetworkManager.Instance.RequestFieldAltarSettle(_altarRunId, _altarKills, _altarTargetDestroyed, onAltarSettleResponse);
				return;
			}

			settleAltarLocal();
		}

		// 로그인하지 않은 상태 — 같은 규칙으로 판정한다(학살 초과 보상은 서버 정산에서만).
		private void settleAltarLocal()
		{
			long elapsedMs = (long)((Time.time - _altarStartedAt) * 1000f);
			bool cleared = _altarKills <= FieldAltarRules.GetMaxKills(_altar, _altarStage)
				&& FieldAltarRules.IsSuccess(_altar, _altarStage, _altarKills, _altarTargetDestroyed, elapsedMs);

			bool opened = false;
			_altarGranted.Clear();
			if (cleared == true)
			{
				opened = FieldProgress.OpenNextAltarLocal(_altar, _altarStage.Stage);
				RewardGranter.Grant(_altarStage.RewardGroupID, RewardContext.DungeonClear, _altarGranted);
			}

			endAltar(cleared, opened);
		}

		private void onAltarSettleResponse(bool success, FieldAltarSettleResponse data, string error)
		{
			if (this == null || _altarRunning == false)
			{
				return;
			}

			if (success == false || data == null)
			{
				if (_altarSettleRetries < AltarSettleRetryMax)
				{
					_altarSettleRetries++;
					Debug.LogWarning($"[FieldDirector] 제단 정산 실패 — {RetrySeconds}초 뒤 재시도: {error}");
					retryAltarSettleAsync(_destroyCt).Forget();
					return;
				}

				Debug.LogError($"[FieldDirector] 제단 정산을 포기합니다: {error}");
				_altarGranted.Clear();
				endAltar(false, false);
				return;
			}

			if (string.IsNullOrEmpty(data.error) == false)
			{
				Debug.LogWarning($"[FieldDirector] 제단 정산 — {data.error}");
			}

			FieldProgress.SetAltar(data.altar);
			if (data.cleared == true)
			{
				Account.Instance.Mercenary.CountAltarClear((_altar != null) ? _altar.RoomID : 0);
			}

			_altarGranted.Clear();
			RewardGranter.FromServer(data.rewards, data.equipments, _altarGranted);
			RewardGranter.ApplyAll(_altarGranted, true);
			endAltar(data.cleared, data.newStageOpened);
		}

		private async UniTaskVoid retryAltarSettleAsync(CancellationToken ct)
		{
			await UniTask.Delay(TimeSpan.FromSeconds(RetrySeconds), DelayType.DeltaTime, PlayerLoopTiming.Update, ct);
			if (_altarRunning == true && _altarSettling == true)
			{
				NetworkManager.Instance.RequestFieldAltarSettle(_altarRunId, _altarKills, _altarTargetDestroyed, onAltarSettleResponse);
			}
		}

		// 판을 끝내고 결과를 알린다 — 성공이면 보상 팝업도 띄운다.
		private void endAltar(bool cleared, bool opened)
		{
			Table_FieldAltar.Row altar = _altar;
			Table_FieldAltarStage.Row stage = _altarStage;

			_altarRunning = false;
			_altarSettling = false;
			_altarStage = null;
			_altarTarget = null;
			_altarZoneId = -1;
			if (_current != null)
			{
				collectSpawnRows(_current.Data.NormalSpawnGroupIDs);
			}

			refreshDoors();
			EventManager.Instance.Publish(new FieldAltarRunEvent(false, (altar != null) ? altar.ID : 0, (stage != null) ? stage.Stage : 0, 0, 0, 0));

			if (altar == null || stage == null)
			{
				return;
			}

			if (cleared == false)
			{
				UIManager.Instance.ShowAlertMessage(Loc.Format(Localization.Altar_StageFailed, Loc.Get(altar.Name), stage.Stage));
				return;
			}

			string message = Loc.Format(Localization.Altar_StageCleared, Loc.Get(altar.Name), stage.Stage);
			if (opened == true)
			{
				message += " — " + Loc.Format(Localization.Altar_StageOpened, stage.Stage + 1);
			}

			UIManager.Instance.ShowSystemMessage(message);
			if (_altarGranted.Count > 0)
			{
				UIManager.Instance.ShowRewardPopupAsync(new List<GrantedReward>(_altarGranted), _destroyCt).Forget();
			}
		}

		// ── 사망 ──────────────────────────────────────────────────────

		// 판 중 사망 — 그 자리에서 판이 끝난다(실패 정산). 게이지가 없으므로 사망 패널티는 없다.
		private async UniTaskVoid handleAltarDeathAsync(CancellationToken ct)
		{
			if (_altarSettling == false)
			{
				finishAltar();
			}

			await DeathSequence.PlayAsync(ct);

			Time.timeScale = 0f;

			ContinuePopup popup = await UIManager.Instance.OpenWindowAsync<ContinuePopup>(ContinuePopupAddress, ct);
			if (popup != null)
			{
				await popup.ShowAsync(ContinuePopupData.ForAltarDefeat(), ct);
				await UIManager.Instance.CloseWindowAsync(false);
			}

			Time.timeScale = 1f;

			MonsterSpawnManager.Instance.ClearAlive();
			moveHero(_arrivalPos);
			revive();
			DeathSequence.ResetZoom();
			refreshDoors();
			_nextSpawnAt = Time.time + FirstSpawnDelay;
			_handlingDeath = false;
		}
	}
}
