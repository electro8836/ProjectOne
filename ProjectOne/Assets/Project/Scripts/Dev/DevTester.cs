using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using EDT;
using ProjectOne.Utils;
using ProjectOne.Currency;
using ProjectOne.Event;
using ProjectOne.Items;
using ProjectOne.Mail;
using ProjectOne.Network;
using ProjectOne.Quests;
using ProjectOne.Shared;
using ProjectOne.UserData;
using ProjectOne.Localizing;

namespace ProjectOne.Boot
{
	// 개발/테스트용 객체 (MonoSingleton, 부트씬 1개 배치).
	// - 데이터 로드 완료 후 인스펙터 구성값으로 Account 를 덮어써 개발 데이터를 주입한다("사용안함" 체크 시 생략).
	// - "로컬 서버 사용" 을 켜면 뒤끝 대신 내 PC 의 서버(Server/LocalServer)로 접속한다(에디터 전용). 계정 이름마다 파일로 저장된다.
	//   개발 데이터 주입도 켜져 있으면 그 값을 서버에도 저장해, 주입한 장비를 그대로 강화·제작할 수 있다.
	// - 게임 진행 중에는 Account 의 아이템/재화/캐릭터 레벨을 주기적으로 인스펙터에 표시한다(읽기 전용 뷰).
	// 모든 Awake 는 Start 보다 먼저 실행되므로 GameBootstrapper.Start(흐름 시작) 이전에 구독이 끝난다.
	public class DevTester : MonoSingleton<DevTester>
	{
		// 장착 슬롯 1칸 설정 — 장비 인스턴스 1개를 만들어 그 슬롯에 끼운다.
		// slot 은 검증용이 아니라 표기용이다. 실제 착용 슬롯은 Equipment 테이블이 소유한다.
		[System.Serializable]
		public struct DevSlot
		{
			public EquipSlotTypes slot;
			public int itemId;
			public ItemGradeType grade;
			public int level;
			public int quality;		// 0.1% 단위 (782 = 78.2%)
		}

		// 보유 스택 아이템 1종 — 소모품·재료. 장비는 인스턴스라 DevSlot 이 따로 담당한다.
		[System.Serializable]
		public struct DevItem
		{
			public int itemId;
			public int count;
		}

		// 보유 재화 1종. 같은 종류를 여러 줄에 적으면 합산한다(스택 아이템과 같은 규칙).
		[System.Serializable]
		public struct DevCurrency
		{
			public EDT.Currency type;
			public int amount;
		}

		// 룬 1종의 개발 상태. 성급이 0 이면 1성.
		[System.Serializable]
		public struct DevRune
		{
			public int runeId;
			public int star;
			public int level;
			public int count;
		}

		// 펫 1마리의 개발 상태. 등급이 None 이면 Pet 테이블의 기본 등급을 쓴다.
		[System.Serializable]
		public struct DevPet
		{
			public int pet;
			public int level;
			public EDT.ItemGradeType grade;
		}

		// ── 인스펙터 표시용 뷰 항목 (읽기 전용) ──────────────────────
		[System.Serializable]
		public struct ItemView
		{
			public int itemId;
			public string name;
			public int count;
		}

		[System.Serializable]
		public struct EquipmentView
		{
			public long uid;
			public string name;
			public ItemGradeType grade;
			public int level;
			public EquipSlotTypes equippedSlot;
		}

		[System.Serializable]
		public struct CurrencyView
		{
			public EDT.Currency type;
			public int amount;
		}

		[Header("로컬 서버 — 뒤끝 없이 내 PC 의 서버로 접속 (에디터 전용)")]
		[SerializeField] private bool _useLocalServer;
		[SerializeField] private string _localAccount = "test";
		[SerializeField] private bool _startNewAccount;	// 플레이할 때마다 계정을 비우고 처음부터 시작한다
		[SerializeField] private float _skipHours = 1f;	// 컴포넌트 메뉴 "시간 건너뛰기" 의 시간

