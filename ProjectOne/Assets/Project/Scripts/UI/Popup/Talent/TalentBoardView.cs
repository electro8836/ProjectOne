using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using EDT;
using ProjectOne.Shared;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 재능 보드 하나(공용 또는 각인)를 별자리처럼 그린다 — 노드 · 연결선 · 방향 이름, 끌어서 이동, 핀치 · 휠 확대.
	// 노드 위치는 테이블 좌표(칸 단위, y 위쪽)다. 상태는 Presenter 가 SetState 로 넣고, 바뀐 것만 다시 그린다.
	public sealed class TalentBoardView
	{
		private const float TapThreshold = 14f;		// 이보다 덜 움직이면 탭
		private const float TapMargin = 10f;		// 노드 둘레로 더 받아 주는 거리
		private const float EdgePadding = 90f;		// 보드 끝에서 요소 가장자리까지 남기는 여백
		private const float MaxZoom = 1.6f;
		private const float WheelZoomStep = 1.12f;
		private const int StarCount = 260;

		private static readonly Color LineColor = new Color32(72, 66, 112, 255);
		private static readonly Color LineExcludedColor = new Color32(36, 33, 54, 255);
		private static readonly Color LockedBorder = new Color32(84, 76, 126, 255);
		private static readonly Color LockedFill = new Color32(32, 28, 52, 255);
		private static readonly Color ExcludedBorder = new Color32(46, 43, 62, 255);
		private static readonly Color ExcludedFill = new Color32(20, 19, 28, 255);
		private static readonly Color AvailableFill = new Color32(42, 37, 74, 255);
		private static readonly Color CenterColor = new Color32(156, 124, 255, 255);
		private static readonly Color SelectedColor = new Color32(255, 230, 90, 255);

		private sealed class NodeView
		{
			public Table_TalentNode.Row row;
			public VisualElement root;
			public VisualElement icon;
			public Label name;
			public Vector2 position;		// 중앙 기준 px (y 아래쪽)
			public float size;
			public Color color;
			public TalentNodeState state;
			public bool selected;
		}

		private readonly VisualElement _viewport;
		private readonly VisualElement _content;
		private readonly VisualElement _lines;
		private readonly float _unit;
		private readonly Vector2 _extent;			// 중앙에서 가장 먼 노드까지 (px)
		private readonly List<NodeView> _nodes = new List<NodeView>();
		private readonly Dictionary<int, NodeView> _nodeById = new Dictionary<int, NodeView>();

		private Vector2 _pan;
		private float _zoom = 1f;

		// 누르고 있는 손가락. 둘이면 핀치다.
		private int _pointerA = PointerId.invalidPointerId;
		private int _pointerB = PointerId.invalidPointerId;
		private Vector2 _positionA;
		private Vector2 _positionB;
		private Vector2 _downPosition;
		private bool _dragging;

		public event Action<int> OnNodeTapped;

		public TalentBoardView(VisualElement viewport, TalentBoard board, float unit, ToolkitIconLoader icons, CancellationToken ct)
		{
			_viewport = viewport;
			_unit = unit;

			List<Table_TalentNode.Row> rows = new List<Table_TalentNode.Row>();
			Dictionary<int, Table_TalentNode.Row>.Enumerator e = Table_TalentNode.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_TalentNode.Row row = e.Current.Value;
				if (row.Board == board)
				{
					rows.Add(row);
					Vector2 position = toPixel(new Vector2(row.PosX, row.PosY));
					_extent = Vector2.Max(_extent, new Vector2(Mathf.Abs(position.x), Mathf.Abs(position.y)));
				}
			}

			// 보드 중앙이 화면 가운데에 오게 놓는다 — 이동 · 확대는 이 요소의 transform 만 바꾼다.
			Vector2 half = _extent + new Vector2(EdgePadding, EdgePadding);
			_content = new VisualElement();
			_content.AddToClassList("talent-board");
			_content.usageHints = UsageHints.GroupTransform;
			_content.pickingMode = PickingMode.Ignore;
			_content.style.width = half.x * 2f;
			_content.style.height = half.y * 2f;
			_content.style.marginLeft = -half.x;
			_content.style.marginTop = -half.y;
			_viewport.Add(_content);

			_lines = new VisualElement();
			_lines.AddToClassList("talent-board__lines");
			_lines.pickingMode = PickingMode.Ignore;
			_lines.generateVisualContent += onDrawLines;
			_content.Add(_lines);

			if (board == TalentBoard.Engrave)
			{
				addEngraveLabels();
				addEngraveCenter();
			}
			else
			{
				addDirectionLabels();
			}

			for (int i = 0; i < rows.Count; i++)
			{
				addNode(rows[i], icons, ct);
			}

			_viewport.RegisterCallback<PointerDownEvent>(onPointerDown);
			_viewport.RegisterCallback<PointerMoveEvent>(onPointerMove);
			_viewport.RegisterCallback<PointerUpEvent>(onPointerUp);
			_viewport.RegisterCallback<PointerCaptureOutEvent>(onPointerCaptureOut);
			_viewport.RegisterCallback<WheelEvent>(onWheel);
		}

		// 배경 별 — 보드와 함께 움직이지 않는다.
		public static void DrawStars(MeshGenerationContext context)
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

		public static Color GetNodeColor(Table_TalentNode.Row row)
		{
			return (row.Board == TalentBoard.Engrave) ? getLineColor(row.Line) : getDirectionColor(row.Direction);
		}

		private static Color getDirectionColor(TalentDirection direction)
		{
			switch (direction)
			{
				case TalentDirection.Destruction:
					return new Color32(235, 92, 84, 255);
				case TalentDirection.Fortitude:
					return new Color32(92, 190, 120, 255);
				case TalentDirection.Gale:
					return new Color32(86, 170, 240, 255);
				case TalentDirection.Harvest:
					return new Color32(242, 190, 74, 255);
				default:
					return CenterColor;
			}
		}

		private static Color getLineColor(EngraveLine line)
		{
			switch (line)
			{
				case EngraveLine.Champion:
					return new Color32(240, 110, 70, 255);
				case EngraveLine.Sage:
					return new Color32(110, 140, 255, 255);
				case EngraveLine.Shadow:
					return new Color32(170, 100, 235, 255);
				case EngraveLine.Overlord:
					return new Color32(222, 170, 70, 255);
				default:
					return CenterColor;
			}
		}

		// ── 상태 ──────────────────────────────────────────────────────

		public void SetState(int nodeId, TalentNodeState state)
		{
			NodeView node;
			if (_nodeById.TryGetValue(nodeId, out node) == false || node.state == state)
			{
				return;
			}

			node.state = state;
			applyState(node);
			_lines.MarkDirtyRepaint();
		}

		public void SetSelected(int nodeId)
		{
			for (int i = 0; i < _nodes.Count; i++)
			{
				bool selected = _nodes[i].row.ID == nodeId;
				if (_nodes[i].selected != selected)
				{
					_nodes[i].selected = selected;
					_nodes[i].root.MarkDirtyRepaint();
				}
			}
		}

		public void SetVisible(bool visible)
		{
			_viewport.style.display = (visible == true) ? DisplayStyle.Flex : DisplayStyle.None;
		}

		public void ResetView()
		{
			_pan = Vector2.zero;
			_zoom = 1f;
			applyTransform();
		}

		// ── 만들기 ────────────────────────────────────────────────────

		private Vector2 toPixel(Vector2 cell)
		{
			return new Vector2(cell.x, -cell.y) * _unit;
		}

		private void addNode(Table_TalentNode.Row row, ToolkitIconLoader icons, CancellationToken ct)
		{
			NodeView node = new NodeView();
			node.row = row;
			node.position = toPixel(new Vector2(row.PosX, row.PosY));
			node.size = getSize(row.NodeType);
			node.color = GetNodeColor(row);
			node.state = TalentNodeState.Locked;

			node.root = new VisualElement();
			node.root.AddToClassList("talent-node");
			node.root.pickingMode = PickingMode.Ignore;
			node.root.userData = node;
			node.root.generateVisualContent += onDrawNode;
			place(node.root, node.position, node.size);

			if (string.IsNullOrEmpty(row.Icon) == false)
			{
				node.icon = new VisualElement();
				node.icon.AddToClassList("talent-node__icon");
				node.icon.pickingMode = PickingMode.Ignore;
				node.icon.style.width = node.size * 0.6f;
				node.icon.style.height = node.size * 0.6f;
				node.root.Add(node.icon);
				icons.SetAsync(node.icon, row.Icon, ct).Forget();
			}
			else
			{
				addText(node.root, "talent-node__start", Loc.Get(row.Name));
			}

			// 각인 노드는 수가 적어 이름을 바로 보여준다.
			if (row.Board == TalentBoard.Engrave)
			{
				node.name = addText(node.root, "talent-node__name", Loc.Get(row.Name));
			}

			_content.Add(node.root);
			_nodes.Add(node);
			_nodeById.Add(row.ID, node);
			applyState(node);
		}

		// 각인 보드의 중앙 — 테이블에 없는 장식이다. 네 계열이 여기서 갈라진다.
		private void addEngraveCenter()
		{
			VisualElement center = new VisualElement();
			center.AddToClassList("talent-node");
			center.pickingMode = PickingMode.Ignore;
			center.generateVisualContent += onDrawCenter;
			place(center, Vector2.zero, 120f);
			addText(center, "talent-node__start", Loc.Get(Localization.Common_Engrave));
			_content.Add(center);
		}

		private void addDirectionLabels()
		{
			float glow = _extent.y * 1.3f;
			addZone(Loc.Get(Localization.Talent_Destruction), new Vector2(2.3f, 3.5f), new Vector2(0f, 7f), glow, getDirectionColor(TalentDirection.Destruction));
			addZone(Loc.Get(Localization.Talent_Fortitude), new Vector2(3.5f, -2.3f), new Vector2(7f, 0f), glow, getDirectionColor(TalentDirection.Fortitude));
			addZone(Loc.Get(Localization.Talent_Gale), new Vector2(-2.3f, -3.5f), new Vector2(0f, -7f), glow, getDirectionColor(TalentDirection.Gale));
			addZone(Loc.Get(Localization.Talent_Harvest), new Vector2(-3.5f, 2.3f), new Vector2(-7f, 0f), glow, getDirectionColor(TalentDirection.Harvest));
		}

		private void addEngraveLabels()
		{
			float glow = _extent.y * 1.5f;
			addZone(Loc.Get(Localization.Engrave_Champion), new Vector2(0f, 3.2f), new Vector2(0f, 2.3f), glow, getLineColor(EngraveLine.Champion));
			addZone(Loc.Get(Localization.Engrave_Sage), new Vector2(3.1f, 0f), new Vector2(2.3f, 0f), glow, getLineColor(EngraveLine.Sage));
			addZone(Loc.Get(Localization.Engrave_Shadow), new Vector2(0f, -3.2f), new Vector2(0f, -2.3f), glow, getLineColor(EngraveLine.Shadow));
			addZone(Loc.Get(Localization.Engrave_Overlord), new Vector2(-3.1f, 0f), new Vector2(-2.3f, 0f), glow, getLineColor(EngraveLine.Overlord));
		}

		// 구역 이름과 그 뒤의 색 번짐. 좌표는 칸 단위.
		private void addZone(string text, Vector2 labelCell, Vector2 glowCell, float glowSize, Color color)
		{
			VisualElement glow = new VisualElement();
			glow.AddToClassList("talent-board__glow");
			glow.pickingMode = PickingMode.Ignore;
			glow.style.unityBackgroundImageTintColor = new Color(color.r, color.g, color.b, 0.1f);
			place(glow, toPixel(glowCell), glowSize);
			_content.Insert(0, glow);

			Label label = addText(_content, "talent-board__label", text);
			label.style.color = color;
			place(label, toPixel(labelCell), 160f);
		}

		private static Label addText(VisualElement parent, string className, string text)
		{
			Label label = new Label(text);
			label.AddToClassList(className);
			label.pickingMode = PickingMode.Ignore;
			parent.Add(label);
			return label;
		}

		// 중앙 기준 좌표에 정사각 요소를 놓는다.
		private void place(VisualElement element, Vector2 position, float size)
		{
			Vector2 origin = getOrigin();
			element.style.position = Position.Absolute;
			element.style.left = origin.x + position.x - size * 0.5f;
			element.style.top = origin.y + position.y - size * 0.5f;
			element.style.width = size;
			element.style.height = size;
		}

		// 보드 요소 안에서 중앙의 위치.
		private Vector2 getOrigin()
		{
			return _extent + new Vector2(EdgePadding, EdgePadding);
		}

		private static float getSize(TalentNodeType type)
		{
			switch (type)
			{
				case TalentNodeType.Start:
				case TalentNodeType.Skill:
				case TalentNodeType.Fork:
					return 84f;
				case TalentNodeType.Core:
					return 100f;
				case TalentNodeType.EngraveMain:
					return 140f;
				case TalentNodeType.EngraveStep:
					return 104f;
				default:
					return 64f;
			}
		}

		private static void applyState(NodeView node)
		{
			if (node.icon != null)
			{
				node.icon.style.opacity = getIconOpacity(node.state);
			}

			if (node.name != null)
			{
				node.name.EnableInClassList("talent-node__name--dim", node.state == TalentNodeState.Excluded);
			}

			node.root.MarkDirtyRepaint();
		}

		private static float getIconOpacity(TalentNodeState state)
		{
			switch (state)
			{
				case TalentNodeState.Locked:
					return 0.6f;
				case TalentNodeState.Excluded:
					return 0.28f;
				default:
					return 1f;
			}
		}

		// ── 그리기 ────────────────────────────────────────────────────

		private void onDrawLines(MeshGenerationContext context)
		{
			Painter2D painter = context.painter2D;
			Vector2 origin = getOrigin();

			for (int i = 0; i < _nodes.Count; i++)
			{
				NodeView node = _nodes[i];
				if (node.row.NodeType == TalentNodeType.EngraveMain)
				{
					drawLine(painter, origin, origin + node.position, node, node.state == TalentNodeState.Active);
					continue;
				}

				int count = (node.row.PrevNodeIDs != null) ? node.row.PrevNodeIDs.Length : 0;
				for (int p = 0; p < count; p++)
				{
					NodeView prev;
					if (_nodeById.TryGetValue(node.row.PrevNodeIDs[p], out prev) == true)
					{
						bool active = node.state == TalentNodeState.Active && prev.state == TalentNodeState.Active;
						drawLine(painter, origin + prev.position, origin + node.position, node, active);
					}
				}
			}
		}

		private static void drawLine(Painter2D painter, Vector2 from, Vector2 to, NodeView node, bool active)
		{
			painter.strokeColor = (active == true) ? node.color : ((node.state == TalentNodeState.Excluded) ? LineExcludedColor : LineColor);
			painter.lineWidth = (active == true) ? 9f : 5f;
			painter.BeginPath();
			painter.MoveTo(from);
			painter.LineTo(to);
			painter.Stroke();
		}

		private static void onDrawNode(MeshGenerationContext context)
		{
			NodeView node = (NodeView)context.visualElement.userData;
			Color border;
			Color fill;
			switch (node.state)
			{
				case TalentNodeState.Active:
					border = node.color;
					fill = Color.Lerp(LockedFill, node.color, 0.35f);
					break;
				case TalentNodeState.Available:
					border = Color.white;
					fill = AvailableFill;
					break;
				case TalentNodeState.Excluded:
					border = ExcludedBorder;
					fill = ExcludedFill;
					break;
				default:
					border = LockedBorder;
					fill = LockedFill;
					break;
			}

			if (node.selected == true)
			{
				border = SelectedColor;
			}

			bool glow = node.state == TalentNodeState.Active || node.selected == true;
			drawShape(context.painter2D, context.visualElement.contentRect, node.row.NodeType, border, fill, glow);
		}

		private static void onDrawCenter(MeshGenerationContext context)
		{
			Color fill = Color.Lerp(LockedFill, CenterColor, 0.35f);
			drawShape(context.painter2D, context.visualElement.contentRect, TalentNodeType.Start, CenterColor, fill, true);
		}

		private static void drawShape(Painter2D painter, Rect rect, TalentNodeType type, Color border, Color fill, bool glow)
		{
			Vector2 center = rect.center;
			float lineWidth = (rect.width > 120f) ? 9f : 5f;
			float half = rect.width * 0.5f - lineWidth * 0.5f;
			painter.lineJoin = LineJoin.Round;

			addPath(painter, center, half, type);
			painter.fillColor = fill;
			painter.Fill();

			if (glow == true)
			{
				for (int i = 3; i >= 1; i--)
				{
					addPath(painter, center, half, type);
					painter.strokeColor = new Color(border.r, border.g, border.b, 0.12f);
					painter.lineWidth = lineWidth + i * 8f;
					painter.Stroke();
				}
			}

			addPath(painter, center, half, type);
			painter.strokeColor = border;
			painter.lineWidth = lineWidth;
			painter.Stroke();
		}

		// 수치 노드는 원, 스킬 · 갈림길은 둥근 사각, 핵심 · 각인 첫 노드는 팔각형.
		private static void addPath(Painter2D painter, Vector2 c, float half, TalentNodeType type)
		{
			painter.BeginPath();
			if (type == TalentNodeType.Stat)
			{
				painter.Arc(c, half, Angle.Degrees(0f), Angle.Degrees(360f));
				painter.ClosePath();
				return;
			}

			bool octagon = type == TalentNodeType.Core || type == TalentNodeType.EngraveMain;
			float cut = half * ((octagon == true) ? 0.58f : 0.34f);
			painter.MoveTo(new Vector2(c.x - half + cut, c.y - half));
			addCorner(painter, new Vector2(c.x + half - cut, c.y - half), new Vector2(c.x + half, c.y - half), new Vector2(c.x + half, c.y - half + cut), octagon);
			addCorner(painter, new Vector2(c.x + half, c.y + half - cut), new Vector2(c.x + half, c.y + half), new Vector2(c.x + half - cut, c.y + half), octagon);
			addCorner(painter, new Vector2(c.x - half + cut, c.y + half), new Vector2(c.x - half, c.y + half), new Vector2(c.x - half, c.y + half - cut), octagon);
			addCorner(painter, new Vector2(c.x - half, c.y - half + cut), new Vector2(c.x - half, c.y - half), new Vector2(c.x - half + cut, c.y - half), octagon);
			painter.ClosePath();
		}

		private static void addCorner(Painter2D painter, Vector2 from, Vector2 corner, Vector2 to, bool straight)
		{
			painter.LineTo(from);
			if (straight == true)
			{
				painter.LineTo(to);
			}
			else
			{
				painter.QuadraticCurveTo(corner, to);
			}
		}

		// ── 이동 · 확대 ───────────────────────────────────────────────

		private void onPointerDown(PointerDownEvent evt)
		{
			Vector2 position = evt.localPosition;
			if (_pointerA == PointerId.invalidPointerId)
			{
				_pointerA = evt.pointerId;
				_positionA = position;
				_downPosition = position;
				_dragging = false;
			}
			else if (_pointerB == PointerId.invalidPointerId)
			{
				_pointerB = evt.pointerId;
				_positionB = position;
				_dragging = true;
			}
			else
			{
				return;
			}

			_viewport.CapturePointer(evt.pointerId);
		}

		private void onPointerMove(PointerMoveEvent evt)
		{
			Vector2 position = evt.localPosition;
			if (_pointerB != PointerId.invalidPointerId)
			{
				pinch(evt.pointerId, position);
				return;
			}

			if (_pointerA == PointerId.invalidPointerId || evt.pointerId != _pointerA)
			{
				return;
			}

			if (_dragging == false && (position - _downPosition).sqrMagnitude < TapThreshold * TapThreshold)
			{
				return;
			}

			_dragging = true;
			_pan += position - _positionA;
			_positionA = position;
			applyTransform();
		}

		private void pinch(int pointerId, Vector2 position)
		{
			Vector2 oldCenter = (_positionA + _positionB) * 0.5f;
			float oldDistance = Vector2.Distance(_positionA, _positionB);
			if (pointerId == _pointerA)
			{
				_positionA = position;
			}
			else if (pointerId == _pointerB)
			{
				_positionB = position;
			}
			else
			{
				return;
			}

			Vector2 center = (_positionA + _positionB) * 0.5f;
			_pan += center - oldCenter;
			if (oldDistance > 1f)
			{
				zoomAt(center, Vector2.Distance(_positionA, _positionB) / oldDistance);
			}
		}

		private void onPointerUp(PointerUpEvent evt)
		{
			bool tap = evt.pointerId == _pointerA && _pointerB == PointerId.invalidPointerId && _dragging == false;
			releasePointer(evt.pointerId);
			if (_viewport.HasPointerCapture(evt.pointerId) == true)
			{
				_viewport.ReleasePointer(evt.pointerId);
			}

			if (tap == true)
			{
				tapAt(evt.localPosition);
			}
		}

		private void onPointerCaptureOut(PointerCaptureOutEvent evt)
		{
			releasePointer(evt.pointerId);
		}

		// 한 손가락을 떼면 남은 손가락이 이어서 끈다.
		private void releasePointer(int pointerId)
		{
			if (pointerId == _pointerA)
			{
				_pointerA = _pointerB;
				_positionA = _positionB;
				_pointerB = PointerId.invalidPointerId;
			}
			else if (pointerId == _pointerB)
			{
				_pointerB = PointerId.invalidPointerId;
			}
		}

		private void onWheel(WheelEvent evt)
		{
			zoomAt(evt.localMousePosition, (evt.delta.y > 0f) ? 1f / WheelZoomStep : WheelZoomStep);
			evt.StopPropagation();
		}

		// 누른 자리의 보드 위치가 그대로 있게 확대한다.
		private void zoomAt(Vector2 position, float factor)
		{
			float next = Mathf.Clamp(_zoom * factor, getMinZoom(), MaxZoom);
			Vector2 local = position - _viewport.contentRect.center;
			_pan = local - (local - _pan) * (next / _zoom);
			_zoom = next;
			applyTransform();
		}

		// 가장 작게 하면 보드 폭이 화면에 꼭 들어온다.
		private float getMinZoom()
		{
			return Mathf.Min(1f, _viewport.contentRect.width / (getOrigin().x * 2f));
		}

		private void applyTransform()
		{
			// 화면 가운데가 보드 밖으로 나가지 않는다.
			Vector2 limit = _extent * _zoom;
			_pan = new Vector2(Mathf.Clamp(_pan.x, -limit.x, limit.x), Mathf.Clamp(_pan.y, -limit.y, limit.y));
			_content.style.translate = new Translate(_pan.x, _pan.y);
			_content.style.scale = new Scale(new Vector3(_zoom, _zoom, 1f));
		}

		private void tapAt(Vector2 position)
		{
			Vector2 board = (position - _viewport.contentRect.center - _pan) / _zoom;
			NodeView best = null;
			float bestDistance = float.MaxValue;
			for (int i = 0; i < _nodes.Count; i++)
			{
				float distance = Vector2.Distance(board, _nodes[i].position);
				if (distance < _nodes[i].size * 0.5f + TapMargin && distance < bestDistance)
				{
					bestDistance = distance;
					best = _nodes[i];
				}
			}

			if (best != null && OnNodeTapped != null)
			{
				OnNodeTapped.Invoke(best.row.ID);
			}
		}
	}
}
