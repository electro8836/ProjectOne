using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 장비 트리 팝업(UIPrefab_CraftTreePopup, UI Toolkit). 레이아웃은 UIToolkit/Popups/CraftTree/CraftTreePopup.uxml.
	// 위: [무기 | 방어구 | 장신구] · 종류 탭, 아래: 1티어가 맨 아래인 트리. 칸을 누르면 그 옆에 말풍선 카드가 뜨고
	// 카드 밖을 누르면 닫힌다. [제작하러 가기] 로 닫으면 그 제작법 ID 를 돌려준다. 무엇을 보일지는 CraftTreePopupPresenter 가 정한다.
	public class CraftTreePopup : ToolkitScreen, IView
	{
		[SerializeField] private ItemGradeColorTable _gradeColors;

		// 칸 크기(USS .tree-node · .item-cell 과 같다)와 배치 여백
		private const float NodeWidth = 150f;
		private const float CellSize = 130f;
		private const float NameHeight = 44f;
		private const float LabelWidth = 110f;
		private const float PadTop = 90f;
		private const float PadBottom = 110f;
		private const float CardWidth = 560f;
		private const float CardGap = 14f;

		private static readonly Color LineColor = new Color(0.29f, 0.27f, 0.44f, 1f);	// #4A4570
		private static readonly Color PathColor = new Color(0.72f, 0.66f, 1f, 1f);		// #B8A8FF

		private const string SEG_ON = "tree-seg__item--on";
		private const string KIND_ON = "tree-kind--on";
		private const string CARD_SHOWN = "tree-card--shown";

		public event Action<int> OnGroupClicked;
		public event Action<int> OnKindClicked;
		public event Action<int> OnNodeClicked;
		public event Action OnInfoClicked;
		public event Action OnGoClicked;

		private sealed class NodeView
		{
			public VisualElement root;
			public ItemCellView cell;
			public Label name;
		}

		private sealed class MatView
		{
			public VisualElement root;
			public ItemCellView cell;
			public Label name;
		}

		private readonly CraftTreePopupPresenter _presenter = new CraftTreePopupPresenter();
		private readonly ToolkitIconLoader _icons = new ToolkitIconLoader();
		private readonly List<Button> _groups = new List<Button>();
		private readonly List<Button> _kinds = new List<Button>();
		private readonly List<NodeView> _nodes = new List<NodeView>();
		private readonly List<VisualElement> _rows = new List<VisualElement>();
		private readonly List<MatView> _mats = new List<MatView>();
		private readonly List<UniTask> _bindTasks = new List<UniTask>();

		private VisualElement _kindBar;
		private VisualElement _area;
		private VisualElement _lineLayer;
		private VisualElement _nodeLayer;
		private VisualElement _card;
		private Label _cardName;
		private Label _cardTier;
		private Label _cardEffect;
		private VisualElement _cardMats;

		// 지금 그린 트리 — 좌표 계산은 영역 크기가 정해질 때마다 다시 한다
		private IReadOnlyList<CraftTreeNodeData> _data;
		private int _maxTier;
		private int _leafCount;
		private int _selected = -1;
		private bool _nodeTapped;

		private int _resultRecipeId;
		private UniTaskCompletionSource _tcs;

		protected override void OnBind(VisualElement root)
		{
			for (int i = 0; i < CraftTreePopupPresenter.GroupCount; i++)
			{
				Button group = root.Q<Button>("group-" + i);
				group.userData = i;
				group.RegisterCallback<ClickEvent>(onGroupButtonClicked);
				_groups.Add(group);
			}

			_kindBar = root.Q("kinds");
			_area = root.Q("tree");
			_lineLayer = root.Q("tree-lines");
			_nodeLayer = root.Q("tree-nodes");
			_card = root.Q("card");
			_cardName = root.Q<Label>("card-name");
			_cardTier = root.Q<Label>("card-tier");
			_cardEffect = root.Q<Label>("card-effect");
			_cardMats = root.Q("card-mats");

			_lineLayer.generateVisualContent += onDrawLines;
			_area.RegisterCallback<GeometryChangedEvent>(onAreaGeometryChanged);
			_area.RegisterCallback<ClickEvent>(onAreaClicked);
			_card.RegisterCallback<GeometryChangedEvent>(onCardGeometryChanged);

			root.Q<Button>("card-info").clicked += onInfoButtonClicked;
			root.Q<Button>("card-go").clicked += onGoButtonClicked;
			root.Q<Button>("close").clicked += Close;
			root.Q("dim").RegisterCallback<ClickEvent>(onDimClicked);

			_presenter.Initialize(this);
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

		// 뒤로가기 — 카드가 떠 있으면 카드만 닫고, 아니면 팝업을 닫는다
		public override bool OnBackPressed()
		{
			if (_card != null && _card.ClassListContains(CARD_SHOWN) == true)
			{
				HideCard();
				SetSelected(-1);
				return true;
			}

			return PressButton("close");
		}

		public CancellationToken GetDestroyToken()
		{
			return this.GetCancellationTokenOnDestroy();
		}

		// 닫힐 때까지 기다린다. [제작하러 가기] 로 닫히면 그 제작법 ID, 그냥 닫으면 0.
		// startItemId 가 있으면 그 장비가 있는 트리를 먼저 보이고 그 칸을 고른다.
		public async UniTask<int> ShowAsync(int startItemId, CancellationToken ct)
		{
			// 트리를 채우는 동안 누른 닫기도 받도록 먼저 만든다
			_resultRecipeId = 0;
			_tcs = new UniTaskCompletionSource();
			await _presenter.ShowAsync(startItemId, ct);
			PlayPopupOpen();

			await _tcs.Task.AttachExternalCancellation(ct).SuppressCancellationThrow();
			return _resultRecipeId;
		}

		public void Close()
		{
			if (_tcs != null)
			{
				_tcs.TrySetResult();
			}
		}

		public void CloseWithRecipe(int recipeId)
		{
			_resultRecipeId = recipeId;
			Close();
		}

		// ── 탭 ────────────────────────────────────────────────────────

		public void SetTabs(int group, IReadOnlyList<Localization> kinds, int kind)
		{
			for (int i = 0; i < _groups.Count; i++)
			{
				_groups[i].EnableInClassList(SEG_ON, i == group);
			}

			for (int i = 0; i < kinds.Count; i++)
			{
				Button button;
				if (i < _kinds.Count)
				{
					button = _kinds[i];
				}
				else
				{
					button = new Button();
					button.AddToClassList("tree-kind");
					button.userData = i;
					button.RegisterCallback<ClickEvent>(onKindButtonClicked);
					_kindBar.Add(button);
					_kinds.Add(button);
				}

				button.text = Loc.Get(kinds[i]);
				button.style.display = DisplayStyle.Flex;
				button.EnableInClassList(KIND_ON, i == kind);
			}

			for (int i = kinds.Count; i < _kinds.Count; i++)
			{
				_kinds[i].style.display = DisplayStyle.None;
			}
		}

		// ── 트리 ──────────────────────────────────────────────────────

		public async UniTask RenderTreeAsync(IReadOnlyList<CraftTreeNodeData> data, int maxTier, int leafCount, CancellationToken ct)
		{
			_data = data;
			_maxTier = Mathf.Max(maxTier, 2);
			_leafCount = Mathf.Max(leafCount, 1);
			_selected = -1;
			HideCard();

			ensureRows(_maxTier);

			_bindTasks.Clear();
			for (int i = 0; i < data.Count; i++)
			{
				NodeView node = getOrCreateNode(i);
				node.root.style.display = DisplayStyle.Flex;
				applyState(node, data[i].state, false);
				node.name.text = data[i].name;
				// 바인딩이 잠금 표시를 지운다 — 바인딩 뒤에 건다
				_bindTasks.Add(node.cell.BindItemAsync(Table_Item.Get(data[i].itemId), 1, ct));
				node.cell.SetLocked(data[i].state == CraftTreeNodeState.Locked);
			}

			for (int i = data.Count; i < _nodes.Count; i++)
			{
				_nodes[i].root.style.display = DisplayStyle.None;
			}

			layout();
			await UniTask.WhenAll(_bindTasks).SuppressCancellationThrow();
		}

		// 고른 칸 표시(금색 테두리 · 이어지는 선 밝게). -1 이면 고르지 않음.
		public void SetSelected(int index)
		{
			_selected = index;
			if (_data == null)
			{
				return;
			}

			for (int i = 0; i < _data.Count; i++)
			{
				applyState(_nodes[i], _data[i].state, i == index);
			}

			_lineLayer.MarkDirtyRepaint();
			placeCard();
		}

		// ── 카드 ──────────────────────────────────────────────────────

		public async UniTask ShowCardAsync(CraftTreeCardData data, CancellationToken ct)
		{
			_cardName.text = data.name;
			_cardTier.text = data.tierText;
			_cardEffect.text = data.effect;
			_cardEffect.style.display = string.IsNullOrEmpty(data.effect) ? DisplayStyle.None : DisplayStyle.Flex;

			_bindTasks.Clear();
			for (int i = 0; i < data.mats.Count; i++)
			{
				CraftTreeMatData mat = data.mats[i];
				MatView view = getOrCreateMat(i);
				view.root.style.display = DisplayStyle.Flex;
				view.root.EnableInClassList("tree-mat--short", mat.shortage);
				view.name.text = mat.name;
				// 바인딩이 개수 글자를 지운다 — 바인딩 뒤에 보유 / 필요를 적는다
				_bindTasks.Add(view.cell.BindItemAsync(Table_Item.Get(mat.itemId), 1, ct));
				view.cell.SetCountText(mat.countText);
			}

			for (int i = data.mats.Count; i < _mats.Count; i++)
			{
				_mats[i].root.style.display = DisplayStyle.None;
			}

			_card.AddToClassList(CARD_SHOWN);
			placeCard();
			await UniTask.WhenAll(_bindTasks).SuppressCancellationThrow();
		}

		public void HideCard()
		{
			_card.RemoveFromClassList(CARD_SHOWN);
		}

		// ── 내부: 배치 ────────────────────────────────────────────────

		private void ensureRows(int maxTier)
		{
			while (_rows.Count < maxTier)
			{
				VisualElement row = new VisualElement();
				row.AddToClassList("tree-row");
				row.pickingMode = PickingMode.Ignore;
				Label label = new Label();
				label.AddToClassList("tree-row__label");
				label.pickingMode = PickingMode.Ignore;
				row.Add(label);
				_area.Insert(0, row);
				_rows.Add(row);
			}

			for (int i = 0; i < _rows.Count; i++)
			{
				bool shown = i < maxTier;
				_rows[i].style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
				((Label)_rows[i][0]).text = Loc.Format(Localization.Common_Tier, i + 1);
			}
		}

		private void onAreaGeometryChanged(GeometryChangedEvent evt)
		{
			layout();
		}

		private void layout()
		{
			float width = _area.resolvedStyle.width;
			if (_data == null || float.IsNaN(width) == true || width <= 0f)
			{
				return;
			}

			for (int i = 0; i < _maxTier && i < _rows.Count; i++)
			{
				_rows[i].style.top = rowY(i + 1);
			}

			for (int i = 0; i < _data.Count; i++)
			{
				Vector2 center = nodeCenter(i);
				_nodes[i].root.style.left = center.x - NodeWidth * 0.5f;
				_nodes[i].root.style.top = center.y - CellSize * 0.5f;
			}

			_lineLayer.MarkDirtyRepaint();
			placeCard();
		}

		private float rowY(int tier)
		{
			float height = _area.resolvedStyle.height;
			float step = (height - PadTop - PadBottom) / (_maxTier - 1);
			return PadTop + (_maxTier - tier) * step;
		}

		private Vector2 nodeCenter(int index)
		{
			float width = _area.resolvedStyle.width - LabelWidth;
			float x = LabelWidth + (_data[index].column + 0.5f) * width / _leafCount;
			return new Vector2(x, rowY(_data[index].tier));
		}

		private void placeCard()
		{
			if (_selected < 0 || _data == null || _card.ClassListContains(CARD_SHOWN) == false)
			{
				return;
			}

			float width = _area.resolvedStyle.width;
			float height = _area.resolvedStyle.height;
			Vector2 center = nodeCenter(_selected);

			float left = (center.x < width * 0.5f) ? center.x + NodeWidth * 0.5f + CardGap : center.x - NodeWidth * 0.5f - CardGap - CardWidth;
			left = Mathf.Clamp(left, 0f, Mathf.Max(0f, width - CardWidth));

			float cardHeight = _card.resolvedStyle.height;
			if (float.IsNaN(cardHeight) == true)
			{
				cardHeight = 0f;
			}

			float top = Mathf.Clamp(center.y - CellSize, 0f, Mathf.Max(0f, height - cardHeight));
			_card.style.left = left;
			_card.style.top = top;
		}

		private void onCardGeometryChanged(GeometryChangedEvent evt)
		{
			placeCard();
		}

		// 부모 칸 위 → 두 줄 사이 → 자식 칸 이름 아래로 꺾은 선. 고른 칸까지 이어지는 선은 밝게.
		private void onDrawLines(MeshGenerationContext context)
		{
			if (_data == null || float.IsNaN(_area.resolvedStyle.width) == true)
			{
				return;
			}

			Painter2D painter = context.painter2D;
			painter.lineJoin = LineJoin.Round;
			for (int pass = 0; pass < 2; pass++)
			{
				for (int i = 0; i < _data.Count; i++)
				{
					int parent = _data[i].parent;
					if (parent < 0)
					{
						continue;
					}

					bool onPath = isOnSelectedPath(i);
					if ((pass == 1) != onPath)
					{
						continue;
					}

					Vector2 from = nodeCenter(parent);
					Vector2 to = nodeCenter(i);
					float startY = from.y - CellSize * 0.5f;
					float endY = to.y + CellSize * 0.5f + NameHeight;
					float midY = (startY + endY) * 0.5f;

					painter.strokeColor = onPath ? PathColor : LineColor;
					painter.lineWidth = onPath ? 7f : 5f;
					painter.BeginPath();
					painter.MoveTo(new Vector2(from.x, startY));
					painter.LineTo(new Vector2(from.x, midY));
					painter.LineTo(new Vector2(to.x, midY));
					painter.LineTo(new Vector2(to.x, endY));
					painter.Stroke();
				}
			}
		}

		// i 가 고른 칸이거나 그 조상이면 i 와 부모를 잇는 선이 고른 칸까지 이어진다
		private bool isOnSelectedPath(int index)
		{
			int cursor = _selected;
			while (cursor >= 0)
			{
				if (cursor == index)
				{
					return true;
				}

				cursor = _data[cursor].parent;
			}

			return false;
		}

		private static void applyState(NodeView node, CraftTreeNodeState state, bool selected)
		{
			node.root.EnableInClassList("tree-node--owned", state == CraftTreeNodeState.Owned);
			node.root.EnableInClassList("tree-node--ready", state == CraftTreeNodeState.Ready);
			node.root.EnableInClassList("tree-node--locked", state == CraftTreeNodeState.Locked);
			node.root.EnableInClassList("tree-node--selected", selected);
		}

		private NodeView getOrCreateNode(int index)
		{
			if (index < _nodes.Count)
			{
				return _nodes[index];
			}

			NodeView node = new NodeView();
			node.root = new VisualElement();
			node.root.AddToClassList("tree-node");
			node.root.pickingMode = PickingMode.Ignore;
			node.cell = new ItemCellView(node.root, _gradeColors, _icons);
			node.cell.Tag = index;
			node.cell.OnClicked += onNodeCellClicked;

			VisualElement check = new VisualElement();
			check.AddToClassList("tree-node__check");
			check.pickingMode = PickingMode.Ignore;
			node.root.Add(check);

			node.name = new Label();
			node.name.AddToClassList("tree-node__name");
			node.name.pickingMode = PickingMode.Ignore;
			node.root.Add(node.name);

			_nodeLayer.Add(node.root);
			_nodes.Add(node);
			return node;
		}

		private MatView getOrCreateMat(int index)
		{
			if (index < _mats.Count)
			{
				return _mats[index];
			}

			MatView mat = new MatView();
			mat.root = new VisualElement();
			mat.root.AddToClassList("tree-mat");
			mat.cell = new ItemCellView(mat.root, _gradeColors, _icons);
			mat.cell.Root.pickingMode = PickingMode.Ignore;
			mat.name = new Label();
			mat.name.AddToClassList("tree-mat__name");
			mat.name.pickingMode = PickingMode.Ignore;
			mat.root.Add(mat.name);
			_cardMats.Add(mat.root);
			_mats.Add(mat);
			return mat;
		}

		// ── 내부: 입력 ────────────────────────────────────────────────

		private void onGroupButtonClicked(ClickEvent evt)
		{
			VisualElement target = evt.currentTarget as VisualElement;
			if (target != null && OnGroupClicked != null)
			{
				OnGroupClicked.Invoke((int)target.userData);
			}
		}

		private void onKindButtonClicked(ClickEvent evt)
		{
			VisualElement target = evt.currentTarget as VisualElement;
			if (target != null && OnKindClicked != null)
			{
				OnKindClicked.Invoke((int)target.userData);
			}
		}

		private void onNodeCellClicked(ItemCellView sender, long uid, int itemId)
		{
			_nodeTapped = true;
			if (OnNodeClicked != null)
			{
				OnNodeClicked.Invoke((int)sender.Tag);
			}
		}

		// 카드 · 칸 밖을 누르면 카드를 닫는다. 칸 클릭은 같은 클릭이 영역까지 올라오므로 표시로 거른다.
		private void onAreaClicked(ClickEvent evt)
		{
			if (_nodeTapped == true)
			{
				_nodeTapped = false;
				return;
			}

			VisualElement target = evt.target as VisualElement;
			if (target != null && (target == _card || _card.Contains(target) == true))
			{
				return;
			}

			HideCard();
			SetSelected(-1);
		}

		private void onInfoButtonClicked()
		{
			if (OnInfoClicked != null)
			{
				OnInfoClicked.Invoke();
			}
		}

		private void onGoButtonClicked()
		{
			if (OnGoClicked != null)
			{
				OnGoClicked.Invoke();
			}
		}

		private void onDimClicked(ClickEvent evt)
		{
			Close();
		}
	}
}