		[Header("사용안함 — 체크 시 서버/로컬 데이터 사용")]
		[SerializeField] private bool _disabled;

		[Header("장착 슬롯 (슬롯 종류 + 아이템 ID)")]
		[SerializeField] private List<DevSlot> _equipSlots = new List<DevSlot>();

		// 장착하지 않고 인벤토리에만 두는 장비 — 장비 화면의 목록/정렬을 보려면 이쪽에 넣는다.
		// slot 은 _equipSlots 와 마찬가지로 표기용이다(실제 착용 부위는 Equipment 테이블 소유).
		[Header("보유 장비 (미장착 — 인벤토리에만 존재)")]
		[SerializeField] private List<DevSlot> _ownedEquipments = new List<DevSlot>();

		[Header("보유 아이템 (소모품·재료 — 아이템 ID + 개수)")]
		[SerializeField] private List<DevItem> _ownedItems = new List<DevItem>();

		[Header("보유 재화 (재화 종류 + 수량)")]
		[SerializeField] private List<DevCurrency> _currencies = new List<DevCurrency>();

		[Header("캐릭터 레벨 (0 = 저장 데이터 그대로)")]
		[SerializeField] private int _characterLevel;

		[Header("룬 보유 (룬 ID + 성급 + 강화도 + 중복 수량)")]
		[SerializeField] private List<DevRune> _runes = new List<DevRune>();

		[Header("룬 슬롯 (룬 ID, 0 = 빈 칸)")]
		[SerializeField] private int[] _runeSlots = new int[RuneRules.SlotCount];

		[Header("코스튬 보유 ID 목록")]
		[SerializeField] private List<int> _ownedCostumes = new List<int>();

		[Header("코스튬 착용 (0 = 미착용, 바디는 기본 코스튬)")]
		[SerializeField] private int _equippedBodyCostume;
		[SerializeField] private int _equippedWeaponCostume;

		// 이 퀘스트를 진행 중으로 시작한다. 이전 퀘스트는 전부 클리어한 것으로 본다 (0 = 저장 데이터 그대로).
		[Header("퀘스트 진행 (진행 중 퀘스트 ID + 처치 카운터, 0 = 지정 안 함)")]
		[SerializeField] private int _questId;
		[SerializeField] private int _questCounter;

		[Header("메일 — 체크 시 시작할 때 열람 기록 초기화")]
		[SerializeField] private bool _resetMailRead;

		[Header("펫 보유 (펫 + 강화 레벨 + 등급)")]
		[SerializeField] private List<DevPet> _pets = new List<DevPet>();

		[Header("펫 장착 (None = 미장착)")]
		[SerializeField] private int _equippedPet;

		[Header("런타임 조회 (읽기 전용)")]
		[SerializeField] private float _viewRefreshInterval = 0.5f;
		[SerializeField] private int _viewCharacterLevel;
		[SerializeField] private int _viewCharacterExp;
		[SerializeField] private List<CurrencyView> _viewCurrencies = new List<CurrencyView>();
		[SerializeField] private List<ItemView> _viewItems = new List<ItemView>();
		[SerializeField] private List<EquipmentView> _viewEquipments = new List<EquipmentView>();

		private EDT.Currency[] _currencyTypes;
		private float _viewTimer;
		private readonly Dictionary<string, string> _overrides = new Dictionary<string, string>();
		private System.Action<DataLoadedEvent> _onDataLoaded;


		protected override void Awake()
		{
			base.Awake();
			if (this != Instance)
			{
				return;
			}

#if UNITY_EDITOR
			if (_useLocalServer == true)
			{
				LocalBackend.Enable(_localAccount, _startNewAccount);
			}
#endif

			_currencyTypes = (EDT.Currency[])System.Enum.GetValues(typeof(EDT.Currency));

			// 서버 없이 실행할 때 개발 데이터를 넣는 용도. 데이터 로드 완료(DataLoadedEvent) 후
			// Account 를 직접 오버라이드한다(인메모리, 비영속).
			_onDataLoaded = onDataLoaded;
			EventManager.Instance.Subscribe<DataLoadedEvent>(_onDataLoaded);
		}

