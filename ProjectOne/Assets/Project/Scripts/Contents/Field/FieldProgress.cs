using System.Collections.Generic;
using UnityEngine;
using EDT;
using ProjectOne.Event;
using ProjectOne.Network;
using ProjectOne.Shared;

namespace ProjectOne.Field
{
	// 지역 · 단계 진행과 단계 게이지를 한곳에서 소유한다 (월드진행 설계 2.1·4장).
	//
	// 규칙은 공유 FieldStageRules 가 정한다. 로그인 상태면 서버 USER_FIELD 의 진행을 받아 들고,
	// 아니면 기기(PlayerPrefs)에 저장한다.
	//
	// 게이지는 처치마다 여기서 먼저 올린다(화면 반응). 로그인 상태에서 상자·승급을 정하는 것은 서버 게이지다 —
	// 상자 응답이 오면 서버의 남은 게이지로 맞춘다.
	public static class FieldProgress
	{
		private const string LocalKey = "FieldProgress";
		private const string SelectedStageKeyPrefix = "FieldSelectedStage_";

		private static FieldSessionDto _state;

		// 로그인 상태에서 서버 진행을 받는다 — 로그인 직후와 필드 세션 교체 응답마다.
		public static void Load(FieldSessionDto server)
		{
			FieldSessionDto state = new FieldSessionDto();
			if (server != null)
			{
				if (server.regions != null)
				{
					state.regions.AddRange(server.regions);
				}

				if (server.gauges != null)
				{
					state.gauges.AddRange(server.gauges);
				}
			}

			FieldStageRules.EnsureDefaults(state);
			_state = state;
			EventManager.Instance.Publish(new FieldProgressChangedEvent());
		}

		public static bool IsOpen(Table_Field.Row field)
		{
			return field != null && FieldStageRules.GetHighestStage(getState(), field.ID) >= 1;
		}

		public static int GetHighestStage(int fieldId)
		{
			return FieldStageRules.GetHighestStage(getState(), fieldId);
		}

		public static bool IsGateOpen(int fieldId)
		{
			FieldRegionDto region = FieldStageRules.GetRegion(getState(), fieldId, false);
			return region != null && region.gateOpen == true && region.gateCleared == false;
		}

		public static bool IsGateCleared(int fieldId)
		{
			FieldRegionDto region = FieldStageRules.GetRegion(getState(), fieldId, false);
			return region != null && region.gateCleared == true;
		}

		public static int GetGauge(int stageId)
		{
			return FieldStageRules.GetGauge(getState(), stageId);
		}

		// 처치·보물상자로 게이지를 올린다. 로그인 상태에서는 화면용 예측값이다.
		public static void AddGauge(int stageId, int points)
		{
			if (points <= 0)
			{
				return;
			}

			FieldStageRules.AddGauge(getState(), stageId, points);
			saveLocal();
			EventManager.Instance.Publish(new FieldProgressChangedEvent());
		}

		// 서버가 돌려준 남은 게이지로 맞춘다.
		public static void SetGauge(FieldGaugeDto gauge)
		{
			if (gauge == null)
			{
				return;
			}

			FieldGaugeDto local = FieldStageRules.AddGauge(getState(), gauge.stageId, 0);
			local.points = gauge.points;
			EventManager.Instance.Publish(new FieldProgressChangedEvent());
		}

		public static void SetRegion(FieldRegionDto region)
		{
			if (region == null)
			{
				return;
			}

			FieldRegionDto local = FieldStageRules.GetRegion(getState(), region.fieldId, true);
			local.highestStage = region.highestStage;
			local.gateOpen = region.gateOpen;
			local.gateCleared = region.gateCleared;
			EventManager.Instance.Publish(new FieldProgressChangedEvent());
		}

		// 로그인하지 않은 상태의 상자 — 규칙대로 게이지를 줄이고 진행을 연다.
		public static bool TryClaimBoxLocal(Table_FieldStage.Row stage)
		{
			if (FieldStageRules.TryClaimBox(getState(), stage) == false)
			{
				return false;
			}

			saveLocal();
			EventManager.Instance.Publish(new FieldProgressChangedEvent());
			return true;
		}

		// 로그인하지 않은 상태의 관문 첫 처치.
		public static bool TryClearGateLocal(Table_Field.Row field)
		{
			if (FieldStageRules.TryClearGate(getState(), field) == false)
			{
				return false;
			}

			saveLocal();
			EventManager.Instance.Publish(new FieldProgressChangedEvent());
			return true;
		}

		// 마지막으로 고른 단계. 도달한 최고 단계를 넘지 않는다 — 처음이면 최고 단계다.
		public static int GetSelectedStage(int fieldId)
		{
			int highest = GetHighestStage(fieldId);
			int selected = PlayerPrefs.GetInt(SelectedStageKeyPrefix + fieldId, highest);
			return Mathf.Clamp(selected, 1, Mathf.Max(highest, 1));
		}

		public static void SetSelectedStage(int fieldId, int stage)
		{
			PlayerPrefs.SetInt(SelectedStageKeyPrefix + fieldId, stage);
			PlayerPrefs.Save();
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

		// 서버 진행을 아직 받지 않았으면 기기 저장분을 읽는다.
		private static FieldSessionDto getState()
		{
			if (_state != null)
			{
				return _state;
			}

			FieldSessionDto state = null;
			string json = PlayerPrefs.GetString(LocalKey, string.Empty);
			if (string.IsNullOrEmpty(json) == false)
			{
				state = JsonUtility.FromJson<FieldSessionDto>(json);
			}

			if (state == null)
			{
				state = new FieldSessionDto();
			}

			FieldStageRules.EnsureDefaults(state);
			_state = state;
			return _state;
		}

		// 로그인 상태면 서버가 정본이라 기기에 쓰지 않는다.
		private static void saveLocal()
		{
			if (NetworkManager.Instance.IsLoggedIn == true)
			{
				return;
			}

			PlayerPrefs.SetString(LocalKey, JsonUtility.ToJson(_state));
			PlayerPrefs.Save();
		}
	}
}
