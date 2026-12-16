using UnityEngine;
using ProjectOne.Field;
using ProjectOne.UI;

namespace ProjectOne.Network
{
	// 필드 처치 배치 정산 주기 트리거 — 게임 부트에서 Ensure() 로 1회 생성되어 DontDestroyOnLoad 로 유지된다.
	//
	// 다른 요청이 있으면 정산은 그 요청에 실려 간다(NetworkManager.takeFieldSettle). 이건 주기·일시정지·종료 시점의 전송을 맡는다.
	// 대박 드랍이 나온 처치는 주기를 기다리지 않고 보낸다. 아직 보내지 않은 처치는 주기적으로 기기에 남긴다.
	public sealed class FieldSettleTicker : MonoBehaviour
	{
		// 배치 전송 주기(초) — 시간 배율과 무관하게 실제 시간으로 잰다.
		private const float IntervalSeconds = 900f;

		// 방치 모드의 주기 — 오래 켜 두는 동안의 서버 요금을 줄인다. 서버가 한 번에 인정하는 시간(FieldSettlement.MaxWindowSeconds)보다 짧아야 한다.
		private const float IdleIntervalSeconds = 3600f;

		private static FieldSettleTicker _instance;

		// 기기에 남기는 주기(초) — 앱이 튕기면 이만큼까지의 처치를 잃는다.
		private const float SaveIntervalSeconds = 10f;

		// 대박 처치를 지금 보낼 수 있는지 확인하는 주기(초)
		private const float UrgentCheckSeconds = 1f;

		private float _elapsed;
		private float _saveElapsed;
		private float _urgentElapsed;

		// 부트에서 1회 생성 — 중복 생성 방지.
		public static void Ensure()
		{
			if (_instance != null)
			{
				return;
			}

			GameObject go = new GameObject(nameof(FieldSettleTicker));
			_instance = go.AddComponent<FieldSettleTicker>();
			DontDestroyOnLoad(go);
		}

		private void Update()
		{
			_saveElapsed += Time.unscaledDeltaTime;
			if (_saveElapsed >= SaveIntervalSeconds)
			{
				_saveElapsed = 0f;
				FieldKillLedger.Instance.SaveIfDirty();
			}

			_elapsed += Time.unscaledDeltaTime;
			_urgentElapsed += Time.unscaledDeltaTime;
			if (_elapsed < getInterval())
			{
				if (_urgentElapsed < UrgentCheckSeconds)
				{
					return;
				}

				_urgentElapsed = 0f;
				if (FieldKillLedger.Instance.IsUrgentReady() == false)
				{
					return;
				}
			}

			_elapsed = 0f;
			NetworkManager.Instance.FlushFieldBatch();
		}

		// 방치 모드를 풀면 곧바로 짧은 주기로 돌아와, 밀린 처치가 있으면 바로 보낸다.
		private static float getInterval()
		{
			return (UIManager.HasInstance == true && UIManager.Instance.IsIdleMode == true) ? IdleIntervalSeconds : IntervalSeconds;
		}

		// 백그라운드 전환 — 정리가 끝난 처치까지만 보낸다. 바닥 드랍은 복귀 후에도 주울 수 있으므로 확정하지 않는다.
		private void OnApplicationPause(bool pause)
		{
			if (pause == true)
			{
				NetworkManager.Instance.FlushFieldBatch();
				FieldKillLedger.Instance.SaveIfDirty();
			}
		}

		private void OnApplicationQuit()
		{
			flushAll();
		}

		// 종료 — 남은 드랍은 더 이상 주울 수 없으니 미획득으로 확정하고 전부 보낸다.
		private static void flushAll()
		{
			FieldKillLedger.Instance.ResolveAll();
			NetworkManager.Instance.FlushFieldBatch();

			// 앱이 응답 전에 끝난다 — 서버가 받지 못했으면 다음 로그인이 이어 정산한다.
			FieldKillLedger.Instance.SaveIfDirty();
		}
	}
}
