using UnityEngine;
using ProjectOne.Event;

namespace ProjectOne.Field
{
	// 필드 보스 소환 재화 (월드진행 설계 4.1) — 필드마다 따로 있고 그 필드에서만 얻고 쓴다.
	//
	// 아직 서버 정산이 없어 기기에만 저장한다(PlayerPrefs). 서버로 옮길 때는 이 클래스의 저장부만 바꾼다.
	public static class FieldSummonWallet
	{
		public const int MaxAmount = 5000;
		public const int SummonCost = 1000;

		private const string KeyPrefix = "FieldSummon_";

		public static int Get(int fieldId)
		{
			return PlayerPrefs.GetInt(KeyPrefix + fieldId, 0);
		}

		// 상한을 넘는 몫은 버린다.
		public static void Add(int fieldId, int amount)
		{
			if (amount <= 0)
			{
				return;
			}

			int current = Get(fieldId);
			int next = Mathf.Min(MaxAmount, current + amount);
			if (next == current)
			{
				return;
			}

			set(fieldId, next);
		}

		public static bool TrySpend(int fieldId, int amount)
		{
			int current = Get(fieldId);
			if (current < amount)
			{
				return false;
			}

			set(fieldId, current - amount);
			return true;
		}

		private static void set(int fieldId, int amount)
		{
			PlayerPrefs.SetInt(KeyPrefix + fieldId, amount);
			PlayerPrefs.Save();
			EventManager.Instance.Publish(new FieldSummonChangedEvent());
		}
	}
}
