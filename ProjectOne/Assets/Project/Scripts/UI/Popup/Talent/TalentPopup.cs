using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Network;

namespace ProjectOne.UI
{
	// 특성 화면(UIPrefab_TalentPopup, UI Toolkit). 레이아웃은 UIToolkit/Popups/Talent/TalentPopup.uxml.
	// 다섯 특성 목록에 포인트를 넣는다. 네비게이션 바까지 덮는다.
	// 닫을 때 바뀐 내용을 서버에 한 번 저장한다.
	public class TalentPopup : ToolkitScreen, IView
	{
		// 배경 별의 수
		private const int StarCount = 260;

		private readonly TalentPopupPresenter _presenter = new TalentPopupPresenter();
		private readonly ToolkitIconLoader _icons = new ToolkitIconLoader();

		private readonly List<TalentTraitRow> _traitRows = new List<TalentTraitRow>();

		private Label _pointTitle;
		private Label _pointValue;
		private Label _notice;
		private Button _reset;
		private UniTaskCompletionSource _tcs;

		public event Action<int> OnTraitAddRequested;
		public event Action OnResetRequested;

		protected override void OnBind(VisualElement root)
		{
			_pointTitle = root.Q<Label>("point-title");
			_pointValue = root.Q<Label>("point-value");
			_notice = root.Q<Label>("notice");
			_reset = root.Q<Button>("reset");

			root.Q("stars").generateVisualContent += drawStars;

			buildTraitRows(root, GetDestroyToken());

			_reset.clicked += onResetClicked;
			root.Q<Button>("close").clicked += Close;

			_presenter.Initialize(this);
		}

		private void buildTraitRows(VisualElement root, CancellationToken ct)
		{
			ScrollView list = root.Q<ScrollView>("trait-list");
			list.AddManipulator(new ScrollDragManipulator(list));

			Dictionary<int, Table_TalentTrait.Row>.Enumerator e = Table_TalentTrait.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				TalentTraitRow row = new TalentTraitRow(list, e.Current.Value, _icons, ct);
				row.OnAddClicked += onTraitAddClicked;
				_traitRows.Add(row);
			}
		}

		protected override void OnDestroy()
		{
			if (IsBound == true)
			{
				_presenter.Dispose();
			}

			_icons.ReleaseAll();
			base.OnDestroy();
		}

		public CancellationToken GetDestroyToken()
		{
			return this.GetCancellationTokenOnDestroy();
		}

		public async UniTask ShowAsync(CancellationToken ct)
		{
			_presenter.Show();
			PlayPopupOpen();

			_tcs = new UniTaskCompletionSource();
			await _tcs.Task.AttachExternalCancellation(ct).SuppressCancellationThrow();

			NetworkManager.Instance.FlushTalentIfDirty();
		}

		public void Close()
		{
			if (_tcs != null)
			{
				_tcs.TrySetResult();
			}
		}

		// ── 그리기 (Presenter 가 부른다) ─────────────────────────────────

		public IReadOnlyList<TalentTraitRow> TraitRows
		{
			get { return _traitRows; }
		}

		public void SetPoint(string title, int point)
		{
			_pointTitle.text = title;
			_pointValue.text = point.ToString("N0");
		}

		// 빈 문자열이면 숨긴다.
		public void SetNotice(string text)
		{
			_notice.text = text;
			_notice.style.display = (string.IsNullOrEmpty(text) == true) ? DisplayStyle.None : DisplayStyle.Flex;
		}

		public void SetResetEnabled(bool enabled)
		{
			_reset.SetEnabled(enabled);
		}

		// 배경 별
		private static void drawStars(MeshGenerationContext context)
		{
			Rect rect = context.visualElement.contentRect;
			Painter2D painter = context.painter2D;
			System.Random random = new System.Random(4);
			for (int i = 0; i < StarCount; i++)
			{
				float x = (float)random.NextDouble() * rect.width;
				float y = (float)random.NextDouble() * rect.height;
				float size = random.Next(1, 4) * 1.4f;
				painter.fillColor = (size > 2f) ? new Color(0.72f, 0.72f, 0.92f, 0.8f) : new Color(0.4f, 0.4f, 0.6f, 0.8f);
				painter.BeginPath();
				painter.MoveTo(new Vector2(x, y - size));
				painter.LineTo(new Vector2(x + size, y));
				painter.LineTo(new Vector2(x, y + size));
				painter.LineTo(new Vector2(x - size, y));
				painter.ClosePath();
				painter.Fill();
			}
		}

		// ── 입력 ──────────────────────────────────────────────────────

		private void onTraitAddClicked(int traitId)
		{
			if (OnTraitAddRequested != null) { OnTraitAddRequested.Invoke(traitId); }
		}

		private void onResetClicked()
		{
			if (OnResetRequested != null) { OnResetRequested.Invoke(); }
		}
	}
}
