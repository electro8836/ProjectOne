using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using EDT;
using ProjectOne.Forge;
using ProjectOne.Items;
using ProjectOne.Shared;
using ProjectOne.UserData;
using ProjectOne.Localizing;

namespace ProjectOne.UI
{
	public enum CraftTreeNodeState
	{
		Owned,		// 가지고 있다
		Ready,		// 지금 만들 수 있다
		Short,		// 재료 · 재화 부족
		Locked,		// 티어 올리기인데 이전 장비가 없다
	}

	// 트리 칸 1개. column 은 잎 칸(가장 높은 티어) 기준 가로 자리 — 갈래가 모이는 칸은 자식들의 가운데.
	public sealed class CraftTreeNodeData
	{
		public int itemId;
		public int recipeId;
		public int tier;
		public float column;
		public int parent = -1;
		public CraftTreeNodeState state;
		public string name;
		public readonly List<int> children = new List<int>(3);
	}

	public struct CraftTreeMatData
	{
		public int itemId;
		public string name;
		public string countText;
		public bool shortage;
	}

	public sealed class CraftTreeCardData
	{
		public string name;
		public string tierText;
		public string effect;
		public readonly List<CraftTreeMatData> mats = new List<CraftTreeMatData>(8);
	}

	// 장비 트리 팝업 Presenter — 고른 분류 · 종류의 제작법을 트리로 엮고 칸 상태 · 카드 내용을 정한다 (빌드컨셉 지침 8.8).
	public sealed class CraftTreePopupPresenter : Presenter<CraftTreePopup>
	{
		public const int GroupCount = 3;
		private const int GROUP_WEAPON = 0;
		private const int GROUP_ARMOR = 1;
		private const int GROUP_ACCESSORY = 2;

		private const string EQUIPMENT_POPUP_ADDRESS = "UIPrefab_EquipmentPopup";

		private static readonly Localization[] KINDS_ARMOR = { Localization.EquipSlot_Helmet, Localization.EquipSlot_Armor, Localization.EquipSlot_Gloves, Localization.EquipSlot_Boots };
		private static readonly EquipSlotTypes[] KIND_ARMOR_SLOTS = { EquipSlotTypes.Helmet, EquipSlotTypes.Armor, EquipSlotTypes.Gloves, EquipSlotTypes.Boots };
		private static readonly Localization[] KINDS_ACCESSORY = { Localization.EquipSlot_Ring, Localization.EquipSlot_Amulet, Localization.Craft_Relic };
		private static readonly EquipSlotTypes[] KIND_ACCESSORY_SLOTS = { EquipSlotTypes.Ring, EquipSlotTypes.Amulet, EquipSlotTypes.Relic };

		private readonly List<CraftTreeNodeData> _nodes = new List<CraftTreeNodeData>(16);
		private readonly CraftTreeCardData _card = new CraftTreeCardData();
		private readonly List<ForgeItemCost> _costs = new List<ForgeItemCost>(8);

		private int _group;
		private int _kind;
		private int _selected = -1;
		private int _leafCount;
		private int _maxTier;
		private CancellationToken _ct;

		public async UniTask ShowAsync(int startItemId, CancellationToken ct)
		{
			_ct = ct;
			pickStart(startItemId);
			await rebuildAsync();

			int start = findNode(startItemId);
			if (start >= 0)
			{
				await selectAsync(start);
			}
		}

		protected override void OnInitialize()
		{
			view.OnGroupClicked += onGroupClicked;
			view.OnKindClicked += onKindClicked;
			view.OnNodeClicked += onNodeClicked;
			view.OnInfoClicked += onInfoClicked;
			view.OnGoClicked += onGoClicked;
		}

		protected override void OnDispose()
		{
			view.OnGroupClicked -= onGroupClicked;
			view.OnKindClicked -= onKindClicked;
			view.OnNodeClicked -= onNodeClicked;
			view.OnInfoClicked -= onInfoClicked;
			view.OnGoClicked -= onGoClicked;
		}

		// ── 내부: 탭 ──────────────────────────────────────────────────

		// 시작 장비가 있는 분류 · 종류. 없으면 장착 무기 종류(미착용이면 첫 칸).
		private void pickStart(int itemId)
		{
			Table_Equipment.Row equipment = Table_Equipment.Get(itemId);
			if (equipment != null && findKind(equipment, out _group, out _kind) == true)
			{
				return;
			}

			_group = GROUP_WEAPON;
			_kind = System.Array.IndexOf(CraftPresenter.SUB_WEAPON_TYPES, Account.Instance.Loadout.EquippedWeaponType);
			if (_kind < 0)
			{
				_kind = 0;
			}
		}