		protected override void OnDestroy()
		{
			if (this == Instance && _onDataLoaded != null)
			{
				EventManager.Instance.Unsubscribe<DataLoadedEvent>(_onDataLoaded);
			}

			base.OnDestroy();
		}

		private void Update()
		{
			_viewTimer += Time.unscaledDeltaTime;
			if (_viewTimer < _viewRefreshInterval)
			{
				return;
			}

			_viewTimer = 0f;
			rebuildViews();
		}

		// ── 개발 데이터 주입 (데이터 로드 후 Account 오버라이드) ───────

		// DataLoadState 가 로드/시작데이터 보정을 마친 뒤 호출된다.
		// 켜져 있으면 인스펙터 구성 데이터로 Account 를 덮어쓴다(메모리만 — save 미호출, Backnd 비오염).
		private void onDataLoaded(DataLoadedEvent evt)
		{
			// 개발 데이터 사용 여부와 무관하다 — 메일 Dim·배지를 처음 상태로 다시 보려는 용도.
			if (_resetMailRead == true)
			{
				resetMailReadAsync().Forget();
			}

			if (_disabled == true)
			{
				return;
			}

			_overrides.Clear();
			InventoryDto inventory = buildInventory();
			Account.Instance.SetInventory(inventory);
			addOverride("USER_INVENTORY", inventory);
			LoadoutDto loadout = buildLoadout();
			Account.Instance.SetLoadout(loadout);
			addOverride("USER_LOADOUT", loadout);
			if (_characterLevel > 0)
			{
				CharacterDto character = buildCharacter();
				Account.Instance.SetCharacter(character);
				addOverride("USER_CHARACTER", character);
			}

			RuneDto runes = buildRunes();
			Account.Instance.SetRunes(runes);
			addOverride("USER_RUNE", runes);
			CostumeDto costume = buildCostume();
			Account.Instance.SetCostume(costume);
			addOverride("USER_COSTUME", costume);
			PetDto pet = buildPet();
			Account.Instance.SetPet(pet);
			addOverride("USER_PET", pet);
			CurrencyDto currency = buildCurrency();
			Account.Instance.SetCurrency(currency);
			addOverride("USER_CURRENCY", currency);
			applyQuest();
			saveOverrides();
			Debug.Log("[DevTester] 개발 데이터 오버라이드 — 장착:" + _equipSlots.Count + "칸, 보유장비:" + _ownedEquipments.Count + "개"
				+ ", 보유아이템:" + _ownedItems.Count + "종, 코스튬:" + _ownedCostumes.Count + "종"
				+ ", 재화:" + _currencies.Count + "종, 펫:" + _pets.Count + "종");
		}

		// 현재 메일 목록의 열람 기록을 지운다. 가짜 공급자는 재시작하면 삭제한 메일도 되살아나 이 목록이 곧 전체다.
		// MainHUD 는 이보다 뒤(필드 진입)에 서므로 배지 초기값이 초기화된 기록으로 잡힌다.
		private async UniTaskVoid resetMailReadAsync()
		{
			(bool cancelled, IReadOnlyList<MailData> mails) = await MailSystem.Provider.GetMailsAsync(this.GetCancellationTokenOnDestroy()).SuppressCancellationThrow();
			if (cancelled == true || mails == null)
			{
				return;
			}

			for (int i = 0; i < mails.Count; i++)
			{
				MailReadLog.Clear(mails[i].id);
			}

			PlayerPrefs.Save();
			Debug.Log("[DevTester] 메일 열람 기록 초기화 — " + mails.Count + "통");
		}

