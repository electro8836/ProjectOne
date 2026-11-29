using System.Collections.Generic;
using UnityEngine;
using EDT;

namespace ProjectOne.Field
{
	// 필드 목록·해금 판정을 한곳에서 소유한다 (월드진행 설계 2.1).
	//
	// 다음 필드는 앞 필드 보스를 처음 처치하면 열린다. 월드의 첫 필드는 월드 1만 처음부터 열려 있다
	// (다음 월드는 월드보스 첫 처치로 열리는데 월드보스가 아직 없다).
	//
	// 보스 첫 처치 기록은 아직 서버 정산이 없어 기기에만 저장한다(PlayerPrefs).
	public static class FieldProgress
	{
		private const string BossKilledKeyPrefix = "FieldBossKilled_";

		private static readonly List<Table_Field.Row> _buffer = new List<Table_Field.Row>();

		public static bool IsOpen(Table_Field.Row field)
		{
			if (field == null)
			{
				return false;
			}

			if (field.Order == 1)
			{
				return field.WorldID == 1;
			}

			Table_Field.Row prev = findField(field.WorldID, field.Order - 1);
			return prev != null && IsBossKilled(prev.ID);
		}

		public static bool IsBossKilled(int fieldId)
		{
			return PlayerPrefs.GetInt(BossKilledKeyPrefix + fieldId, 0) != 0;
		}

		// 필드 보스 처치 — 처음이면 기록하고 true.
		public static bool MarkBossKilled(int fieldId)
		{
			if (IsBossKilled(fieldId) == true)
			{
				return false;
			}

			PlayerPrefs.SetInt(BossKilledKeyPrefix + fieldId, 1);
			PlayerPrefs.Save();
			return true;
		}

		private static Table_Field.Row findField(int worldId, int order)
		{
			CollectFields(worldId, _buffer);
			for (int i = 0; i < _buffer.Count; i++)
			{
				if (_buffer[i].Order == order)
				{
					return _buffer[i];
				}
			}

			return null;
		}

		// 지금 서 있는 필드. 마을이거나 던전이면 0 이다.
		public static int GetCurrentFieldId()
		{
			if (FieldDirector.HasInstance == false)
			{
				return 0;
			}

			return FieldDirector.Instance.CurrentFieldId;
		}

		// 화면에 처음 띄울 월드 — 지금 필드가 속한 월드, 밖이면 첫 월드.
		public static int GetCurrentWorldId()
		{
			Table_Field.Row field = Table_Field.Get(GetCurrentFieldId());
			return (field != null) ? field.WorldID : 1;
		}

		// 한 월드의 필드를 Order 순으로 담는다.
		// Table_Field.All() 은 Dictionary 라 순서를 보장하지 않는다 — 정렬하지 않으면 칸 위치가 매번 흔들린다.
		public static void CollectFields(int worldId, List<Table_Field.Row> buffer)
		{
			buffer.Clear();

			Dictionary<int, Table_Field.Row> all = Table_Field.All();
			Dictionary<int, Table_Field.Row>.Enumerator e = all.GetEnumerator();
			while (e.MoveNext() == true)
			{
				if (e.Current.Value.WorldID == worldId)
				{
					buffer.Add(e.Current.Value);
				}
			}

			buffer.Sort(compareOrder);
		}

		private static int compareOrder(Table_Field.Row a, Table_Field.Row b)
		{
			return a.Order.CompareTo(b.Order);
		}
	}
}