		private static bool findKind(Table_Equipment.Row equipment, out int group, out int kind)
		{
			group = GROUP_WEAPON;
			kind = System.Array.IndexOf(CraftPresenter.SUB_WEAPON_TYPES, equipment.WeaponType);
			if (equipment.EquipSlotType == EquipSlotTypes.Weapon && kind >= 0)
			{
				return true;
			}

			group = GROUP_ARMOR;
			kind = System.Array.IndexOf(KIND_ARMOR_SLOTS, equipment.EquipSlotType);
			if (kind >= 0)
			{
				return true;
			}

			group = GROUP_ACCESSORY;
			kind = System.Array.IndexOf(KIND_ACCESSORY_SLOTS, equipment.EquipSlotType);
			return kind >= 0;
		}

		private static Localization[] getKinds(int group)
		{
			switch (group)
			{
				case GROUP_ARMOR:
					return KINDS_ARMOR;

				case GROUP_ACCESSORY:
					return KINDS_ACCESSORY;
			}

			return CraftPresenter.SUBS_WEAPON;
		}

		private bool matchesKind(Table_Equipment.Row equipment)
		{
			switch (_group)
			{
				case GROUP_ARMOR:
					return equipment.EquipSlotType == KIND_ARMOR_SLOTS[_kind];

				case GROUP_ACCESSORY:
					return equipment.EquipSlotType == KIND_ACCESSORY_SLOTS[_kind];
			}

			return equipment.EquipSlotType == EquipSlotTypes.Weapon && equipment.WeaponType == CraftPresenter.SUB_WEAPON_TYPES[_kind];
		}

		private void onGroupClicked(int group)
		{
			if (group == _group)
			{
				return;
			}

			_group = group;
			_kind = 0;
			rebuildAsync().Forget();
		}

		private void onKindClicked(int kind)
		{
			if (kind == _kind)
			{
				return;
			}

			_kind = kind;
			rebuildAsync().Forget();
		}

		// ── 내부: 트리 ────────────────────────────────────────────────

		private async UniTask rebuildAsync()
		{
			_selected = -1;
			view.SetTabs(_group, getKinds(_group), _kind);
			build();
			await view.RenderTreeAsync(_nodes, _maxTier, _leafCount, _ct);
		}

		// 결과가 이 종류의 장비인 제작법마다 칸 하나. 티어 올리기의 이전 장비 칸이 부모다.
		private void build()
		{
			_nodes.Clear();
			Dictionary<int, Table_ForgeRecipe.Row>.Enumerator e = Table_ForgeRecipe.All().GetEnumerator();
			while (e.MoveNext() == true)
			{
				Table_ForgeRecipe.Row recipe = e.Current.Value;
				Table_Equipment.Row equipment = Table_Equipment.Get(recipe.ResultItemID);
				if (equipment != null && matchesKind(equipment) == true && findNode(recipe.ResultItemID) < 0)
				{
					CraftTreeNodeData node = new CraftTreeNodeData();
					node.itemId = recipe.ResultItemID;
					node.recipeId = recipe.ID;
					node.tier = ForgeRules.GetTier(recipe.ResultItemID);
					Table_Item.Row item = Table_Item.Get(recipe.ResultItemID);
					node.name = (item != null) ? Loc.Get(item.Name) : recipe.ResultItemID.ToString();
					_nodes.Add(node);
				}
			}

			_nodes.Sort(compareNode);

			_maxTier = 1;
			for (int i = 0; i < _nodes.Count; i++)
			{
				CraftTreeNodeData node = _nodes[i];
				Table_ForgeRecipe.Row recipe = Table_ForgeRecipe.Get(node.recipeId);
				node.parent = (recipe.SourceItemID > 0) ? findNode(recipe.SourceItemID) : -1;
				if (node.parent >= 0)
				{
					_nodes[node.parent].children.Add(i);
				}

				node.state = getState(recipe, node.itemId);
				if (node.tier > _maxTier)
				{
					_maxTier = node.tier;
				}
			}

			// 잎 칸에 차례로 자리를 주고, 갈래가 모이는 칸은 자식들의 가운데에 둔다.
			_leafCount = 0;
			for (int i = 0; i < _nodes.Count; i++)
			{
				if (_nodes[i].parent < 0)
				{
					placeColumn(i);
				}
			}
		}

		private float placeColumn(int index)
		{
			CraftTreeNodeData node = _nodes[index];
			if (node.children.Count == 0)
			{
				node.column = _leafCount;
				_leafCount++;
				return node.column;
			}

			float sum = 0f;
			for (int i = 0; i < node.children.Count; i++)
			{
				sum += placeColumn(node.children[i]);
			}

			node.column = sum / node.children.Count;
			return node.column;
		}

