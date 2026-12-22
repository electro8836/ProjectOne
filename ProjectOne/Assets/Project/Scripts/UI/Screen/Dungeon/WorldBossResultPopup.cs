using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Reward;
using ProjectOne.Localizing;
using ProjectOne.Utils;

namespace ProjectOne.UI
{
	// 결과창에서 고른 것 — 닫히거나 취소되면 Leave.
	public enum WorldBossResultChoice
	{
		Leave = 0,
		Portal,		// 마지막 사냥터로 나가서 포탈 화면을 연다
		Reopen,		// 같은 월드 · 옵션으로 바로 다시 연다
		Close		// 창만 닫고 보스 구역에 남는다 — 나가는 포탈에 다시 닿으면 또 뜬다
	}

	// 월드보스 결과창 표시 데이터. 문구는 팩토리에 모은다(ContinuePopupData 와 같은 관례).
	public struct WorldBossResultData
	{
		public string title;
		public string info;
		public string desc;
		public IReadOnlyList<GrantedReward> rewards;

		// 나가는 포탈에서 띄운 창 — [포탈 화면] 대신 [닫기] 를 둔다.
		public bool closable;

		// 처치 — 판 정보 줄: "걸린 시간 · 옵션 N개 · 하루 첫 처치 보상 / 그 뒤 처치 보상 · 새 기록!" + "처치 수 · 최고 연쇄" (균열 설계 8장).
		// elapsedMs 가 0 이면(로컬 판) 판 정보 줄을 비운다.
		public static WorldBossResultData ForVictory(IReadOnlyList<GrantedReward> rewards, bool firstKill, long elapsedMs, int optionCount, bool daily, bool newRecord, int kills, int bestChain)
		{
			WorldBossResultData data = new WorldBossResultData();
			data.title = Loc.Get(Localization.WorldBoss_Victory);
			data.desc = (firstKill == true) ? Loc.Get(Localization.WorldBoss_FirstKillDesc) : string.Empty;
			data.rewards = rewards;
			if (elapsedMs > 0)
			{
				string time = NumberFormat.ToClock((int)(elapsedMs / 1000));
				Localization kind = (daily == true) ? Localization.Rift_DailyReward : Localization.Rift_RepeatReward;
				Localization format = (newRecord == true) ? Localization.Rift_ResultInfoRecord : Localization.Rift_ResultInfo;
				data.info = Loc.Format(format, time, optionCount, Loc.Get(kind), kills, bestChain);
			}

			return data;
		}

		// 서버가 처치로 인정하지 않았다(통신 실패 · 시간 검증 실패) — 보상 없이 끝난다.
		public static WorldBossResultData ForRejected(int kills, int bestChain)
		{
			WorldBossResultData data = new WorldBossResultData();
			data.title = Loc.Get(Localization.WorldBoss_SettleFailed);
			data.desc = Loc.Get(Localization.WorldBoss_SettleFailedDesc);
			data.info = killsInfo(kills, bestChain);
			return data;
		}

		public static WorldBossResultData ForDefeat(int kills, int bestChain)
		{
			WorldBossResultData data = new WorldBossResultData();
			data.title = Loc.Get(Localization.WorldBoss_Defeat);
			data.desc = Loc.Get(Localization.WorldBoss_DefeatDesc);
			data.info = killsInfo(kills, bestChain);
			return data;
		}

		public static WorldBossResultData ForTimeout(int kills, int bestChain)
		{
			WorldBossResultData data = new WorldBossResultData();
			data.title = Loc.Get(Localization.Common_TimeOver);
			data.desc = Loc.Get(Localization.WorldBoss_TimeoutDesc);
			data.info = killsInfo(kills, bestChain);
			return data;
		}

		// 실패한 판도 통로 기록은 보인다. 통로를 지나지 않았으면(처치 0) 비운다.
		private static string killsInfo(int kills, int bestChain)
		{
			return (kills > 0) ? Loc.Format(Localization.Rift_ResultKills, kills, bestChain) : string.Empty;
		}
	}

