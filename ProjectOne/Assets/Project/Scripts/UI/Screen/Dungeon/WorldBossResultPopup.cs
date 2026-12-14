using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Reward;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 월드보스 결과창 표시 데이터. 문구는 팩토리에 모은다(ContinuePopupData 와 같은 관례).
	public struct WorldBossResultData
	{
		public string title;
		public string desc;
		public IReadOnlyList<GrantedReward> rewards;
		public bool canResummon;		// 처치했을 때만 재소환이 있다 (설계 6.3)

		public static WorldBossResultData ForVictory(IReadOnlyList<GrantedReward> rewards, bool firstKill)
		{
			WorldBossResultData data = new WorldBossResultData();
			data.title = Loc.Get(Localization.WorldBoss_Victory);
			data.desc = (firstKill == true) ? Loc.Get(Localization.WorldBoss_FirstKillDesc) : string.Empty;
			data.rewards = rewards;
			data.canResummon = true;
			return data;
		}

		// 서버가 처치로 인정하지 않았다(통신 실패 · 시간 검증 실패) — 보상 없이 끝난다.
		public static WorldBossResultData ForRejected()
		{
			WorldBossResultData data = new WorldBossResultData();
			data.title = Loc.Get(Localization.WorldBoss_SettleFailed);
			data.desc = Loc.Get(Localization.WorldBoss_SettleFailedDesc);
			return data;
		}

		public static WorldBossResultData ForDefeat()
		{
			WorldBossResultData data = new WorldBossResultData();
			data.title = Loc.Get(Localization.WorldBoss_Defeat);
			data.desc = Loc.Get(Localization.WorldBoss_DefeatDesc);
			return data;
		}

		public static WorldBossResultData ForTimeout()
		{
			WorldBossResultData data = new WorldBossResultData();
			data.title = Loc.Get(Localization.Common_TimeOver);
			data.desc = Loc.Get(Localization.WorldBoss_TimeoutDesc);
			return data;
		}
	}

	// 월드보스 결과창(UIPrefab_WorldBossResultPopup, 월드진행 설계 6.3). 레이아웃은 UIToolkit/Popups/Dungeon/WorldBossResultPopup.uxml.
	// 받은 보상을 아이템 칸으로 늘어놓고 [나가기] · [재소환] 을 고르게 한다. 재소환을 고르면 true.
	public class WorldBossResultPopup : ToolkitScreen
	{
		[SerializeField] private ItemGradeColorTable _gradeColors;	// 등급 색상 SO

		private readonly ToolkitIconLoader _icons = new ToolkitIconLoader();
		private Label _title;
		private Label _desc;
		private ScrollView _grid;
		private Button _resummon;
		private UniTaskCompletionSource<bool> _tcs;

		protected override void OnBind(VisualElement root)
		{
			_title = root.Q<Label>("title");
			_desc = root.Q<Label>("desc");
			_grid = root.Q<ScrollView>("grid");
			_grid.AddManipulator(new ScrollDragManipulator(_grid));
			_resummon = root.Q<Button>("resummon");

			root.Q<Button>("exit").clicked += onExitClicked;
			_resummon.clicked += onResummonClicked;
		}

		public override bool OnBackPressed()
		{
			return PressButton("exit");
		}

		protected override void OnDestroy()
		{
			_icons.ReleaseAll();
			base.OnDestroy();
		}

		public async UniTask<bool> ShowAsync(WorldBossResultData data, CancellationToken ct)
		{
			_title.text = data.title;
			_desc.text = data.desc;
			_desc.style.display = string.IsNullOrEmpty(data.desc) ? DisplayStyle.None : DisplayStyle.Flex;
			_resummon.style.display = (data.canResummon == true) ? DisplayStyle.Flex : DisplayStyle.None;

			CancellationToken cellCt = this.GetCancellationTokenOnDestroy();
			int count = (data.rewards != null) ? data.rewards.Count : 0;
			_grid.style.display = (count > 0) ? DisplayStyle.Flex : DisplayStyle.None;
			for (int i = 0; i < count; i++)
			{
				addCell(data.rewards[i], cellCt);
			}

			_tcs = new UniTaskCompletionSource<bool>();
			PlayPopupOpen();
			(bool canceled, bool resummon) = await _tcs.Task.AttachExternalCancellation(ct).SuppressCancellationThrow();
			return canceled == false && resummon == true;
		}

		private void addCell(GrantedReward reward, CancellationToken ct)
		{
			ItemCellView cell = new ItemCellView(_grid.contentContainer, _gradeColors, _icons);

			if (reward.type == RewardType.Currency)
			{
				cell.BindCurrencyAsync(reward.currency, reward.count, ct).Forget();
				return;
			}

			if (reward.equipment != null)
			{
				cell.BindEquipmentAsync(reward.equipment, false, ct).Forget();
				return;
			}

			cell.BindItemAsync(Table_Item.Get(reward.itemId), reward.count, ct).Forget();
			cell.SetCountText(reward.count.ToString());	// 보상은 1개도 수량을 적는다
		}

		private void onExitClicked()
		{
			if (_tcs != null)
			{
				_tcs.TrySetResult(false);
			}
		}

		private void onResummonClicked()
		{
			if (_tcs != null)
			{
				_tcs.TrySetResult(true);
			}
		}
	}
}
