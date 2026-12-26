using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using ProjectOne.Currency;
using ProjectOne.Shared;
using ProjectOne.Utils;

namespace ProjectOne.Upgrade
{
	// 레벨 강화 묶음 전송 공용 베이스 — 연타·꾹 누르기와 여러 대상의 강화를 한 번의 요청으로 묶는다(장비·펫·룬 강화).
	//
	// 강화는 확률이 없는 결정적 규칙이라 누를 때마다 클라가 먼저 적용한다(레벨 +1, 비용 차감).
	// 대상을 바꾸거나 창을 닫아도 계속 모으고, 아래 때에 서버로 보낸다(딤 없음).
	//   - 마지막 입력 후 IdleFlushSeconds 동안 입력이 없을 때
	//   - 횟수가 GrowthStepsRequest.MaxCount 만큼 모였을 때
	//   - 강화 결과를 서버가 알아야 하는 요청(승급·제작·분해·랭킹 등)을 보내기 직전, 앱 일시정지·종료(Flush)
	//
	// 서버 결과가 기대와 다르면(재화 부족으로 부분 적용, 레벨 어긋남, 통신 실패) 서버 상태로 맞추고
	// 미리 뺀 재화를 돌려준다. 뒤에 모은 묶음은 앞 묶음이 적용된 것을 전제로 하므로 함께 되돌린다.
	// 재화는 증감으로만 반영한다 — 전투 중 들어오는 처치 재화와 섞여도 서로 덮어쓰지 않는다.
	//
	// 하위 클래스는 대상의 레벨 설정과 요청 전송만 구현한다. 대상은 long 키 하나로 식별한다(장비 uid, 펫 ID, 룬 ID).
	public abstract class GrowthBatcher<T> : Singleton<T> where T : GrowthBatcher<T>
	{
		// 마지막 입력 후 이 시간(초) 동안 입력이 없으면 보낸다. 짧으면 띄엄띄엄 누를 때마다 요청이 나가 서버 요금이 는다.
		private const float IdleFlushSeconds = 10f;

		private sealed class Batch
		{
			public readonly List<GrowthStepDto> steps = new List<GrowthStepDto>();
			public readonly List<UpgradeCost> spent = new List<UpgradeCost>(2);

			// 모든 대상의 강화 횟수 합계
			public int count;
		}

		// 모으는 중인 묶음
		private Batch _collecting;

		// 보낼 차례를 기다리는 묶음 — 한 번에 하나만 전송한다(같은 action 중복 차단과 fromLevel 순서 보장).
		private readonly List<Batch> _ready = new List<Batch>();
		private Batch _sending;

		private CancellationTokenSource _idleCts;

		// 로그 머리말 — 하위 클래스 이름
		protected abstract string LogTag { get; }

		// 대상의 레벨을 바꾸고 화면·스탯 갱신을 알린다(적용·되돌림 공용). 대상이 사라졌으면 무시한다.
		protected abstract void SetLevel(long key, int level);

		// 묶음 1건을 보낸다. 응답에서 반드시 OnSendResult 를 한 번 부른다.
		protected abstract void Send(GrowthStepsRequest request);

		// 강화 1회를 적용하고 묶음에 쌓는다 — 판정·비용·보유량 확인은 호출한 하위 클래스가 끝냈다.
		protected void Apply(long key, int currentLevel, List<UpgradeCost> costs)
		{
			if (_collecting == null)
			{
				_collecting = new Batch();
			}

			for (int i = 0; i < costs.Count; i++)
			{
				CurrencyManager.Instance.TrySpend(costs[i].currency, costs[i].amount);
				addCost(_collecting.spent, costs[i].currency, costs[i].amount);
			}

			getStep(_collecting.steps, key, currentLevel).count++;
			_collecting.count++;
			bool isFull = _collecting.count >= GrowthStepsRequest.MaxCount;
			restartIdleTimer();

			// 레벨 변경 알림을 받은 쪽(자동 완료 퀘스트 등)이 Flush 를 부를 수 있다 — 이 뒤로는 모으던 묶음이 없을 수 있다.
			SetLevel(key, currentLevel + 1);

			if (isFull == true)
			{
				Flush();
			}
		}

		// 모은 묶음을 보낸다.
		public void Flush()
		{
			cancelIdleTimer();

			if (_collecting != null)
			{
				_ready.Add(_collecting);
				_collecting = null;
			}

			sendNext();
		}

		// 로그인해 계정 데이터를 새로 받았을 때 — 지난 접속에서 보내지 못한 묶음은 서버 값에 이미 없으므로 버린다.
		public void ResetForLogin()
		{
			cancelIdleTimer();
			_collecting = null;
			_ready.Clear();
			_sending = null;
		}

		// 전송 결과. 통신 실패·거절이면 서버 상태를 받지 못한 것이다.
		protected void OnSendResult(bool success, GrowthStepsResponse data, string error)
		{
			Batch batch = _sending;
			if (batch == null)
			{
				return;
			}

			if (success == false || data == null || data.levels == null || data.levels.Length != batch.steps.Count)
			{
				// 이 묶음은 적용되지 않은 것으로 본다. 응답만 유실됐다면 다음 로드에서 서버 값으로 바로잡힌다.
				Debug.LogWarning($"[{LogTag}] 강화 묶음 실패 — 되돌림 대상 {batch.steps.Count}개 +{batch.count}: {error}");
				rollback(batch, null, null);
			}
			else if (isExpected(batch, data.levels) == false)
			{
				// 부분 적용·레벨 어긋남 — 서버 상태로 맞추고 서버가 쓰지 않은 만큼 돌려준다.
				Debug.LogWarning($"[{LogTag}] 강화 묶음 불일치 — 서버 기준으로 맞춤 대상 {batch.steps.Count}개 +{batch.count}");
				rollback(batch, data.levels, data.spent);
			}

			// 다 되돌린 뒤에 비운다 — 되돌리는 중의 레벨 변경 알림에서 Flush 가 불려도 되돌릴 묶음이 나가지 않는다.
			_sending = null;
			sendNext();
		}

