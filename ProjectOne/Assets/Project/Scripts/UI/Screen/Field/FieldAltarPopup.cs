using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.UIElements;

namespace ProjectOne.UI
{
	// 제단 활성화 팝업의 View (월드진행 설계 10.6). UIManager.ShowFieldAltarPopupAsync 가 SetAltar 뒤 ShowAsync 로 닫힘을 기다린다.
	// 틀은 던전 단계 팝업(DungeonStagePopup)과 같고, 고른 단계의 보상 줄이 하나 더 있다. 판정은 FieldAltarPopupPresenter 가 한다.
	public class FieldAltarPopup : DungeonStagePopup
	{
		private readonly FieldAltarPopupPresenter _presenter = new FieldAltarPopupPresenter();

		private Label _stageReward;

		public int AltarId { get; private set; }

		// 열기 전에 어느 제단인지 정한다.
		public void SetAltar(int altarId)
		{
			AltarId = altarId;
		}

		public void SetStageReward(string text)
		{
			_stageReward.text = text;
		}

		protected override void BindContent(VisualElement root)
		{
			base.BindContent(root);
			_stageReward = root.Q<Label>("stage-reward");
		}

		protected override void InitializePresenter()
		{
			_presenter.Initialize(this);
		}

		protected override void DisposePresenter()
		{
			_presenter.Dispose();
		}

		protected override UniTask OpenPresenterAsync(CancellationToken ct)
		{
			return _presenter.OnOpenAsync(ct);
		}
	}
}
