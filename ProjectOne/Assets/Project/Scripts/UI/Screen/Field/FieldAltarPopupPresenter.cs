using System.Collections.Generic;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;
using ProjectOne.Currency;
using ProjectOne.Field;
using ProjectOne.Shared;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 제단 활성화 팝업 Presenter — 단계 칸 상태, 고른 단계의 목표 · 보상 미리보기, 활성화 요청.
	//
	// 칸 상태: 열린 최고 단계 = 지금 도전, 그 아래 = 깬 단계, 그 위 = 잠김. 잠긴 단계와 인장이 없을 때는 활성화를 막는다.
	public sealed class FieldAltarPopupPresenter : Presenter<FieldAltarPopup>
	{
		private readonly List<Table_FieldAltarStage.Row> _stages = new List<Table_FieldAltarStage.Row>();
		private readonly List<DungeonStageSlotData> _slotData = new List<DungeonStageSlotData>();
		private readonly StringBuilder _text = new StringBuilder(128);

		private Table_FieldAltar.Row _altar;
		private int _selectedStage;
		private bool _starting;

		protected override void OnInitialize()
		{
			view.OnStageSelected += onStageSelected;
			view.OnEnterClicked += onEnterClicked;
		}

		protected override void OnDispose()
		{
			view.OnStageSelected -= onStageSelected;
			view.OnEnterClicked -= onEnterClicked;
		}

		public override UniTask OnOpenAsync(CancellationToken ct)
		{
			_altar = Table_FieldAltar.Get(view.AltarId);
			if (_altar == null)
			{
				Debug.LogError($"[FieldAltarPopup] Table_FieldAltar.Get({view.AltarId}) == null");
				view.Close();
				return UniTask.CompletedTask;
			}

			view.SetName(Loc.Get(_altar.Name));
			Table_Currency.Row seal = Table_Currency.Get(_altar.ActivateCurrency);
			if (seal != null)
			{
				view.SetThumbnail(seal.Icon);
			}

			int open = FieldProgress.GetAltarOpenStage(_altar.ID);
			int max = FieldAltarRules.GetMaxStage(_altar.ID);
			view.RenderStatus(open.ToString() + " / " + max.ToString(), CurrencyManager.Instance.GetAmount(_altar.ActivateCurrency).ToString("N0"));
			view.SetRefreshTime(Loc.Format(Localization.Time_Second, Mathf.CeilToInt(_altar.TimeLimit)));

			buildStages(open);
			view.RenderStages(_slotData);
			return UniTask.CompletedTask;
		}

		// ── View 입력 ─────────────────────────────────────────────────

		private void onStageSelected(int stage)
		{
			_selectedStage = stage;
			Table_FieldAltarStage.Row row = FieldAltarRules.FindStage(_altar.ID, stage);
			view.SetReward(goalText(row));
			view.SetStageReward(rewardText(row));
			view.SetEnterInteractable(canStart(stage));
		}

		private void onEnterClicked()
		{
			if (_starting == true || canStart(_selectedStage) == false)
			{
				return;
			}

			startAsync(_selectedStage).Forget();
		}

		// 인장 차감과 판 발급은 FieldDirector 가 한다(로그인 상태면 서버) — 시작되면 팝업을 닫는다.
		private async UniTaskVoid startAsync(int stage)
		{
			if (FieldDirector.HasInstance == false)
			{
				return;
			}

			_starting = true;
			view.SetEnterInteractable(false);
			bool started = await FieldDirector.Instance.StartAltarAsync(_altar.ID, stage, view.GetDestroyToken());
			_starting = false;
			if (started == true)
			{
				view.Close();
				return;
			}

			view.SetEnterInteractable(canStart(_selectedStage));
		}

		// ── 판정 · 글자 ───────────────────────────────────────────────

		private bool canStart(int stage)
		{
			if (_altar == null || FieldProgress.CanStartAltar(_altar, stage) == false)
			{
				return false;
			}

			return CurrencyManager.Instance.GetAmount(_altar.ActivateCurrency) >= FieldAltarRules.SealCost;
		}

		private void buildStages(int open)
		{
			_stages.Clear();
			Dictionary<int, Table_FieldAltarStage.Row>.Enumerator e = Table_FieldAltarStage.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				if (e.Current.Value.AltarID == _altar.ID)
				{
					_stages.Add(e.Current.Value);
				}
			}

			_stages.Sort(compareStage);

			_slotData.Clear();
			for (int i = 0; i < _stages.Count; i++)
			{
				DungeonStageSlotData data;
				data.stage = _stages[i].Stage;
				if (data.stage < open)
				{
					data.state = DungeonStageState.Cleared;
				}
				else if (data.stage == open)
				{
					data.state = DungeonStageState.Current;
				}
				else
				{
					data.state = DungeonStageState.Locked;
				}

				_slotData.Add(data);
			}
		}

		private static int compareStage(Table_FieldAltarStage.Row a, Table_FieldAltarStage.Row b)
		{
			return a.Stage.CompareTo(b.Stage);
		}

		// 처치 방식에 따른 목표 — 학살 "30마리 처치", 정예 "정예 3마리 처치", 파괴 "봉인석 파괴"
		private string goalText(Table_FieldAltarStage.Row row)
		{
			if (row == null)
			{
				return string.Empty;
			}

			if (_altar.AltarType == FieldAltarType.Slaughter)
			{
				return Loc.Format(Localization.Altar_GoalKill, row.TargetCount);
			}

			if (_altar.AltarType == FieldAltarType.Elite)
			{
				return Loc.Format(Localization.Altar_GoalElite, row.TargetCount);
			}

			return Loc.Get(Localization.Altar_GoalDestroy);
		}

		// 단계 보상 그룹의 재화 · 아이템을 한 줄로 — 확정 지급이 아닌 항목은 "확률" 을 붙인다.
		private string rewardText(Table_FieldAltarStage.Row row)
		{
			_text.Clear();
			if (row == null)
			{
				return string.Empty;
			}

			IReadOnlyList<RewardTable.RewardEntry> entries = RewardTable.GetGroup(row.RewardGroupID);
			for (int i = 0; i < entries.Count; i++)
			{
				RewardTable.RewardEntry entry = entries[i];
				if (entry.isValid == false || entry.row.Chance <= 0f)
				{
					continue;
				}

				string name = entryName(entry);
				if (string.IsNullOrEmpty(name) == true)
				{
					continue;
				}

				if (_text.Length > 0)
				{
					_text.Append(" · ");
				}

				_text.Append(name);
				_text.Append(' ');
				_text.Append(countText(entry.row));
				if (entry.row.Chance < 1f)
				{
					_text.Append(' ').Append(Loc.Get(Localization.Altar_ChanceMark));
				}
			}

			if (_altar.AltarType == FieldAltarType.Slaughter && _text.Length > 0)
			{
				_text.Append('\n').Append(Loc.Get(Localization.Altar_OverKillNote));
			}

			return _text.ToString();
		}

		private static string entryName(RewardTable.RewardEntry entry)
		{
			if (entry.row.RewardType == RewardType.Currency)
			{
				Table_Currency.Row currency = Table_Currency.Get(entry.currency);
				return (currency != null) ? Loc.Get(currency.Name) : string.Empty;
			}

			if (entry.row.RewardType == RewardType.Item)
			{
				Table_Item.Row item = Table_Item.Get(entry.itemId);
				return (item != null) ? Loc.Get(item.Name) : string.Empty;
			}

			return Loc.Get(Localization.Common_Equipment);
		}

		private static string countText(Table_Reward.Row row)
		{
			if (row.MaxCount > row.MinCount)
			{
				return row.MinCount.ToString("N0") + "~" + row.MaxCount.ToString("N0");
			}

			return row.MinCount.ToString("N0");
		}
	}
}