	// 균열(월드보스) 결과창(UIPrefab_WorldBossResultPopup, 균열 설계 8장). 레이아웃은 UIToolkit/Popups/Dungeon/WorldBossResultPopup.uxml.
	// 판 정보와 이번 판 전리품을 늘어놓고 [나가기] · [포탈 화면] · [다시 열기] 를 고르게 한다. 처치 · 실패 모두 다시 열 수 있다.
	// 나가는 포탈에서 띄우면 [포탈 화면] 자리에 [닫기] 를 둔다.
	public class WorldBossResultPopup : ToolkitScreen
	{
		[SerializeField] private ItemGradeColorTable _gradeColors;	// 등급 색상 SO

		private readonly ToolkitIconLoader _icons = new ToolkitIconLoader();
		private Label _title;
		private Label _info;
		private Label _desc;
		private ScrollView _grid;
		private Button _portal;
		private Button _close;
		private bool _closable;	// 나가는 포탈에서 띄운 창 — 뒤로가기는 [닫기]
		private UniTaskCompletionSource<WorldBossResultChoice> _tcs;

		protected override void OnBind(VisualElement root)
		{
			_title = root.Q<Label>("title");
			_info = root.Q<Label>("info");
			_desc = root.Q<Label>("desc");
			_grid = root.Q<ScrollView>("grid");
			_grid.AddManipulator(new ScrollDragManipulator(_grid));
			root.Q<Button>("exit").clicked += onExitClicked;
			root.Q<Button>("reopen").clicked += onReopenClicked;
			_portal = root.Q<Button>("portal");
			_portal.clicked += onPortalClicked;
			_close = root.Q<Button>("close");
			_close.clicked += onCloseClicked;
		}

		public override bool OnBackPressed()
		{
			return PressButton((_closable == true) ? "close" : "exit");
		}

		protected override void OnDestroy()
		{
			_icons.ReleaseAll();
			base.OnDestroy();
		}

		public async UniTask<WorldBossResultChoice> ShowAsync(WorldBossResultData data, CancellationToken ct)
		{
			_title.text = data.title;
			_info.text = data.info;
			_info.style.display = string.IsNullOrEmpty(data.info) ? DisplayStyle.None : DisplayStyle.Flex;
			_desc.text = data.desc;
			_desc.style.display = string.IsNullOrEmpty(data.desc) ? DisplayStyle.None : DisplayStyle.Flex;
			_closable = data.closable;
			_portal.style.display = (data.closable == true) ? DisplayStyle.None : DisplayStyle.Flex;
			_close.style.display = (data.closable == true) ? DisplayStyle.Flex : DisplayStyle.None;

			CancellationToken cellCt = this.GetCancellationTokenOnDestroy();
			int count = (data.rewards != null) ? data.rewards.Count : 0;
			_grid.style.display = (count > 0) ? DisplayStyle.Flex : DisplayStyle.None;
			for (int i = 0; i < count; i++)
			{
				addCell(data.rewards[i], cellCt);
			}

			_tcs = new UniTaskCompletionSource<WorldBossResultChoice>();
			PlayPopupOpen();
			(bool canceled, WorldBossResultChoice choice) = await _tcs.Task.AttachExternalCancellation(ct).SuppressCancellationThrow();
			return (canceled == true) ? WorldBossResultChoice.Leave : choice;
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
			choose(WorldBossResultChoice.Leave);
		}

		private void onPortalClicked()
		{
			choose(WorldBossResultChoice.Portal);
		}

		private void onReopenClicked()
		{
			choose(WorldBossResultChoice.Reopen);
		}

		private void onCloseClicked()
		{
			choose(WorldBossResultChoice.Close);
		}

		private void choose(WorldBossResultChoice choice)
		{
			if (_tcs != null)
			{
				_tcs.TrySetResult(choice);
			}
		}
	}
}
