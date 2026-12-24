using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Event;
using ProjectOne.Field;
using ProjectOne.Map;
using ProjectOne.Mercenaries;
using ProjectOne.Network;
using ProjectOne.Shared;
using ProjectOne.UserData;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 작위 팝업 (UIPrefab_RankPopup, 작위 설계 4장). 레이아웃은 UIToolkit/Popups/Rank/RankPopup.uxml.
	// HUD 작위 버튼이 ShowPopupAsync 로 연다.
	//
	//   위    : 휘장(휘장 아이콘이 없는 동안 단계 숫자) · 작위 이름 · 이번 작위까지 누적 스탯
	//   가운데: 9단계 작위 줄 — 지난 작위 밝게 · 지금 작위 강조 · 남은 작위 흐리게. 최종 피해가 오르는 작위는 스탯을 강조
	//   아래  : 다음 승급 시험(다음 작위 · 오를 스탯 · 제한 시간) + [승급 시험]. 마지막 작위면 버튼 없이 안내만
	// 해금 전에도 열린다 — [승급 시험]만 미리보기형 잠금으로 막는다(퀘스트 설계 2.4).
	// [승급 시험]은 서버 런을 받은 뒤 시험 전투장으로 간다. 필드 밖이거나 조우 · 제단 판 중이면 들어가지 않는다.
	public sealed class RankPopup : UIPopup<NoResult, NoResult>
	{
		private const string CurrentClass = "rank-step--current";
		private const string FutureClass = "rank-step--future";
		private const string FinalDamageClass = "rank-step--final";

		private readonly List<KeyValuePair<EDT.Option, float>> _bonuses = new List<KeyValuePair<EDT.Option, float>>();

		private readonly List<VisualElement> _steps = new List<VisualElement>(9);

		private Label _badge;
		private Label _name;
		private Label _stats;
		private Label _trialTitle;
		private Label _trialSub;
		private Button _trialButton;
		private PreviewLock _preview;
		private bool _trialPending;

		protected override void OnBind(VisualElement root)
		{
			_badge = root.Q<Label>("badge");
			_name = root.Q<Label>("name");
			_stats = root.Q<Label>("stats");
			_trialTitle = root.Q<Label>("trial-title");
			_trialSub = root.Q<Label>("trial-sub");
			_trialButton = root.Q<Button>("trial-button");

			// 잠금 띠는 승급 시험 줄 바로 위에 끼운다.
			VisualElement trial = root.Q("trial");
			_preview = new PreviewLock(UnlockContent.Mercenary, trial.parent, trial.parent.IndexOf(trial));
			_preview.AddTarget(_trialButton);

			buildLadder(root.Q("ladder"));

			_trialButton.clicked += onTrialClicked;
			root.Q<Button>("close").clicked += onCloseClicked;
			root.Q("dim").RegisterCallback<ClickEvent>(onDimClicked);

			EventManager.Instance.Subscribe<MercenaryChangedEvent>(onMercenaryChanged);
			EventManager.Instance.Subscribe<ContentUnlockedEvent>(onContentUnlocked);
		}

		protected override void OnDestroy()
		{
			if (IsBound == true)
			{
				EventManager.Instance.Unsubscribe<MercenaryChangedEvent>(onMercenaryChanged);
				EventManager.Instance.Unsubscribe<ContentUnlockedEvent>(onContentUnlocked);
				_trialButton.clicked -= onTrialClicked;
			}

			base.OnDestroy();
		}

		protected override void OnShow(NoResult args)
		{
			refresh();
		}

		// 작위는 승급 시험 정산으로만 바뀐다.
		private void onMercenaryChanged(MercenaryChangedEvent e)
		{
			refresh();
		}

		private void onContentUnlocked(ContentUnlockedEvent e)
		{
			if (e.Content == UnlockContent.Mercenary)
			{
				refresh();
			}
		}

		// ── 작위 줄 ───────────────────────────────────────────────────

		// 테이블 순서대로 한 번 만든다.
		private void buildLadder(VisualElement ladder)
		{
			int rank = MercenaryRules.FirstRank;
			Table_MercenaryRank.Row row = Table_MercenaryRank.Get(rank);
			while (row != null)
			{
				VisualElement step = new VisualElement();
				step.AddToClassList("rank-step");
				step.pickingMode = PickingMode.Ignore;
				addLabel(step, "rank-step__no", rank.ToString());
				addLabel(step, "rank-step__name", Loc.Get(row.Name));
				addLabel(step, "rank-step__stats", formatRankStats(row));
				step.EnableInClassList(FinalDamageClass, row.Opt1_ID == EDT.Option.OPT_FINAL_DAMAGE_AMP_ADD || row.Opt2_ID == EDT.Option.OPT_FINAL_DAMAGE_AMP_ADD);

				ladder.Add(step);
				_steps.Add(step);
				rank++;
				row = Table_MercenaryRank.Get(rank);
			}
		}

		private static void addLabel(VisualElement parent, string className, string text)
		{
			Label label = new Label(text);
			label.AddToClassList(className);
			label.pickingMode = PickingMode.Ignore;
			parent.Add(label);
		}

		// ── 내용 ──────────────────────────────────────────────────────

		private void refresh()
		{
			_preview.Refresh();
			MercenaryBook book = Account.Instance.Mercenary;
			int rank = book.Rank;
			Table_MercenaryRank.Row row = book.Row;
			_badge.text = rank.ToString();
			_name.text = (row != null) ? Loc.Get(row.Name) : string.Empty;
			_stats.text = formatTotalStats(rank);

			for (int i = 0; i < _steps.Count; i++)
			{
				int stepRank = MercenaryRules.FirstRank + i;
				_steps[i].EnableInClassList(CurrentClass, stepRank == rank);
				_steps[i].EnableInClassList(FutureClass, stepRank > rank);
			}

			Table_MercenaryRank.Row next = book.NextRow;
			setVisible(_trialButton, next != null);
			if (next == null)
			{
				_trialTitle.text = Loc.Get(Localization.World_TopRank);
				_trialSub.text = string.Empty;
				return;
			}

			// 잠겼어도 눌러서 해금 조건을 볼 수 있다 — 모양은 잠금 표시가 정한다.
			_trialButton.SetEnabled(_trialPending == false);
			_trialTitle.text = Loc.Format(Localization.World_NextTrial, Loc.Get(next.Name));
			_trialSub.text = Loc.Format(Localization.World_TrialBonus, formatRankStats(next))
				+ formatTimeLimit(MercenaryRules.GetTrial(rank));
		}

		private static string formatTimeLimit(Table_MercenaryTrial.Row trial)
		{
			if (trial == null || trial.TimeLimit <= 0)
			{
				return string.Empty;
			}

			int minutes = trial.TimeLimit / 60;
			int seconds = trial.TimeLimit % 60;
			string time;
			if (seconds == 0)
			{
				time = Loc.Format(Localization.Time_Minute, minutes);
			}
			else
			{
				time = (minutes > 0) ? Loc.Format(Localization.Time_MinuteSecond, minutes, seconds) : Loc.Format(Localization.Time_Second, seconds);
			}

			return " · " + Loc.Format(Localization.World_TimeLimit, time);
		}

		// 이 작위까지 받은 스탯 합계. 시작 작위는 없다.
		private string formatTotalStats(int rank)
		{
			MercenaryRules.CollectBonuses(rank, _bonuses);
			string text = string.Empty;
			for (int i = 0; i < _bonuses.Count; i++)
			{
				text += ((i > 0) ? " · " : string.Empty) + formatRankOption(_bonuses[i].Key, _bonuses[i].Value);
			}

			return text;
		}

		// 그 작위에서 새로 오르는 스탯을 스탯 표시 형식(StatDetail.DisplayFormat)으로 잇는다.
		private static string formatRankStats(Table_MercenaryRank.Row row)
		{
			if (row == null)
			{
				return string.Empty;
			}

			string first = formatRankOption(row.Opt1_ID, row.Opt1_Val);
			string second = formatRankOption(row.Opt2_ID, row.Opt2_Val);
			return (second.Length > 0) ? first + " · " + second : first;
		}

		private static string formatRankOption(EDT.Option option, float value)
		{
			StatDetail detail;
			if (StatOptionText.TryGetStatDetail(option, out detail) == false)
			{
				return string.Empty;
			}

			return StatOptionText.FormatStat(detail, value, true);
		}

		private static void setVisible(VisualElement element, bool visible)
		{
			element.style.display = (visible == true) ? DisplayStyle.Flex : DisplayStyle.None;
		}

		// ── 승급 시험 ─────────────────────────────────────────────────

		private void onTrialClicked()
		{
			if (_trialPending == true || ContentLock.CheckOrNotify(UnlockContent.Mercenary) == false)
			{
				return;
			}

			if (FieldDirector.HasInstance == false || FieldDirector.Instance.CanLeave == false)
			{
				UIManager.Instance.ShowTooltipAsync(Loc.Get(Localization.World_TrialUnavailable), string.Empty, _trialButton, destroyCancellationToken).Forget();
				return;
			}

			_trialPending = true;
			_trialButton.SetEnabled(false);
			NetworkManager.Instance.RequestMercenaryTrialStart(Account.Instance.Mercenary.Rank, onTrialStarted);
		}

		// 팝업이 닫힌 뒤에 와도 입장은 진행한다.
		private void onTrialStarted(bool success, MercenaryTrialStartResponse data, string error)
		{
			_trialPending = false;
			if (success == false || data == null)
			{
				Debug.LogWarning($"[RankPopup] 승급 시험 입장 실패: {error}");
				if (this != null)
				{
					_trialButton.SetEnabled(true);
					UIManager.Instance.ShowTooltipAsync(Loc.Get(Localization.World_TrialUnavailable), string.Empty, _trialButton, destroyCancellationToken).Forget();
				}

				return;
			}

			MapNavigator.StartTrial(Account.Instance.Mercenary.Rank, data.runId);
			if (this != null)
			{
				Close(default);
			}
		}

		private void onCloseClicked()
		{
			Close(default);
		}

		private void onDimClicked(ClickEvent evt)
		{
			Close(default);
		}
	}
}