		private static int compareNode(CraftTreeNodeData a, CraftTreeNodeData b)
		{
			return a.recipeId.CompareTo(b.recipeId);
		}

		private int findNode(int itemId)
		{
			for (int i = 0; i < _nodes.Count; i++)
			{
				if (_nodes[i].itemId == itemId)
				{
					return i;
				}
			}

			return -1;
		}

		private static CraftTreeNodeState getState(Table_ForgeRecipe.Row recipe, int itemId)
		{
			if (CraftPresenter.findBestOwned(itemId) != null)
			{
				return CraftTreeNodeState.Owned;
			}

			EquipmentInstance source = (recipe.SourceItemID > 0) ? CraftPresenter.findBestOwned(recipe.SourceItemID) : null;
			switch (CraftPresenter.getState(recipe, source))
			{
				case RecipeState.Locked:
					return CraftTreeNodeState.Locked;

				case RecipeState.Craftable:
					return CraftTreeNodeState.Ready;
			}

			return CraftTreeNodeState.Short;
		}

		// ── 내부: 카드 ────────────────────────────────────────────────

		private void onNodeClicked(int index)
		{
			selectAsync(index).Forget();
		}

		private async UniTask selectAsync(int index)
		{
			if (index < 0 || index >= _nodes.Count)
			{
				return;
			}

			_selected = index;
			view.SetSelected(index);
			buildCard(_nodes[index]);
			await view.ShowCardAsync(_card, _ct);
		}

		// 이름 · 티어 · 효과 · 필요한 것(이전 장비 → 재료, 보유 / 필요).
		private void buildCard(CraftTreeNodeData node)
		{
			Table_Equipment.Row equipment = Table_Equipment.Get(node.itemId);
			Localization[] kinds = getKinds(_group);
			_card.name = node.name;
			_card.tierText = Loc.Format(Localization.Common_Tier, node.tier) + " " + Loc.Get(kinds[_kind]);
			_card.effect = (equipment != null && equipment.EffectDesc != Localization.None) ? Loc.Get(equipment.EffectDesc) : string.Empty;
			_card.mats.Clear();

			Table_ForgeRecipe.Row recipe = Table_ForgeRecipe.Get(node.recipeId);
			if (recipe.SourceItemID > 0)
			{
				bool owned = CraftPresenter.findBestOwned(recipe.SourceItemID) != null;
				CraftTreeMatData source = new CraftTreeMatData();
				source.itemId = recipe.SourceItemID;
				source.name = getItemName(recipe.SourceItemID);
				source.countText = owned ? Loc.Get(Localization.CraftTree_Owned) : "0/1";
				source.shortage = owned == false;
				_card.mats.Add(source);
			}

			ForgeService.GetItemCosts(recipe, 1, _costs);
			for (int i = 0; i < _costs.Count; i++)
			{
				CraftTreeMatData mat = new CraftTreeMatData();
				mat.itemId = _costs[i].itemId;
				mat.name = getItemName(_costs[i].itemId);
				mat.countText = _costs[i].owned.ToString() + "/" + _costs[i].count.ToString();
				mat.shortage = _costs[i].IsEnough == false;
				_card.mats.Add(mat);
			}
		}

		private static string getItemName(int itemId)
		{
			Table_Item.Row item = Table_Item.Get(itemId);
			return (item != null) ? Loc.Get(item.Name) : itemId.ToString();
		}

		// [정보] — 가진 것이면 그 장비, 아니면 조합법 등급 · 대표 품질의 미리보기.
		private void onInfoClicked()
		{
			if (_selected < 0)
			{
				return;
			}

			CraftTreeNodeData node = _nodes[_selected];
			EquipmentInstance instance = CraftPresenter.findBestOwned(node.itemId);
			if (instance == null)
			{
				Table_ForgeRecipe.Row recipe = Table_ForgeRecipe.Get(node.recipeId);
				ItemGradeType grade = (recipe.ResultGrade != ItemGradeType.None) ? recipe.ResultGrade : ItemGradeType.Normal;
				instance = EquipmentFactory.CreateExact(node.itemId, grade, ProjectOne.Reward.RewardPreview.DEFAULT_QUALITY);
			}

			if (instance != null)
			{
				UIManager.Instance.ShowItemInfoPopupAsync(EQUIPMENT_POPUP_ADDRESS, instance, _ct).Forget();
			}
		}

		private void onGoClicked()
		{
			if (_selected >= 0)
			{
				view.CloseWithRecipe(_nodes[_selected].recipeId);
			}
		}
	}
}