		// ── 전송 ──────────────────────────────────────────────────────

		private void sendNext()
		{
			if (_sending != null || _ready.Count == 0)
			{
				return;
			}

			_sending = _ready[0];
			_ready.RemoveAt(0);

			Debug.Log($"[{LogTag}] 강화 묶음 전송 — 대상 {_sending.steps.Count}개 +{_sending.count}");
			GrowthStepsRequest request = new GrowthStepsRequest();
			request.steps = _sending.steps.ToArray();
			Send(request);
		}

		private static bool isExpected(Batch batch, int[] serverLevels)
		{
			for (int i = 0; i < batch.steps.Count; i++)
			{
				if (serverLevels[i] != batch.steps[i].fromLevel + batch.steps[i].count)
				{
					return false;
				}
			}

			return true;
		}

		// batch 와 그 뒤에 모은 묶음을 모두 되돌린다. 같은 대상이 여러 묶음에 있으면 앞 묶음의 레벨이 남도록 뒤에서부터 되돌린다.
		private void rollback(Batch batch, int[] serverLevels, CurrencyAmountDto[] serverSpent)
		{
			if (_collecting != null)
			{
				Batch collecting = _collecting;
				_collecting = null;
				cancelIdleTimer();
				revert(collecting, null, null);
			}

			for (int i = _ready.Count - 1; i >= 0; i--)
			{
				Batch queued = _ready[i];
				_ready.RemoveAt(i);
				revert(queued, null, null);
			}

			revert(batch, serverLevels, serverSpent);
		}

		// 레벨은 서버 값(모르면 묶음을 시작할 때 값)으로, 재화는 미리 뺀 양에서 서버 차감분을 뺀 만큼 돌려준다.
		private void revert(Batch batch, int[] serverLevels, CurrencyAmountDto[] serverSpent)
		{
			refund(batch.spent, serverSpent);

			for (int i = 0; i < batch.steps.Count; i++)
			{
				GrowthStepDto step = batch.steps[i];
				int level = (serverLevels != null && serverLevels[i] >= 0) ? serverLevels[i] : step.fromLevel;
				SetLevel(step.key, level);
			}
		}

		private static void refund(List<UpgradeCost> spent, CurrencyAmountDto[] serverSpent)
		{
			for (int i = 0; i < spent.Count; i++)
			{
				int amount = spent[i].amount - findSpent(serverSpent, spent[i].currency);
				if (amount > 0)
				{
					CurrencyManager.Instance.Add(spent[i].currency, amount);
				}
			}
		}

		// ── 대기 타이머 ───────────────────────────────────────────────

		private void restartIdleTimer()
		{
			cancelIdleTimer();
			_idleCts = new CancellationTokenSource();
			waitIdleAsync(_idleCts.Token).Forget();
		}

		private void cancelIdleTimer()
		{
			if (_idleCts == null)
			{
				return;
			}

			_idleCts.Cancel();
			_idleCts.Dispose();
			_idleCts = null;
		}

		private async UniTaskVoid waitIdleAsync(CancellationToken ct)
		{
			bool canceled = await UniTask.Delay(TimeSpan.FromSeconds(IdleFlushSeconds), DelayType.Realtime, PlayerLoopTiming.Update, ct).SuppressCancellationThrow();
			if (canceled == true)
			{
				return;
			}

			Flush();
		}

		// ── 내부 ──────────────────────────────────────────────────────

		// 묶음에서 그 대상의 칸을 찾고, 없으면 지금 레벨에서 시작하는 칸을 만든다.
		private static GrowthStepDto getStep(List<GrowthStepDto> steps, long key, int currentLevel)
		{
			for (int i = 0; i < steps.Count; i++)
			{
				if (steps[i].key == key)
				{
					return steps[i];
				}
			}

			GrowthStepDto step = new GrowthStepDto();
			step.key = key;
			step.fromLevel = currentLevel;
			steps.Add(step);
			return step;
		}

		private static void addCost(List<UpgradeCost> buffer, EDT.Currency currency, int amount)
		{
			for (int i = 0; i < buffer.Count; i++)
			{
				if (buffer[i].currency == currency)
				{
					UpgradeCost sum = buffer[i];
					sum.amount += amount;
					buffer[i] = sum;
					return;
				}
			}

			UpgradeCost cost;
			cost.currency = currency;
			cost.amount = amount;
			cost.owned = 0;
			buffer.Add(cost);
		}

		private static int findSpent(CurrencyAmountDto[] spent, EDT.Currency currency)
		{
			if (spent == null)
			{
				return 0;
			}

			for (int i = 0; i < spent.Length; i++)
			{
				if (spent[i] != null && spent[i].currencyId == (int)currency)
				{
					return spent[i].amount;
				}
			}

			return 0;
		}
	}
}