		// 퀘스트 개발 데이터 — _questId 를 진행 중으로 두고 그 이전은 전부 클리어한 것으로 만든다.
		//
		// 해금·NPC 등장 조건은 모두 "clearedQuestId >= 기준" 비교라 questId - 1 이면 이전 체인 전부가 충족된다.
		// 이어서 DataLoadState 가 QuestTracker.OnDataLoaded 를 부르므로 목표가 이미 충족됐으면 거기서 완료 판정된다.
		private void applyQuest()
		{
			if (_questId <= 0)
			{
				return;
			}

			QuestCatalog.BakedQuest baked = QuestCatalog.Get(_questId);
			if (baked == null || baked.isValid == false)
			{
				Debug.LogWarning("[DevTester] 체인에 없는 퀘스트 — 퀘스트 지정을 건너뜁니다: " + _questId);
				return;
			}

			QuestDto dto = new QuestDto();
			dto.clearedQuestId = _questId - 1;
			dto.current.questId = _questId;
			dto.current.counter = (_questCounter > 0) ? _questCounter : 0;
			Account.Instance.SetQuests(dto);
			addOverride("USER_QUEST", dto);
		}

		// ── 로컬 서버 ─────────────────────────────────────────────────

		// 주입한 테이블(테이블 이름 → DTO JSON). 게임이 값을 바꾸기 전에 바로 직렬화해 둔다.
		private void addOverride(string table, object dto)
		{
			_overrides[table] = JsonUtility.ToJson(dto);
		}

		private void saveOverrides()
		{
#if UNITY_EDITOR
			// 로그인에 실패했으면 저장할 계정이 없다.
			if (string.IsNullOrEmpty(LocalBackend.UserKey) == true)
			{
				return;
			}

			LitJson.JsonData data = new LitJson.JsonData();
			Dictionary<string, string>.Enumerator it = _overrides.GetEnumerator();
			while (it.MoveNext())
			{
				data[it.Current.Key] = it.Current.Value;
			}

			LocalBackend.WriteAsync(data).Forget();
#endif
		}

#if UNITY_EDITOR
		// 방치 보상·일일 초기화 확인용 — 다음 로그인 때 게임과 로컬 서버의 시계를 앞으로 돌린다.
		[ContextMenu("로컬 서버 — 시간 건너뛰기")]
		private void skipTime()
		{
			if (isLoggedIn() == true)
			{
				skipTimeAsync().Forget();
			}
		}

		private async UniTaskVoid skipTimeAsync()
		{
			(bool success, string text) = await LocalBackend.SkipTimeAsync(System.TimeSpan.FromHours(_skipHours));
			if (success == false)
			{
				Debug.LogError("[DevTester] 시간 건너뛰기 실패: " + text);
				return;
			}

			Debug.Log("[DevTester] 다음 로그인 때 " + _skipHours + "시간 건너뜁니다");
		}

		private static bool isLoggedIn()
		{
			if (string.IsNullOrEmpty(LocalBackend.UserKey) == false)
			{
				return true;
			}

			Debug.Log("[DevTester] 로컬 서버로 로그인한 뒤에 쓸 수 있습니다");
			return false;
		}

		// 요청 종류별 횟수와 저장소 호출 수 — 뒤끝 요금을 가늠하는 데 쓴다.
		[ContextMenu("로컬 서버 — 요청 통계 출력")]
		private void logStats()
		{
			if (isLoggedIn() == true)
			{
				logStatsAsync().Forget();
			}
		}

		private static async UniTaskVoid logStatsAsync()
		{
			(bool success, string text) = await LocalBackend.PostAsync("/stats", "{}");
			if (success == false)
			{
				Debug.LogError("[DevTester] 요청 통계 실패: " + text);
				return;
			}

			Debug.Log("[DevTester] 요청 통계 " + text);
		}
#endif

