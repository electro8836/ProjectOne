using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using EDT;
using ProjectOne.Event;
using ProjectOne.Shared;
using ProjectOne.Talents;
using ProjectOne.UserData;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 특성 화면 Presenter — 특성 줄 · 포인트를 TalentBook 에서 읽어 그리고, 점수 넣기 · 초기화를 넘긴다.
	public sealed class TalentPopupPresenter : Presenter<TalentPopup>
	{
		private int _shownLevel = -1;
		private int _shownPoint = -1;

		protected override void OnInitialize()
		{
			view.OnTraitAddRequested += onTraitAddRequested;
			view.OnResetRequested += onResetRequested;
			EventManager.Instance.Subscribe<TalentChangedEvent>(onTalentChanged);
			EventManager.Instance.Subscribe<CharacterExpChangeEvent>(onCharacterExpChanged);
		}

		protected override void OnDispose()
		{
			EventManager.Instance.Unsubscribe<TalentChangedEvent>(onTalentChanged);
			EventManager.Instance.Unsubscribe<CharacterExpChangeEvent>(onCharacterExpChanged);
			if (view != null)
			{
				view.OnTraitAddRequested -= onTraitAddRequested;
				view.OnResetRequested -= onResetRequested;
			}
		}

		public void Show()
		{
			refresh();
		}

		// ── 그리기 ────────────────────────────────────────────────────

		private void refresh()
		{
			TalentBook book = Account.Instance.Talent;
			_shownPoint = book.RemainPoint;
			_shownLevel = Account.Instance.Character.Level;
			refreshTraits(book);
			view.SetPoint("Lv." + _shownLevel + "\n" + Loc.Get(Localization.Talent_RemainPoint), _shownPoint);
			view.SetNotice((TalentBook.IsLocked == true) ? Loc.Get(Localization.Talent_LockedNotice) : string.Empty);
			view.SetResetEnabled(book.Dto.traits.Count > 0 && TalentBook.IsLocked == false);
		}

		private void refreshTraits(TalentBook book)
		{
			bool editable = TalentBook.IsLocked == false && _shownPoint > 0;
			IReadOnlyList<TalentTraitRow> rows = view.TraitRows;
			for (int i = 0; i < rows.Count; i++)
			{
				Table_TalentTrait.Row row = Table_TalentTrait.Get(rows[i].TraitId);
				int point = TalentRules.GetTraitPoint(book.Dto, row.ID);
				rows[i].Refresh(point, getTraitStat(row, point), editable == true && point < row.MaxPoint);
			}
		}

		private static string getTraitStat(Table_TalentTrait.Row row, int point)
		{
			StatDetail detail;
			if (StatOptionText.TryGetStatDetail(row.Opt_ID, out detail) == false)
			{
				return string.Empty;
			}

			return StatOptionText.FormatStat(detail, TalentRules.GetTraitValue(row, point), point == 0);
		}

		// ── 입력 ──────────────────────────────────────────────────────

		private void onTraitAddRequested(int traitId)
		{
			// 성공하면 TalentChangedEvent 가 다시 그린다.
			Account.Instance.Talent.TryAddPoint(traitId);
		}

		private void onResetRequested()
		{
			resetAsync(view.GetDestroyToken()).Forget();
		}

		private async UniTask resetAsync(CancellationToken ct)
		{
			CommonPopupData data;
			data.title = Loc.Get(Localization.Talent_ResetTitle);
			data.desc = Loc.Get(Localization.Talent_ResetDesc);
			data.button1Text = Loc.Get(Localization.Common_Cancel);
			data.button2Text = Loc.Get(Localization.Common_ResetAll);
			data.isDanger = true;

			(bool cancelled, CommonPopupResult result) = await UIManager.Instance.ShowCommonPopupAsync(data, ct).SuppressCancellationThrow();
			if (cancelled == true || result != CommonPopupResult.Button2)
			{
				return;
			}

			Account.Instance.Talent.TryResetTraits();
		}

		private void onTalentChanged(TalentChangedEvent e)
		{
			refresh();
		}

		// 사냥 중 레벨이나 포인트가 바뀌었을 때만 다시 그린다.
		private void onCharacterExpChanged(CharacterExpChangeEvent e)
		{
			if (Account.Instance.Talent.RemainPoint != _shownPoint || Account.Instance.Character.Level != _shownLevel)
			{
				refresh();
			}
		}
	}
}
