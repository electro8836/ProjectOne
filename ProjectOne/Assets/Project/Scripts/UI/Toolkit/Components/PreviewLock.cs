using System.Collections.Generic;
using EDT;
using UnityEngine.UIElements;
using ProjectOne.Shared;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 미리보기형 잠금 표시 (퀘스트 설계 2.4) — 잠긴 콘텐츠도 화면에 들어가 내용과 효과를 본다. 행동 버튼만 막는다.
	//
	// 잠겼으면 행동 버튼을 회색으로 두고 오른쪽 위에 자물쇠 배지를 달며, 그 위 띠에 해금 조건을 보인다
	// (「해금 퀘스트 이름」 완료 시 해금 + 퀘스트 목표). 잠긴 버튼도 눌린다 — 핸들러 첫 줄의 ContentLock.CheckOrNotify 가 안내한다.
	// 띠는 소유 화면이 정한 부모의 정한 자리에 끼운다. 모양은 UIToolkit/Components/PreviewLock.uss — 화면 USS 뒤에 링크한다.
	public sealed class PreviewLock
	{
		private const string LockedClass = "preview-lock--locked";
		private const string HiddenClass = "preview-lock--hidden";

		private readonly UnlockContent _content;
		private readonly VisualElement _band;
		private readonly Label _title;
		private readonly Label _sub;
		private readonly List<VisualElement> _targets = new List<VisualElement>(2);

		private bool _locked;
		private bool _applied = true;

		public PreviewLock(UnlockContent content, VisualElement bandParent, int bandIndex)
		{
			_content = content;

			_band = new VisualElement();
			_band.AddToClassList("preview-lock");
			_band.pickingMode = PickingMode.Ignore;

			VisualElement icon = new VisualElement();
			icon.AddToClassList("preview-lock__icon");
			icon.pickingMode = PickingMode.Ignore;
			_band.Add(icon);

			VisualElement text = new VisualElement();
			text.AddToClassList("preview-lock__text");
			text.pickingMode = PickingMode.Ignore;
			_band.Add(text);

			_title = new Label();
			_title.AddToClassList("preview-lock__title");
			_title.pickingMode = PickingMode.Ignore;
			text.Add(_title);

			_sub = new Label();
			_sub.AddToClassList("preview-lock__sub");
			_sub.pickingMode = PickingMode.Ignore;
			text.Add(_sub);

			bandParent.Insert(bandIndex, _band);
		}

		public bool IsLocked
		{
			get { return _locked; }
		}

		// 행동 버튼 — 자물쇠 배지를 붙인다(잠겼을 때만 보인다).
		public void AddTarget(VisualElement target)
		{
			VisualElement badge = new VisualElement();
			badge.AddToClassList("preview-lock__badge");
			badge.pickingMode = PickingMode.Ignore;
			target.Add(badge);
			_targets.Add(target);
		}

		// 해금 상태를 다시 본다 — 열 때 · 해금될 때 부른다. 잠겼으면 true.
		public bool Refresh()
		{
			_locked = ContentLock.IsUnlocked(_content) == false;
			if (_locked == true)
			{
				_title.text = ContentLock.GetGuide(_content);
				Table_Quest.Row quest = Table_Quest.Get(QuestRules.GetUnlockQuestId(_content));
				_sub.text = (quest != null) ? Loc.Get(quest.Desc) : string.Empty;
			}

			apply();
			return _locked;
		}

		// 잠금 표시를 걸 맥락인가 — 같은 버튼을 다른 콘텐츠와 나눠 쓰는 화면은 그 콘텐츠를 보이는 동안 걷는다.
		public void SetApplied(bool applied)
		{
			_applied = applied;
			apply();
		}

		private void apply()
		{
			bool shown = _locked == true && _applied == true;
			for (int i = 0; i < _targets.Count; i++)
			{
				_targets[i].EnableInClassList(LockedClass, shown);
			}

			_band.EnableInClassList(HiddenClass, shown == false);
		}
	}
}
