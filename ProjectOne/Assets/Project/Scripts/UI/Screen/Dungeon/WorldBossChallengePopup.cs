using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Currency;
using ProjectOne.Field;
using ProjectOne.Shared;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 월드보스 배수 선택 창(UIPrefab_WorldBossChallengePopup, 월드진행 설계 6.1). 레이아웃은 UIToolkit/Popups/Dungeon/WorldBossChallengePopup.uxml.
	//
	// 쉬움 · 보통 · 어려움 칸에 배수 · 드는 소환석 · 보스 강화 정도를 보이고 고른 배수를 돌려준다(닫으면 0).
	// 무료 입장이 남았으면 소환석 수에서 1개를 뺀 값을 보인다. 소환석이 모자란 칸은 꺼진다.
	public class WorldBossChallengePopup : ToolkitScreen
	{
		private Label _name;
		private Label _free;
		private Label _stones;
		private VisualElement _levels;

		private readonly List<Table_WorldBossMultiplier.Row> _rows = new List<Table_WorldBossMultiplier.Row>(3);
		private UniTaskCompletionSource<int> _tcs;

		protected override void OnBind(VisualElement root)
		{
			_name = root.Q<Label>("name");
			_free = root.Q<Label>("free");
			_stones = root.Q<Label>("stones");
			_levels = root.Q("levels");

			root.Q<Button>("close").clicked += onCloseClicked;
			root.Q("dim").RegisterCallback<ClickEvent>(onDimClicked);
		}

		public async UniTask<int> ShowAsync(int bossId, CancellationToken ct)
		{
			bind(bossId);

			_tcs = new UniTaskCompletionSource<int>();
			PlayPopupOpen();
			(bool canceled, int multiplier) = await _tcs.Task.AttachExternalCancellation(ct).SuppressCancellationThrow();
			return (canceled == true) ? 0 : multiplier;
		}

		private void bind(int bossId)
		{
			Table_WorldBoss.Row boss = Table_WorldBoss.Get(bossId);
			_name.text = (boss != null) ? Loc.Get(boss.Name) : string.Empty;

			bool free = FieldProgress.IsWorldBossFree(bossId);
			int stones = CurrencyManager.Instance.GetAmount(EDT.Currency.WorldBossStone);
			_free.text = (free == true) ? Loc.Get(Localization.WorldBoss_FreeLeft) : Loc.Get(Localization.WorldBoss_FreeUsed);
			_free.EnableInClassList("wb-challenge__free--used", free == false);
			_stones.text = stones.ToString("N0");

			_rows.Clear();
			Dictionary<int, Table_WorldBossMultiplier.Row>.Enumerator e = Table_WorldBossMultiplier.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				_rows.Add(e.Current.Value);
			}

			_rows.Sort(compareRow);

			_levels.Clear();
			for (int i = 0; i < _rows.Count; i++)
			{
				addLevel(_rows[i], i, free, stones);
			}
		}

		// 칸 하나 — 난이도 · 배수 · 드는 소환석 · 보스 강화 정도. 난이도 색은 순서(쉬움 · 보통 · 어려움)로 정한다.
		private void addLevel(Table_WorldBossMultiplier.Row row, int index, bool free, int stones)
		{
			int cost = WorldBossRules.GetStoneCost(row, free);

			Button level = new Button();
			level.AddToClassList("btn");
			level.AddToClassList("wb-level");
			level.EnableInClassList("wb-level--normal", index == 1);
			level.EnableInClassList("wb-level--hard", index >= 2);
			level.userData = row.ID;
			level.RegisterCallback<ClickEvent>(onLevelClicked);
			_levels.Add(level);

			addLabel(level, "wb-level__name", Loc.Get(row.Name));
			addLabel(level, "wb-level__multiplier", Loc.Format(Localization.WorldBoss_Multiplier, row.ID));
			addLabel(level, "wb-level__cost", (cost > 0) ? Loc.Format(Localization.WorldBoss_StoneCost, cost) : Loc.Get(Localization.Common_Free));
			addLabel(level, "wb-level__rate", Loc.Format(Localization.WorldBoss_Rate, formatRate(row.HpRate), formatRate(row.AtkRate)));

			bool affordable = stones >= cost;
			level.SetEnabled(affordable);
			level.EnableInClassList("wb-level--locked", affordable == false);
		}

		private static void addLabel(VisualElement parent, string className, string text)
		{
			Label label = new Label(text);
			label.AddToClassList(className);
			label.pickingMode = PickingMode.Ignore;
			parent.Add(label);
		}

		// 1 · 1.25 · 2.5 · 4 — 필요한 자리까지만.
		private static string formatRate(float rate)
		{
			return rate.ToString("0.##");
		}

		private static int compareRow(Table_WorldBossMultiplier.Row a, Table_WorldBossMultiplier.Row b)
		{
			return a.ID.CompareTo(b.ID);
		}

		// ── 입력 ──────────────────────────────────────────────────────

		private void onLevelClicked(ClickEvent evt)
		{
			VisualElement target = evt.currentTarget as VisualElement;
			if (target == null || target.enabledSelf == false || (target.userData is int) == false)
			{
				return;
			}

			close((int)target.userData);
		}

		private void onCloseClicked()
		{
			close(0);
		}

		private void onDimClicked(ClickEvent evt)
		{
			close(0);
		}

		private void close(int multiplier)
		{
			if (_tcs != null)
			{
				_tcs.TrySetResult(multiplier);
			}
		}
	}
}