		// 코스튬 개발 데이터 — 보유 목록과 착용 ID.
		//
		// CostumeBook 은 보유하지 않은 착용 ID 를 버리므로(서버 데이터 불일치 방어),
		// 여기서는 착용으로 지정한 것을 보유에 자동으로 넣는다. 목록에 두 번 적지 않아도 되게 하려는 것이다.
		// 펫 개발 데이터 — 보유 목록과 장착 ID.
		//
		// PetBook 은 보유하지 않은 장착 ID 를 버리므로(서버 데이터 불일치 방어),
		// 여기서는 장착으로 지정한 것을 보유에 자동으로 넣는다 (buildCostume 과 같은 규약).
		private PetDto buildPet()
		{
			PetDto dto = new PetDto();

			for (int i = 0; i < _pets.Count; i++)
			{
				DevPet src = _pets[i];
				if (src.pet == 0 || containsPet(dto, src.pet) == true)
				{
					continue;
				}

				dto.pets.Add(makePetEntry(src.pet, src.level, src.grade));
			}

			if (_equippedPet != 0 && containsPet(dto, _equippedPet) == false)
			{
				dto.pets.Add(makePetEntry(_equippedPet, 1, EDT.ItemGradeType.None));
			}

			dto.equippedPetId = (int)_equippedPet;
			return dto;
		}

		// 등급이 None 이면 PetEntry 가 테이블의 기본 등급으로 되돌린다 — 여기서는 그대로 넘긴다.
		private static PetEntryDto makePetEntry(int pet, int level, EDT.ItemGradeType grade)
		{
			PetEntryDto entry = new PetEntryDto();
			entry.petId = (int)pet;
			entry.level = (level < 1) ? 1 : level;
			entry.grade = (int)grade;
			return entry;
		}

		private static bool containsPet(PetDto dto, int pet)
		{
			for (int i = 0; i < dto.pets.Count; i++)
			{
				if (dto.pets[i].petId == (int)pet)
				{
					return true;
				}
			}

			return false;
		}

		private CostumeDto buildCostume()
		{
			CostumeDto dto = new CostumeDto();

			for (int i = 0; i < _ownedCostumes.Count; i++)
			{
				int id = _ownedCostumes[i];
				if (id > 0 && dto.owned.Contains(id) == false)
				{
					dto.owned.Add(id);
				}
			}

			if (_equippedBodyCostume > 0 && dto.owned.Contains(_equippedBodyCostume) == false)
			{
				dto.owned.Add(_equippedBodyCostume);
			}

			if (_equippedWeaponCostume > 0 && dto.owned.Contains(_equippedWeaponCostume) == false)
			{
				dto.owned.Add(_equippedWeaponCostume);
			}

			dto.equippedBodyId = _equippedBodyCostume;
			dto.equippedWeaponId = _equippedWeaponCostume;
			return dto;
		}

		// 보유 재화 개발 데이터.
		//
		// Account.SetCurrency 는 Wallet 을 통째로 새로 만들므로 ResourceChangeEvent 가 나가지 않는다.
		// 부팅 시점이라 HUD 가 아직 없어 문제되지 않는다 — 런타임에 바꾸려면 CurrencyManager.SetAmount 를 써야 한다.
		private CurrencyDto buildCurrency()
		{
			CurrencyDto dto = new CurrencyDto();
			for (int i = 0; i < _currencies.Count; i++)
			{
				DevCurrency src = _currencies[i];
				if (src.type == EDT.Currency.None || src.amount < 0)
				{
					continue;
				}

				CurrencyAmountDto existing = findCurrency(dto, src.type);
				if (existing != null)
				{
					existing.amount += src.amount;
					continue;
				}

				CurrencyAmountDto entry = new CurrencyAmountDto();
				entry.currencyId = (int)src.type;
				entry.amount = src.amount;
				dto.amounts.Add(entry);
			}

			return dto;
		}

		private static CurrencyAmountDto findCurrency(CurrencyDto dto, EDT.Currency type)
		{
			for (int i = 0; i < dto.amounts.Count; i++)
			{
				if (dto.amounts[i].currencyId == (int)type)
				{
					return dto.amounts[i];
				}
			}

			return null;
		}

		// 캐릭터 레벨은 누적 경험치에서 파생되므로, 원하는 레벨의 누적값을 역으로 넣는다.
		private CharacterDto buildCharacter()
		{
			CharacterDto dto = new CharacterDto();
			dto.level = _characterLevel;
			dto.totalExp = CharacterRules.GetTotalExp(_characterLevel);
			return dto;
		}

