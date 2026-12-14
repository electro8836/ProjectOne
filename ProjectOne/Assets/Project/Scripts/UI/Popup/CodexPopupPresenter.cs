using System.Collections.Generic;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using EDT;
using ProjectOne.CodexBooks;
using ProjectOne.Event;
using ProjectOne.Items;
using ProjectOne.Reward;
using ProjectOne.Shared;
using ProjectOne.Skill;
using ProjectOne.UserData;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	// 도감 팝업 Presenter — 도감 기록(CodexBook)을 묶음 · 칸 · 상세로 그리고 [모두 받기]를 서버에 보낸다.
	// 기록은 해금 전에도 쌓이고, 수령만 UnlockContent.Codex 로 잠근다.
	public sealed class CodexPopupPresenter : Presenter<CodexPopup>
	{
		private readonly List<CodexRules.MonsterEntry> _entries = new List<CodexRules.MonsterEntry>();
		private readonly List<int> _equipments = new List<int>();
		private readonly List<Table_Field.Row> _habitat = new List<Table_Field.Row>();
		private readonly StringBuilder _sb = new StringBuilder();

		private int _tab = CodexPopup.TabMonster;
		private int _selected;				// 고른 칸 — 몬스터 ID 또는 장비 ID
		private int _firstCell;				// 이번 그리기의 첫 칸 — 고른 칸이 이 탭에 없을 때 대신 고른다
		private bool _selectedShown;
		private bool _rendering;
		private bool _dirty;				// 그리는 중에 기록이 바뀌었다 — 끝나고 한 번 더 그린다

		protected override void OnInitialize()
		{
			view.OnTabSelected += onTabSelected;
			view.OnCellSelected += onCellSelected;
			view.OnClaimRequested += onClaimRequested;
			EventManager.Instance.Subscribe<CodexChangedEvent>(onCodexChanged);
		}

		protected override void OnDispose()
		{
			EventManager.Instance.Unsubscribe<CodexChangedEvent>(onCodexChanged);
			if (view != null)
			{
				view.OnTabSelected -= onTabSelected;
				view.OnCellSelected -= onCellSelected;
				view.OnClaimRequested -= onClaimRequested;
			}
		}

		public async UniTask ShowAsync(CancellationToken ct)
		{
			view.SelectTab(_tab);
			await renderAsync(false, ct);
			view.Reveal();
		}

		// ── 그리기 ────────────────────────────────────────────────────

		private async UniTask renderAsync(bool keepScroll, CancellationToken ct)
		{
			_rendering = true;
			_firstCell = 0;
			_selectedShown = false;
			view.BeginRender(keepScroll);

			if (_tab == CodexPopup.TabMonster)
			{
				renderMonsters();
			}
			else
			{
				renderEquipments(ct);
			}

			if (_selectedShown == false)
			{
				_selected = _firstCell;
			}

			view.SetSelected(_selected);
			refreshDetail();
			view.SetClaimEnabled(Account.Instance.Codex.HasClaimable && Account.Instance.Codex.IsClaiming == false);

			await view.EndRenderAsync();
			_rendering = false;

			if (_dirty == true)
			{
				_dirty = false;
				await renderAsync(true, ct);
			}
		}

		private void renderMonsters()
		{
			CodexBook codex = Account.Instance.Codex;
			IReadOnlyList<int> worlds = CodexRules.Worlds;
			for (int w = 0; w < worlds.Count; w++)
			{
				int worldId = worlds[w];
				_entries.Clear();
				CodexRules.CollectWorldMonsters(worldId, _entries);

				int registered = 0;
				for (int i = 0; i < _entries.Count; i++)
				{
					if (codex.IsMonsterRegistered(_entries[i].monsterId) == true)
					{
						registered++;
					}
				}

				Table_World.Row world = Table_World.Get(worldId);
				Table_CodexCompletion.Row completion = CodexRules.GetCompletion(CodexCategory.Monster, worldId);
				addGroup((world != null) ? Loc.Get(world.Name) : Loc.Format(Localization.World_Number, worldId), registered, _entries.Count, completion, codex.IsWorldComplete(worldId));

				int field = -1;
				for (int i = 0; i < _entries.Count; i++)
				{
					CodexRules.MonsterEntry entry = _entries[i];
					if (entry.fieldId != field)
					{
						field = entry.fieldId;
						view.AddSub(subTitle(field));
					}

					addMonsterCell(codex, entry.monsterId);
				}
			}
		}

		private void renderEquipments(CancellationToken ct)
		{
			CodexBook codex = Account.Instance.Codex;
			IReadOnlyList<int> tiers = CodexRules.Tiers;
			for (int t = 0; t < tiers.Count; t++)
			{
				int tier = tiers[t];
				_equipments.Clear();
				CodexRules.CollectTierEquipments(tier, _equipments);

				int registered = 0;
				for (int i = 0; i < _equipments.Count; i++)
				{
					if (codex.IsEquipmentRegistered(_equipments[i]) == true)
					{
						registered++;
					}
				}

				Table_CodexCompletion.Row completion = CodexRules.GetCompletion(CodexCategory.Equipment, tier);
				addGroup(Loc.Format(Localization.Common_Tier, tier), registered, _equipments.Count, completion, codex.IsTierComplete(tier));

				for (int i = 0; i < _equipments.Count; i++)
				{
					int itemId = _equipments[i];
					bool isRegistered = codex.IsEquipmentRegistered(itemId);
					Table_Item.Row row = Table_Item.Get(itemId);
					string name = (isRegistered == true && row != null) ? Loc.Get(row.Name) : "?";
					view.AddEquipmentCell(itemId, row, name, isRegistered, codex.IsEquipmentClaimable(itemId), ct);
					noteCell(itemId);
				}
			}
		}

		private void addGroup(string name, int registered, int total, Table_CodexCompletion.Row completion, bool complete)
		{
			string bonus = Loc.Format(Localization.Codex_CompleteBonus, formatBonus(completion));
			string state;
			string stateClass;
			if (completion != null && Account.Instance.Codex.IsCompletionClaimed(completion.ID) == true)
			{
				state = Loc.Get(Localization.Common_Claimed);
				stateClass = "codex-group__state--claimed";
			}
			else if (complete == true)
			{
				state = Loc.Get(Localization.Codex_Claimable);
				stateClass = "codex-group__state--ready";
			}
			else
			{
				state = Loc.Get(Localization.Codex_Incomplete);
				stateClass = string.Empty;
			}

			view.AddGroup(name, registered + " / " + total, bonus, state, stateClass);
		}

		private void addMonsterCell(CodexBook codex, int monsterId)
		{
			Table_Monster.Row monster = Table_Monster.Get(monsterId);
			bool registered = codex.IsMonsterRegistered(monsterId);
			string name = (registered == true && monster != null) ? Loc.Get(monster.Name) : "?";
			string mark = (registered == true && monster != null && Loc.Get(monster.Name).Length > 0) ? Loc.Get(monster.Name).Substring(0, 1) : "?";
			string count = (registered == true) ? Loc.Format(Localization.Codex_KillCount, codex.GetKillCount(monsterId)) : string.Empty;
			view.AddMonsterCell(monsterId, mark, name, count, registered, codex.IsMonsterClaimable(monsterId));
			noteCell(monsterId);
		}

		private void noteCell(int id)
		{
			if (_firstCell == 0)
			{
				_firstCell = id;
			}

			if (id == _selected)
			{
				_selectedShown = true;
			}
		}

		private static string subTitle(int fieldId)
		{
			if (fieldId == 0)
			{
				return Loc.Get(Localization.Common_WorldBoss);
			}

			Table_Field.Row field = Table_Field.Get(fieldId);
			return (field != null) ? Loc.Format(Localization.Codex_Habitat, field.Order, Loc.Get(field.Name)) : Loc.Format(Localization.Common_Floor, fieldId);
		}

		private string formatBonus(Table_CodexCompletion.Row completion)
		{
			if (completion == null)
			{
				return "-";
			}

			_sb.Clear();
			appendOption(completion.Opt1_ID, completion.Opt1_Val);
			appendOption(completion.Opt2_ID, completion.Opt2_Val);
			return _sb.ToString();
		}

		private void appendOption(Option option, float value)
		{
			OptionCatalog.Entry entry;
			if (option == Option.None || OptionCatalog.TryGet(option, out entry) == false)
			{
				return;
			}

			if (_sb.Length > 0)
			{
				_sb.Append(", ");
			}

			_sb.Append(SkillTextNames.FormatStatDetail(entry.statDetail, value));
		}

		// ── 상세 ──────────────────────────────────────────────────────

		private void refreshDetail()
		{
			if (_selected == 0)
			{
				view.SetDetail(string.Empty, string.Empty, string.Empty);
				return;
			}

			if (_tab == CodexPopup.TabMonster)
			{
				refreshMonsterDetail();
			}
			else
			{
				refreshEquipmentDetail();
			}
		}

		private void refreshMonsterDetail()
		{
			CodexBook codex = Account.Instance.Codex;
			Table_Monster.Row monster = Table_Monster.Get(_selected);
			if (monster == null)
			{
				view.SetDetail(string.Empty, string.Empty, string.Empty);
				return;
			}

			bool worldBoss = CodexRules.IsWorldBoss(_selected);
			string grade = worldBoss ? Loc.Get(Localization.Common_WorldBoss) : gradeName(monster.MonsterType);
			string habitat = formatHabitat(_selected, worldBoss);
			if (codex.IsMonsterRegistered(_selected) == false)
			{
				view.SetDetail("?", grade + "  ·  " + habitat, Loc.Get(Localization.Codex_MonsterHint));
				return;
			}

			int count = codex.GetKillCount(_selected);
			int claimed = codex.GetClaimedStep(_selected);
			int reached = CodexRules.GetReachedStep(_selected, count);

			_sb.Clear();
			_sb.Append(Loc.Format(Localization.Codex_KillStatus, count, claimed, CodexRules.MaxStep));
			if (reached < CodexRules.MaxStep)
			{
				Table_CodexKillMilestone.Row next = CodexRules.GetMilestone(monster.MonsterType, reached + 1);
				if (next != null)
				{
					_sb.Append('\n').Append(Loc.Format(Localization.Codex_NextStep, next.Step, next.KillCount));
				}
			}
			else
			{
				_sb.Append('\n').Append(Loc.Get(Localization.Codex_AllSteps));
			}

			view.SetDetail(Loc.Get(monster.Name), grade + "  ·  " + habitat, _sb.ToString());
		}

		private void refreshEquipmentDetail()
		{
			CodexBook codex = Account.Instance.Codex;
			Table_Item.Row row = Table_Item.Get(_selected);
			Table_Equipment.Row equipment = Table_Equipment.Get(_selected);
			string tier = (equipment != null) ? Loc.Format(Localization.Common_Tier, equipment.Tier) : string.Empty;
			if (codex.IsEquipmentRegistered(_selected) == false || row == null)
			{
				view.SetDetail("?", tier, Loc.Get(Localization.Codex_EquipHint));
				return;
			}

			string state = codex.IsEquipmentClaimable(_selected) ? Loc.Get(Localization.Codex_EquipClaimable) : Loc.Get(Localization.Codex_EquipClaimed);
			view.SetDetail(Loc.Get(row.Name), tier, state);
		}

		private string formatHabitat(int monsterId, bool worldBoss)
		{
			if (worldBoss == true)
			{
				return Loc.Get(Localization.Codex_WorldBossHabitat);
			}

			_habitat.Clear();
			CodexRules.CollectHabitat(monsterId, _habitat);
			if (_habitat.Count == 0)
			{
				return "-";
			}

			_sb.Clear();
			for (int i = 0; i < _habitat.Count; i++)
			{
				if (i > 0)
				{
					_sb.Append(", ");
				}

				_sb.Append(Loc.Format(Localization.Codex_Habitat, _habitat[i].Order, Loc.Get(_habitat[i].Name)));
			}

			return _sb.ToString();
		}

		private static string gradeName(MonsterType type)
		{
			switch (type)
			{
				case MonsterType.Elite:
					return Loc.Get(Localization.Common_Elite);
				case MonsterType.Boss:
					return Loc.Get(Localization.Common_BossGrade);
				default:
					return Loc.Get(Localization.Common_Normal);
			}
		}

		// ── 이벤트 ────────────────────────────────────────────────────

		private void onTabSelected(int index)
		{
			if (index == _tab || _rendering == true)
			{
				return;
			}

			_tab = index;
			_selected = 0;
			view.SelectTab(_tab);
			renderAsync(false, view.GetDestroyToken()).Forget();
		}

		private void onCellSelected(int id)
		{
			_selected = id;
			view.SetSelected(id);
			refreshDetail();
		}

		private void onCodexChanged(CodexChangedEvent e)
		{
			if (_rendering == true)
			{
				_dirty = true;
				return;
			}

			renderAsync(true, view.GetDestroyToken()).Forget();
		}

		private void onClaimRequested()
		{
			if (ContentLock.CheckOrNotify(UnlockContent.Codex) == false)
			{
				return;
			}

			if (Account.Instance.Codex.RequestClaim(onClaimed) == true)
			{
				view.SetClaimEnabled(false);
			}
		}

		// 성공하면 CodexChangedEvent 로 다시 그려진다. 받은 보상은 보상 팝업으로 보여 준다.
		private void onClaimed(CodexClaimResult result, List<GrantedReward> rewards)
		{
			if (view == null)
			{
				return;
			}

			if (result != CodexClaimResult.Success)
			{
				view.SetClaimEnabled(Account.Instance.Codex.HasClaimable);
				string message = (result == CodexClaimResult.Pending) ? Loc.Get(Localization.Codex_ClaimPending) : Loc.Get(Localization.Codex_ClaimFailed);
				UIManager.Instance.ShowAlertMessage(message);
				return;
			}

			UIManager.Instance.ShowRewardPopupAsync(new List<GrantedReward>(rewards), view.GetDestroyToken()).Forget();
		}
	}
}
