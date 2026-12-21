using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Event;
using ProjectOne.UserData;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 작위 버튼 (작위 설계 4장) — 히어로 정보 오른쪽. 휘장(아이콘이 없는 동안 단계 숫자)과 작위 이름을 보이고, 누르면 작위 팝업을 연다.
	// 작위는 승급 시험 정산으로만 바뀌므로 MercenaryChangedEvent 때만 다시 쓴다. 도전 가능 알림 점은 달지 않는다.
	public sealed class HudRankButton
	{
		private readonly Button _button;
		private readonly Label _number;
		private readonly Label _name;
		private readonly CancellationToken _ct;

		public HudRankButton(VisualElement root, CancellationToken ct)
		{
			_ct = ct;
			_button = root.Q<Button>("rank-button");
			_number = root.Q<Label>("rank-number");
			_name = root.Q<Label>("rank-name");
			_button.clicked += onClicked;

			EventManager.Instance.Subscribe<MercenaryChangedEvent>(onMercenaryChanged);
			refresh();
		}

		public void Dispose()
		{
			_button.clicked -= onClicked;
			EventManager.Instance.Unsubscribe<MercenaryChangedEvent>(onMercenaryChanged);
		}

		private void onMercenaryChanged(MercenaryChangedEvent e)
		{
			refresh();
		}

		private void refresh()
		{
			Table_MercenaryRank.Row row = Account.Instance.Mercenary.Row;
			_number.text = Account.Instance.Mercenary.Rank.ToString();
			_name.text = (row != null) ? Loc.Get(row.Name) : string.Empty;
		}

		private void onClicked()
		{
			UIManager.Instance.ShowPopupAsync<RankPopup, NoResult, NoResult>(UIPopupId.Rank, default, _ct).Forget();
		}
	}
}
