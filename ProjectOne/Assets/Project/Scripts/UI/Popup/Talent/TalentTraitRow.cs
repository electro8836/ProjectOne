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
	// 특성 한 줄 — 아이콘 · 이름 · 넣은 점수 · 지금 올려 주는 스탯 · [+], 아래에 15 · 30 · 50점 단계 (특성 설계 6.2).
	// 값은 Presenter 가 Refresh 로 넣는다.
	public sealed class TalentTraitRow
	{
		private sealed class StepView
		{
			public Table_TalentStep.Row row;
			public VisualElement root;
			public Label remain;
		}

		private readonly Table_TalentTrait.Row _row;
		private readonly VisualElement _root;
		private readonly Label _point;
		private readonly Label _stat;
		private readonly Button _add;
		private readonly List<StepView> _steps = new List<StepView>(3);

		public event Action<int> OnAddClicked;

		public int TraitId
		{
			get { return _row.ID; }
		}

		public TalentTraitRow(VisualElement parent, Table_TalentTrait.Row row, ToolkitIconLoader icons, CancellationToken ct)
		{
			_row = row;
			_root = addElement(parent, "trait-row");

			VisualElement head = addElement(_root, "trait-row__head");
			VisualElement frame = addElement(head, "trait-row__frame");
			Color color = getColor(row.Trait);
			frame.style.borderLeftColor = color;
			frame.style.borderRightColor = color;
			frame.style.borderTopColor = color;
			frame.style.borderBottomColor = color;
			icons.SetAsync(addElement(frame, "trait-row__icon"), row.Icon, ct).Forget();

			VisualElement body = addElement(head, "trait-row__body");
			VisualElement title = addElement(body, "trait-row__title");
			Label name = addLabel(title, "trait-row__name");
			name.text = Loc.Get(row.Name);
			_point = addLabel(title, "trait-row__point");
			_stat = addLabel(body, "trait-row__stat");

			_add = new Button();
			_add.AddToClassList("btn");
			_add.AddToClassList("trait-row__add");
			_add.text = "+";
			_add.clicked += onAddClicked;
			head.Add(_add);

			addSteps();
		}

		public void Refresh(int point, string stat, bool canAdd)
		{
			_point.text = point + " / " + _row.MaxPoint;
			_stat.text = stat;
			_add.SetEnabled(canAdd);
			_add.EnableInClassList("btn--gold", canAdd);

			for (int i = 0; i < _steps.Count; i++)
			{
				int remain = _steps[i].row.Point - point;
				_steps[i].root.EnableInClassList("trait-step--on", remain <= 0);
				_steps[i].remain.text = (remain > 0) ? Loc.Format(Localization.Talent_StepRemain, remain) : string.Empty;
			}
		}

		// 이 특성의 단계를 점수 순으로 놓는다.
		private void addSteps()
		{
			List<Table_TalentStep.Row> rows = new List<Table_TalentStep.Row>(3);
			Dictionary<int, Table_TalentStep.Row>.Enumerator e = Table_TalentStep.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				if (e.Current.Value.TraitID == _row.ID)
				{
					rows.Add(e.Current.Value);
				}
			}

			rows.Sort(compareStep);
			for (int i = 0; i < rows.Count; i++)
			{
				StepView step = new StepView();
				step.row = rows[i];
				step.root = addElement(_root, "trait-step");
				addLabel(step.root, "trait-step__point").text = rows[i].Point.ToString();
				addLabel(step.root, "trait-step__desc").text = Loc.Get(rows[i].Desc);
				step.remain = addLabel(step.root, "trait-step__remain");
				_steps.Add(step);
			}
		}

		private static int compareStep(Table_TalentStep.Row a, Table_TalentStep.Row b)
		{
			return a.Point.CompareTo(b.Point);
		}

		private void onAddClicked()
		{
			if (OnAddClicked != null) { OnAddClicked.Invoke(_row.ID); }
		}

		private static VisualElement addElement(VisualElement parent, string className)
		{
			VisualElement element = new VisualElement();
			element.AddToClassList(className);
			parent.Add(element);
			return element;
		}

		private static Label addLabel(VisualElement parent, string className)
		{
			Label label = new Label();
			label.AddToClassList(className);
			parent.Add(label);
			return label;
		}

		private static Color getColor(TalentTraitType trait)
		{
			switch (trait)
			{
				case TalentTraitType.Rage:
					return new Color32(235, 92, 84, 255);
				case TalentTraitType.Swift:
					return new Color32(92, 190, 120, 255);
				case TalentTraitType.Vital:
					return new Color32(240, 190, 80, 255);
				case TalentTraitType.Strife:
					return new Color32(200, 110, 60, 255);
				default:
					return new Color32(86, 150, 240, 255);
			}
		}
	}
}