		// 테이블에 없는 룬·중복은 버리고, 성급·강화도는 가질 수 있는 범위로 맞춘다.
		private RuneDto buildRunes()
		{
			RuneDto dto = new RuneDto();
			for (int i = 0; i < _runes.Count; i++)
			{
				DevRune src = _runes[i];
				if (RuneRules.Get(src.runeId) == null || RuneRules.Find(dto, src.runeId) != null)
				{
					Debug.LogWarning("[DevTester] 룬이 없거나 중복 — 건너뜁니다: " + src.runeId);
					continue;
				}

				int star = Mathf.Clamp(src.star, 1, RuneRules.MaxStar);
				int maxLevel = RuneRules.GetMaxLevel(star);
				OwnedRuneDto owned = new OwnedRuneDto();
				owned.runeId = src.runeId;
				owned.star = star;
				owned.level = Mathf.Clamp(src.level, 1, maxLevel > 0 ? maxLevel : 1);
				owned.count = src.count > 0 ? src.count : 0;
				dto.owned.Add(owned);
			}

			for (int i = 0; i < RuneRules.SlotCount; i++)
			{
				int id = (_runeSlots != null && i < _runeSlots.Length) ? _runeSlots[i] : 0;
				if (id != 0 && (RuneRules.Find(dto, id) == null || dto.slots.Contains(id) == true))
				{
					Debug.LogWarning("[DevTester] 보유하지 않았거나 앞 칸과 중복된 룬 — " + i + "번 칸을 비웁니다: " + id);
					id = 0;
				}

				dto.slots.Add(id);
			}

			return dto;
		}

		private InventoryDto buildInventory()
		{
			InventoryDto inventory = new InventoryDto();

			// 장착분이 UID 앞자리를 쓰고(buildLoadout 이 같은 인덱스로 UID 를 계산한다),
			// 보유분은 그 뒤로 이어붙인다 — 두 목록의 UID 가 겹치면 인스턴스가 서로를 덮어쓴다.
			addEquipments(inventory, _equipSlots, true, 0);
			addEquipments(inventory, _ownedEquipments, false, _equipSlots.Count);
			addItems(inventory);

			inventory.nextEquipmentUid = devUid(_equipSlots.Count + _ownedEquipments.Count);
			return inventory;
		}

		// 장비 목록을 인벤토리에 담는다. equipped 면 테이블이 정한 부위에 착용시키고, 아니면 보유만 한다.
		private void addEquipments(InventoryDto inventory, List<DevSlot> sources, bool equipped, int uidOffset)
		{
			for (int i = 0; i < sources.Count; i++)
			{
				DevSlot src = sources[i];
				if (src.itemId <= 0)
				{
					continue;
				}

				Table_Equipment.Row row = Table_Equipment.Get(src.itemId);
				if (row == null)
				{
					Debug.LogWarning("[DevTester] Equipment 행이 없는 아이템 — 건너뜁니다: " + src.itemId);
					continue;
				}

				EquipmentInstanceDto dto = new EquipmentInstanceDto();
				dto.uid = devUid(uidOffset + i);
				dto.itemId = src.itemId;
				dto.grade = (int)(src.grade != ItemGradeType.None ? src.grade : ItemGradeType.Normal);
				dto.level = src.level > 0 ? src.level : 1;
				dto.quality = src.quality;
				dto.equippedSlot = equipped ? (int)row.EquipSlotType : 0;
				inventory.equipments.Add(dto);
			}
		}

		// 스택 아이템을 인벤토리에 담는다. 같은 ID 를 여러 줄에 적으면 개수를 합친다.
		private void addItems(InventoryDto inventory)
		{
			for (int i = 0; i < _ownedItems.Count; i++)
			{
				DevItem src = _ownedItems[i];
				if (src.itemId <= 0 || src.count <= 0)
				{
					continue;
				}

				if (Table_Item.Get(src.itemId) == null)
				{
					Debug.LogWarning("[DevTester] Item 행이 없는 아이템 — 건너뜁니다: " + src.itemId);
					continue;
				}

				OwnedItemDto existing = findItem(inventory, src.itemId);
				if (existing != null)
				{
					existing.count += src.count;
					continue;
				}

				OwnedItemDto dto = new OwnedItemDto();
				dto.itemId = src.itemId;
				dto.count = src.count;
				inventory.items.Add(dto);
			}
		}

		private static OwnedItemDto findItem(InventoryDto inventory, int itemId)
		{
			for (int i = 0; i < inventory.items.Count; i++)
			{
				if (inventory.items[i].itemId == itemId)
				{
					return inventory.items[i];
				}
			}

			return null;
		}

		private LoadoutDto buildLoadout()
		{
			LoadoutDto dto = new LoadoutDto();
			for (int i = 0; i < _equipSlots.Count; i++)
			{
				DevSlot src = _equipSlots[i];
				if (src.itemId <= 0)
				{
					continue;
				}

				// 착용 슬롯은 인스펙터 값이 아니라 테이블이 정한다 — 오타로 엉뚱한 칸에 끼는 것을 막는다.
				Table_Equipment.Row row = Table_Equipment.Get(src.itemId);
				if (row == null || row.EquipSlotType == EquipSlotTypes.None)
				{
					continue;
				}

				if ((int)row.EquipSlotType >= LoadoutDto.SlotCount)
				{
					continue;
				}

				dto.slots[(int)row.EquipSlotType] = devUid(i);
			}

			return dto;
		}

		// 개발 데이터 UID — 인스펙터 순서에 1:1 대응시켜 재현 가능하게 둔다.
		private static long devUid(int index)
		{
			return index + 1;
		}

		// ── 런타임 조회 뷰 갱신 ───────────────────────────────────────

		private void rebuildViews()
		{
			rebuildCharacter();
			rebuildCurrencies();
			rebuildInventory();
		}

		private void rebuildCharacter()
		{
			_viewCharacterLevel = Account.Instance.Character.Level;
			_viewCharacterExp = Account.Instance.Character.TotalExp;
		}

		private void rebuildCurrencies()
		{
			_viewCurrencies.Clear();
			if (CurrencyManager.HasInstance == false)
			{
				return;
			}

			for (int i = 0; i < _currencyTypes.Length; i++)
			{
				EDT.Currency type = _currencyTypes[i];
				if (type == EDT.Currency.None)
				{
					continue;
				}

				CurrencyView view = new CurrencyView();
				view.type = type;
				view.amount = CurrencyManager.Instance.GetAmount(type);
				_viewCurrencies.Add(view);
			}
		}

		private void rebuildInventory()
		{
			Inventory inventory = Account.Instance.Inventory;

			_viewItems.Clear();
			IReadOnlyList<OwnedItem> items = inventory.GetAllItems();
			for (int i = 0; i < items.Count; i++)
			{
				OwnedItem owned = items[i];
				if (owned == null || owned.itemId <= 0)
				{
					continue;
				}

				Table_Item.Row row = Table_Item.Get(owned.itemId);

				ItemView view = new ItemView();
				view.itemId = owned.itemId;
				view.name = (row != null) ? Loc.Get(row.Name) : string.Empty;
				view.count = owned.count;
				_viewItems.Add(view);
			}

			_viewEquipments.Clear();
			IReadOnlyList<EquipmentInstance> equipments = inventory.GetAllEquipments();
			for (int i = 0; i < equipments.Count; i++)
			{
				EquipmentInstance instance = equipments[i];
				Table_Item.Row row = instance.Item;

				EquipmentView view = new EquipmentView();
				view.uid = instance.uid;
				view.name = (row != null) ? Loc.Get(row.Name) : string.Empty;
				view.grade = instance.grade;
				view.level = instance.level;
				view.equippedSlot = instance.equippedSlot;
				_viewEquipments.Add(view);
			}
		}
	}
}
