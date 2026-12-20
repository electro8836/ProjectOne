using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using BackEnd;
using EDT;
using ProjectOne.Dungeon;
using ProjectOne.Field;
using ProjectOne.Localizing;
using ProjectOne.Shared;
using ProjectOne.RuneBooks;
using ProjectOne.Talents;
using ProjectOne.UserData;
using ProjectOne.Utils;

namespace ProjectOne.Network
{
	// 네트워크 진입점(순수 C# 싱글톤) — 뒤끝 초기화 / 로그인 / 백엔드 함수 호출을 모두 관리한다.
	// 백엔드 함수는 외부에서 직접 호출하지 않고 여기 래핑된 Request* 메서드로만 호출한다(서버 권위).
	public sealed class NetworkManager : Singleton<NetworkManager>
	{
		private readonly BackndFunctionCaller _caller = new BackndFunctionCaller();

		private bool _initialized;

		// 장착 저장 전송 진행 중 가드 — 중복 flush(닫기+pause 동시 등) 방지.
		private bool _loadoutFlushing;
		private bool _stashFlushing;
		private readonly List<long> _stashUidBuffer = new List<long>();
		private bool _lockFlushing;
		private readonly List<long> _lockUidBuffer = new List<long>();
		private bool _appearanceFlushing;
		private bool _questProgressFlushing;

		// 스킬트리 저장 전송 중인 트리 — 실패하면 다시 dirty 로 되돌린다. null 이면 전송 중이 아니다.
		private bool _runeSlotsInFlight;
		private bool _talentInFlight;

		// 정산을 실은 요청이 응답을 기다리는 중 — 정산은 한 번에 하나만 싣는다.
		private bool _fieldSyncInFlight;

		// 응답을 기다리는 필드 정산의 세션 시드와 첫 처치 번호 · 처치 수 · 실은 마지막 방문 번호
		private long _settleSeed;
		private int _settleStart;
		private int _settleCount;
		private int _settleVisitSeq;

		// 지난 접속 처치 정산(RequestFieldSettleSaved)의 응답을 받을 곳 — 원장과 상관없는 배치라 따로 넘긴다.
		private FieldSettleCallback _savedSettleCallback;

		// 정산 응답을 기다리는 동안 미뤄 둔 퀘스트 완료 요청 — 방문 · 처치가 서버에 반영된 뒤에 보내야 목표 판정이 맞는다.
		private QuestCompleteRequest _deferredQuestRequest;
		private ResponseCallback<QuestCompleteResponse> _deferredQuestCallback;

		// 현재 로그인 성공 상태 — 실패해도 게임은 로컬 데이터로 진행 가능.
		public bool IsLoggedIn { get; private set; }

		// 로그인을 한 번이라도 시도해 결과가 나왔는가(성공/실패 무관).
		//
		// 타이틀이 IsLoggedIn 만 기다리면 서버가 죽었을 때 영원히 못 넘어간다.
		// 실패도 "결정된 상태"이므로 흐름은 진행시키고, 서버 데이터 없이 도는 것은 각 상태가 감당한다.
		public bool LoginAttempted { get; private set; }

		// 로그인 요청이 아직 결과를 기다리는 중인가.
		public bool IsLoggingIn { get; private set; }

		// 계정 UUID 보관값 — GetGamerId 참고.
		private string _gamerId = string.Empty;

		private NetworkManager()
		{
			_caller.SetFieldSettleHandler(onFieldSettled);
		}

		// 뒤끝 SDK 초기화(1회, 멱등) — TheBackendSettings 의 키로 로컬 초기화(네트워크 아님).
		public bool Init()
		{
			if (_initialized == true)
			{
				return true;
			}

			BackendReturnObject bro = Backend.Initialize();
			if (bro.IsSuccess() == false)
			{
				Debug.LogError($"[Backnd] 초기화 실패: {bro.GetMessage()}");
				return false;
			}

			_initialized = true;
			Debug.Log("[Backnd] 초기화 성공");
			return true;
		}

		// 뒤끝 공지 · 이벤트는 로그인 때 보낸 언어의 글을 준다(없으면 콘솔 기본 언어). 기본값은 접속 위치로 정해지므로
		// 게임 언어로 바꿔 보낸다. 위치 정보는 로그인할 때 서버에 반영된다 — 로그인 바로 전에 건다.
		private static void applyContentLanguage()
		{
			BackEnd.Functions.LocationProperties location = Backend.LocationProperties;
			location.CustomizeLocationProperties(location.City, location.Country, location.Region, toBackndLanguage(Loc.Language));
		}

		private static string toBackndLanguage(GameLanguage language)
		{
			if (language == GameLanguage.Japanese)
			{
				return "ja-JP";
			}

			if (language == GameLanguage.English)
			{
				return "en-US";
			}

			return "ko-KR";
		}

		// 로그인 — 타입별 핸들러로 위임한다. 초기화가 안 됐으면 먼저 수행.
		public void Login(LoginType type, LoginCallback callback)
		{
			IsLoggingIn = true;
			loginAsync(type, callback).Forget();
		}

		private async UniTaskVoid loginAsync(LoginType type, LoginCallback callback)
		{
			if (Init() == false)
			{
				LoginAttempted = true;
				IsLoggingIn = false;
				callback?.Invoke(false, "초기화 실패");	// 번역 제외
				return;
			}

			applyContentLanguage();

			ILoginHandler handler = createLoginHandler(type);
			if (handler == null)
			{
				LoginAttempted = true;
				IsLoggingIn = false;
				callback?.Invoke(false, $"미지원 로그인 타입: {type}");	// 번역 제외
				return;
			}

			(bool success, string error) = await handler.LoginAsync();
			IsLoggedIn = success;
			LoginAttempted = true;
			IsLoggingIn = false;
			if (success == true)
			{
				Debug.Log($"[Backnd] 로그인 성공({type}) - user: {Backend.UserInDate}");
			}
			else
			{
				Debug.LogError($"[Backnd] 로그인 실패({type}): {error}");
			}

			callback?.Invoke(success, error);
		}

		// 로그인 상태를 지운다 — 타이틀로 돌려보낼 때 쓴다.
		// 지우지 않으면 TitleState 가 이미 로그인된 것으로 보고 곧바로 다음 상태로 넘어간다.
		public void ResetLogin()
		{
			IsLoggedIn = false;
			LoginAttempted = false;
			_gamerId = string.Empty;
		}

		// 계정 UUID(gamerId). SDK 가 프로퍼티로 주지 않아 유저 정보를 한 번 조회해 보관한다.
		// 비로그인이거나 조회에 실패하면 빈 문자열 — 실패는 보관하지 않으므로 다음 호출에 다시 조회한다.
		public string GetGamerId()
		{
			if (IsLoggedIn == false)
			{
				return string.Empty;
			}

			if (string.IsNullOrEmpty(_gamerId) == false)
			{
				return _gamerId;
			}

			BackendReturnObject bro = Backend.BMember.GetUserInfo();
			if (bro.IsSuccess() == false)
			{
				Debug.LogWarning($"[Backnd] 유저 정보 조회 실패: {bro.GetMessage()}");
				return string.Empty;
			}

			LitJson.JsonData row = bro.GetReturnValuetoJSON()["row"];
			if (row == null || row.ContainsKey("gamerId") == false || row["gamerId"] == null)
			{
				Debug.LogWarning("[Backnd] 유저 정보에 gamerId 가 없다.");
				return string.Empty;
			}

			_gamerId = row["gamerId"].ToString();
			return _gamerId;
		}

		// 기기 기록의 주인을 가리는 계정 키. SDK 가 로그인 때 받아 둔 값이라 조회가 없다.
		public string UserKey
		{
			get { return (IsLoggedIn == true) ? Backend.UserInDate : string.Empty; }
		}

		// 로그인 타입 → 핸들러. (Apple/Discord 는 핸들러 추가 시 case 만 늘린다.)
		private ILoginHandler createLoginHandler(LoginType type)
		{
			switch (type)
			{
				case LoginType.Guest:
					return new GuestLoginHandler();
				case LoginType.Google:
					return new GoogleLoginHandler();
				default:
					return null;
			}
		}

		// ── 백엔드 함수 래퍼 ──────────────────────────────────────────────

		// 쉬던 펑션 깨우기 — 첫 호출은 준비 시간만으로 펑션 제한(10초)에 가까워, 무거운 계정 데이터 요청 앞에 보낸다.
		public void RequestWarmup(ResponseCallback<WarmupResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<WarmupRequest, WarmupResponse>(FunctionName.Warmup, new WarmupRequest(), callback, false);
		}

		// 계정 데이터 요청 — 로그인 후 전체 계정 로드.
		public void RequestGetUserData(ResponseCallback<GetUserDataResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			// 로그인 후 데이터 로드는 이미 로딩 화면(LoadingManager) 흐름이라 네트워크 딤은 띄우지 않는다.
			_caller.Invoke<GetUserDataRequest, GetUserDataResponse>(FunctionName.GetUserData, new GetUserDataRequest(), callback, false);
		}

		// 장착 저장 — 8슬롯 전체를 서버가 보유 검증 후 갱신.
		public void RequestSaveLoadout(SaveLoadoutRequest request, ResponseCallback<SaveLoadoutResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			// 필드에서 주운 장비를 장착했을 수 있다 — 배치를 먼저 보내 서버 인벤토리에 넣어 둔다.
			// 장착 저장은 화면 닫기·일시정지 시점의 백그라운드 flush — 딤으로 입력을 막지 않는다.
			_caller.Invoke<SaveLoadoutRequest, SaveLoadoutResponse>(FunctionName.SaveLoadout, request, callback, false, true, takeFieldSettle(true));
		}

		// ── 장착 flush 코디네이터 ─────────────────────────────────────────

		// dirty(미저장 장착 변경)면 8슬롯을 1회 전송한다(화면 닫기·앱 일시정지/종료 트리거).
		// 클릭은 이미 로컬에 낙관적 반영돼 있으므로, 여기선 묶인 변경을 한 번에 보낸다(패킷 절약).
		public void FlushLoadoutIfDirty()
		{
			if (IsLoggedIn == false)
			{
				return;	// 미로그인(Dev/오프라인) — 조용히 무시
			}

			if (_loadoutFlushing == true)
			{
				return;	// 전송 진행 중 — 응답 후 dirty 면 다음 트리거가 재시도
			}

			Loadout loadout = Account.Instance.Loadout;
			if (loadout.IsDirty == false)
			{
				return;	// 변경 없음 — 패킷 0
			}

			SaveLoadoutRequest request = new SaveLoadoutRequest();
			for (int i = 1; i < LoadoutDto.SlotCount; i++)
			{
				request.slots[i] = loadout.GetSlot((EquipSlotTypes)i);
			}

			_loadoutFlushing = true;
			RequestSaveLoadout(request, onLoadoutFlushed);
		}

		// flush 응답 — 성공 시 dirty 해제, 실패 시 dirty 유지(다음 트리거에서 재시도).
		private void onLoadoutFlushed(bool success, SaveLoadoutResponse data, string error)
		{
			_loadoutFlushing = false;
			if (success == true)
			{
				Account.Instance.Loadout.MarkSynced();
			}
			else
			{
				Debug.LogWarning($"[NetworkManager] 장착 저장 실패 — dirty 유지: {error}");
			}
		}

		// ── 보관함 flush 코디네이터 ───────────────────────────────────────

		// dirty(미저장 보관함 이동)면 보관함 UID 전체를 1회 전송한다(화면 닫기·앱 일시정지/종료 트리거).
		public void FlushStashIfDirty()
		{
			if (IsLoggedIn == false || _stashFlushing == true)
			{
				return;
			}

			Inventory inventory = Account.Instance.Inventory;
			if (inventory.IsStashDirty == false)
			{
				return;
			}

			// 필드에서 주운 장비를 보관했을 수 있다 — 배치를 먼저 보내 서버 인벤토리에 넣어 둔다.
			inventory.CollectStashUids(_stashUidBuffer);

			SaveStashRequest request = new SaveStashRequest();
			request.stashUids = _stashUidBuffer.ToArray();

			_stashFlushing = true;
			_caller.Invoke<SaveStashRequest, SaveStashResponse>(FunctionName.SaveStash, request, onStashFlushed, false, true, takeFieldSettle(true));
		}

		// flush 응답 — 성공 시 dirty 해제, 실패 시 dirty 유지(다음 트리거에서 재시도).
		private void onStashFlushed(bool success, SaveStashResponse data, string error)
		{
			_stashFlushing = false;
			if (success == true)
			{
				Account.Instance.Inventory.MarkStashSynced();
			}
			else
			{
				Debug.LogWarning($"[NetworkManager] 보관함 저장 실패 — dirty 유지: {error}");
			}
		}

		// ── 잠금 flush 코디네이터 ─────────────────────────────────────────

		// dirty(미저장 잠금 변경)면 잠근 장비 UID 전체를 1회 전송한다(화면 닫기·앱 일시정지/종료·분해 직전 트리거).
		public void FlushLockIfDirty()
		{
			if (IsLoggedIn == false || _lockFlushing == true)
			{
				return;
			}

			Inventory inventory = Account.Instance.Inventory;
			if (inventory.IsLockDirty == false)
			{
				return;
			}

			// 필드에서 주운 장비를 잠갔을 수 있다 — 배치를 먼저 보내 서버 인벤토리에 넣어 둔다.
			inventory.CollectLockedUids(_lockUidBuffer);

			SaveEquipmentLockRequest request = new SaveEquipmentLockRequest();
			request.lockedUids = _lockUidBuffer.ToArray();

			_lockFlushing = true;
			_caller.Invoke<SaveEquipmentLockRequest, SaveEquipmentLockResponse>(FunctionName.SaveEquipmentLock, request, onLockFlushed, false, true, takeFieldSettle(true));
		}

		// flush 응답 — 성공 시 dirty 해제, 실패 시 dirty 유지(다음 트리거에서 재시도).
		private void onLockFlushed(bool success, SaveEquipmentLockResponse data, string error)
		{
			_lockFlushing = false;
			if (success == true)
			{
				Account.Instance.Inventory.MarkLockSynced();
			}
			else
			{
				Debug.LogWarning($"[NetworkManager] 잠금 저장 실패 — dirty 유지: {error}");
			}
		}

		// ── 룬 ────────────────────────────────────────────────────────────

		// 바뀐 룬 슬롯의 최종 상태를 저장한다(룬 화면 닫기·앱 일시정지/종료 트리거).
		// 서버는 서버 보유 목록으로 검증한다 — 필드에서 주운 룬일 수 있어 배치를 먼저 보낸다.
		public void FlushRuneSlotsIfDirty()
		{
			if (IsLoggedIn == false || _runeSlotsInFlight == true)
			{
				return;
			}

			RuneBook book = Account.Instance.Runes;
			if (book.IsSlotDirty == false)
			{
				return;
			}

			SaveRuneSlotsRequest request = new SaveRuneSlotsRequest();
			request.slots = book.TakeDirtySlots();
			_runeSlotsInFlight = true;
			_caller.Invoke<SaveRuneSlotsRequest, SaveRuneSlotsResponse>(FunctionName.SaveRuneSlots, request, onRuneSlotsFlushed, false, true, takeFieldSettle(true));
		}

		// 실패하면 다시 dirty 로 표시해 다음 트리거에 재전송한다 — 필드 배치가 정산되면 통과한다.
		private void onRuneSlotsFlushed(bool success, SaveRuneSlotsResponse data, string error)
		{
			if (success == false)
			{
				Debug.LogWarning($"[NetworkManager] 룬 슬롯 저장 실패 — 다음에 재전송: {error}");
				Account.Instance.Runes.RestoreDirtySlots();
			}

			_runeSlotsInFlight = false;
		}

		// 룬 강화 묶음 — RuneLevelUpBatcher 가 보낸다.
		public void RequestRuneLevelUp(RuneLevelUpRequest request, ResponseCallback<RuneGrowthResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<RuneLevelUpRequest, RuneGrowthResponse>(FunctionName.RuneLevelUp, request, callback, false, true, takeFieldSettle(true));
		}

		// 룬 성급 승급 — 수량을 소모하므로 묶지 않고, 서버 응답을 받은 뒤 반영한다.
		public void RequestRunePromote(RunePromoteRequest request, ResponseCallback<RuneGrowthResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<RunePromoteRequest, RuneGrowthResponse>(FunctionName.RunePromote, request, callback, true, true, takeFieldSettle(true));
		}

		// 룬 소환 — 재화를 쓰고 추첨은 서버가 한다. 응답을 받은 뒤 반영한다.
		public void RequestRuneSummon(RuneSummonRequest request, ResponseCallback<RuneSummonResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<RuneSummonRequest, RuneSummonResponse>(FunctionName.RuneSummon, request, callback, true, true, takeFieldSettle(true));
		}

		// 스택 아이템 차감(파괴) — 로컬은 이미 뺐다. 묶음 전송은 ItemSpendSender 가 한다(딤 없음).
		// 필드에서 주운 아이템일 수 있다 — 배치를 먼저 보내 서버 인벤토리에 넣어 둔다.
		public void RequestItemSpend(ItemSpendRequest request, ResponseCallback<ItemSpendResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<ItemSpendRequest, ItemSpendResponse>(FunctionName.ItemSpend, request, callback, false, true, takeFieldSettle(true));
		}

		// ── 상점 ──────────────────────────────────────────────────────────

		// 상품 구매(지금은 보물상자만) — 서버가 가격 차감·추첨·지급을 모두 하고 결과를 내려준다.
		public void RequestShopBuy(ShopBuyRequest request, ResponseCallback<ShopBuyResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<ShopBuyRequest, ShopBuyResponse>(FunctionName.ShopBuy, request, callback, true, true, takeFieldSettle(true));
		}

		// ── 우편 ──────────────────────────────────────────────────────────

		// 관리자·랭킹 우편 목록 — 최신순. 배지 확인에도 쓰여 딤을 띄우지 않는다.
		public void RequestMailList(ResponseCallback<MailListResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<MailListRequest, MailListResponse>(FunctionName.MailList, new MailListRequest(), callback, false);
		}

		// 우편 수령 — 서버가 받으면서 첨부를 지급한다. 받은 우편은 목록에서 사라진다.
		public void RequestMailReceive(MailReceiveRequest request, ResponseCallback<MailReceiveResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<MailReceiveRequest, MailReceiveResponse>(FunctionName.MailReceive, request, callback);
		}

		// ── 장비 성장 ─────────────────────────────────────────────────────

		// 강화·승급·전이 — 서버가 공유 규칙으로 검증하고 재화 차감·장비 변경을 저장한다.
		// 필드에서 주운 재화가 서버에 먼저 반영되도록 처치 배치를 앞에 보낸다(SendQueue 순서).
		// 강화는 클라가 미리 적용하고 묶음으로 보낸다(EnhanceBatcher) — 딤을 띄우지 않는다.
		public void RequestEquipmentEnhance(EquipmentEnhanceRequest request, ResponseCallback<EquipmentGrowthResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<EquipmentEnhanceRequest, EquipmentGrowthResponse>(FunctionName.EquipmentEnhance, request, callback, false, true, takeFieldSettle(true));
		}

		public void RequestEquipmentPromote(EquipmentPromoteRequest request, ResponseCallback<EquipmentGrowthResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<EquipmentPromoteRequest, EquipmentGrowthResponse>(FunctionName.EquipmentPromote, request, callback, true, true, takeFieldSettle(true));
		}

		public void RequestEquipmentTransfer(EquipmentTransferRequest request, ResponseCallback<EquipmentGrowthResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<EquipmentTransferRequest, EquipmentGrowthResponse>(FunctionName.EquipmentTransfer, request, callback, true, true, takeFieldSettle(true));
		}

		// 제작 — 재료 조합·기초 제작·티어 올리기. 확률은 서버가 굴린다.
		public void RequestForgeCraft(ForgeCraftRequest request, ResponseCallback<ForgeCraftResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<ForgeCraftRequest, ForgeCraftResponse>(FunctionName.ForgeCraft, request, callback, true, true, takeFieldSettle(true));
		}

		// 재련 — 품질 상승량은 서버가 굴린다.
		public void RequestForgeReforge(ForgeReforgeRequest request, ResponseCallback<ForgeReforgeResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<ForgeReforgeRequest, ForgeReforgeResponse>(FunctionName.ForgeReforge, request, callback, true, true, takeFieldSettle(true));
		}

		// 분해 — 서버가 장비를 없애고 주 재화 일부를 돌려준다.
		// 서버는 저장된 착용·보관 상태로 판정하므로, 아직 보내지 않은 장착·보관함 변경을 앞에 보낸다(SendQueue 순서).
		public void RequestEquipmentDecompose(EquipmentDecomposeRequest request, ResponseCallback<EquipmentDecomposeResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			FlushLoadoutIfDirty();
			FlushStashIfDirty();
			FlushLockIfDirty();
			_caller.Invoke<EquipmentDecomposeRequest, EquipmentDecomposeResponse>(FunctionName.EquipmentDecompose, request, callback, true, true, takeFieldSettle(true));
		}

		// 일괄 분해 — 서버가 장비마다 착용·잠금을 다시 확인하므로 단일 분해와 같은 것을 앞에 보낸다.
		public void RequestEquipmentDecomposeAll(EquipmentDecomposeAllRequest request, ResponseCallback<EquipmentDecomposeAllResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			FlushLoadoutIfDirty();
			FlushStashIfDirty();
			FlushLockIfDirty();
			_caller.Invoke<EquipmentDecomposeAllRequest, EquipmentDecomposeAllResponse>(FunctionName.EquipmentDecomposeAll, request, callback, true, true, takeFieldSettle(true));
		}

		// [임시] 테스트용 — 모든 장비를 최대 등급·최대 강화·최대 품질로 지급받는다. 정식 전환 시 삭제.
		public void RequestDevGrantAllEquipment(ResponseCallback<DevGrantAllEquipmentResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<DevGrantAllEquipmentRequest, DevGrantAllEquipmentResponse>(FunctionName.DevGrantAllEquipment, new DevGrantAllEquipmentRequest(), callback);
		}

		// 분해 조건 저장 — 서버가 이후 지급부터 이 조건으로 자동 분해를 판정한다.
		// 조건을 바꾸기 전의 처치는 옛 조건으로 정산돼야 하므로 처치 배치를 앞에 보낸다(SendQueue 순서).
		// 분해 팝업을 닫을 때의 백그라운드 저장이라 딤을 띄우지 않는다.
		public void RequestSaveDecomposeSetting(SaveDecomposeSettingRequest request, ResponseCallback<SaveDecomposeSettingResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<SaveDecomposeSettingRequest, SaveDecomposeSettingResponse>(FunctionName.SaveDecomposeSetting, request, callback, false, true, takeFieldSettle(false));
		}

		// ── 펫·외형 ───────────────────────────────────────────────────────

		// 펫 강화는 클라가 미리 적용하고 묶음으로 보낸다(PetEnhanceBatcher) — 딤을 띄우지 않는다.
		public void RequestPetEnhance(PetEnhanceRequest request, ResponseCallback<PetGrowthResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<PetEnhanceRequest, PetGrowthResponse>(FunctionName.PetEnhance, request, callback, false, true, takeFieldSettle(true));
		}

		// 펫 승급 — 서버가 검증·차감·변경을 저장하고, 클라는 응답을 받은 뒤 반영한다.
		public void RequestPetPromote(PetPromoteRequest request, ResponseCallback<PetGrowthResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<PetPromoteRequest, PetGrowthResponse>(FunctionName.PetPromote, request, callback, true, true, takeFieldSettle(true));
		}

		// 펫 장착·코스튬 착용이 dirty 면 세 값을 1회 전송한다(펫·코스튬 창 닫기·앱 일시정지/종료 트리거).
		// 클릭은 이미 로컬에 반영돼 있으므로 묶인 변경을 한 번에 보낸다(장착 flush 와 같은 패턴).
		public void FlushAppearanceIfDirty()
		{
			if (IsLoggedIn == false || _appearanceFlushing == true)
			{
				return;
			}

			if (Account.Instance.Pet.IsEquipDirty == false && Account.Instance.Costume.IsDirty == false)
			{
				return;
			}

			SaveAppearanceRequest request = new SaveAppearanceRequest();
			request.equippedPetId = (int)Account.Instance.Pet.Equipped;
			request.costumeWeaponId = Account.Instance.Costume.EquippedWeaponId;
			request.costumeBodyId = Account.Instance.Costume.EquippedBodyId;

			// 전송 시점 값으로 dirty 를 먼저 내린다 — 응답 전에 또 바뀌면 다시 dirty 가 되어 다음 트리거에 보낸다.
			Account.Instance.Pet.MarkEquipSynced();
			Account.Instance.Costume.MarkSynced();

			_appearanceFlushing = true;
			_caller.Invoke<SaveAppearanceRequest, SaveAppearanceResponse>(FunctionName.SaveAppearance, request, onAppearanceFlushed, false);
		}

		// 실패하면 dirty 를 되살려 다음 트리거에 재전송한다.
		private void onAppearanceFlushed(bool success, SaveAppearanceResponse data, string error)
		{
			_appearanceFlushing = false;
			if (success == false)
			{
				Debug.LogWarning($"[NetworkManager] 외형 저장 실패 — 다음에 재전송: {error}");
				Account.Instance.Pet.MarkEquipDirty();
				Account.Instance.Costume.MarkDirty();
			}
		}

		// ── 퀘스트·출석 ──────────────────────────────────────────────────

		// 퀘스트 완료 — 서버가 목표를 판정하고 보상을 굴려 지급한다.
		// 자동 완료는 전투 중에 일어나므로 딤으로 입력을 막지 않는다.
		// 서버는 저장된 값으로 판정하므로 레벨·장비(처치 배치)·장착·묶어 둔 강화를 먼저 보낸다(SendQueue 순서).
		public void RequestQuestComplete(QuestCompleteRequest request, ResponseCallback<QuestCompleteResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			// 앞 정산이 응답 전이면 이번 요청에 방문을 실을 수 없고, 앞 정산에 실린 방문도 아직 서버에 없을 수 있다 — 끝난 뒤 보낸다.
			if (_fieldSyncInFlight == true)
			{
				_deferredQuestRequest = request;
				_deferredQuestCallback = callback;
				return;
			}

			FlushLoadoutIfDirty();
			ProjectOne.Upgrade.EnhanceBatcher.Instance.Flush();
			_caller.Invoke<QuestCompleteRequest, QuestCompleteResponse>(FunctionName.QuestComplete, request, callback, false, true, takeFieldSettle(false));
		}

		// 미뤄 둔 퀘스트 완료를 보낸다 — 이어 보낸 정산이 또 응답 전이면 그 응답까지 기다린다.
		private void sendDeferredQuestComplete()
		{
			if (_deferredQuestRequest == null || _fieldSyncInFlight == true)
			{
				return;
			}

			QuestCompleteRequest request = _deferredQuestRequest;
			ResponseCallback<QuestCompleteResponse> callback = _deferredQuestCallback;
			_deferredQuestRequest = null;
			_deferredQuestCallback = null;
			RequestQuestComplete(request, callback);
		}

		// 처치 카운터가 dirty 면 1회 저장한다(앱 일시정지/종료 트리거). 완료 요청은 카운터를 직접 싣는다.
		public void FlushQuestProgressIfDirty()
		{
			if (IsLoggedIn == false || _questProgressFlushing == true)
			{
				return;
			}

			ProjectOne.Quests.QuestBook book = Account.Instance.Quests;
			if (book.IsCounterDirty == false || book.Current.IsActive == false)
			{
				return;
			}

			SaveQuestProgressRequest request = new SaveQuestProgressRequest();
			request.questId = book.Current.questId;
			request.counter = book.Current.counter;

			// 전송 시점 값으로 dirty 를 먼저 내린다 — 응답 전에 또 바뀌면 다시 dirty 가 되어 다음 트리거에 보낸다.
			book.MarkCounterSynced();

			_questProgressFlushing = true;
			_caller.Invoke<SaveQuestProgressRequest, SaveQuestProgressResponse>(FunctionName.SaveQuestProgress, request, onQuestProgressFlushed, false);
		}

		private void onQuestProgressFlushed(bool success, SaveQuestProgressResponse data, string error)
		{
			_questProgressFlushing = false;
			if (success == false)
			{
				Debug.LogWarning($"[NetworkManager] 퀘스트 진행 저장 실패 — 다음에 재전송: {error}");
				Account.Instance.Quests.MarkCounterDirty();
			}
		}

		// 출석 수령 — 서버가 오늘 수령 여부·일차를 확인하고 보상을 굴려 지급한다.
		public void RequestDailyBonusClaim(DailyBonusClaimRequest request, ResponseCallback<DailyBonusClaimResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<DailyBonusClaimRequest, DailyBonusClaimResponse>(FunctionName.DailyBonusClaim, request, callback, true, true, takeFieldSettle(false));
		}

		// 히어로패스 레벨 보상 수령 — 서버가 센 경험치로 판정한다. 밀린 처치를 먼저 보내 서버 레벨을 따라잡게 한다.
		public void RequestHeroPassClaim(HeroPassClaimRequest request, ResponseCallback<HeroPassClaimResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<HeroPassClaimRequest, HeroPassClaimResponse>(FunctionName.HeroPassClaim, request, callback, true, true, takeFieldSettle(false));
		}

		// ── 용병단 ──────────────────────────────────────────────────────────

		// 의뢰 보고 — 서버가 센 진행도로 판정한다. 밀린 처치를 먼저 보내 서버 진행도를 따라잡게 한다.
		public void RequestContractReport(int slot, ResponseCallback<ContractReportResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			ContractReportRequest request = new ContractReportRequest();
			request.slot = slot;
			_caller.Invoke<ContractReportRequest, ContractReportResponse>(FunctionName.ContractReport, request, callback, true, true, takeFieldSettle(false));
		}

		// 의뢰 교체 — 무료 횟수를 다 썼으면 서버가 다이아를 차감한다.
		public void RequestContractSwap(int slot, ResponseCallback<ContractSwapResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			ContractSwapRequest request = new ContractSwapRequest();
			request.slot = slot;
			_caller.Invoke<ContractSwapRequest, ContractSwapResponse>(FunctionName.ContractSwap, request, callback, true, true, takeFieldSettle(true));
		}

		// 의뢰 수락 — 동시 수락 수는 서버가 확인한다.
		public void RequestContractAccept(int slot, ResponseCallback<ContractAcceptResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			ContractAcceptRequest request = new ContractAcceptRequest();
			request.slot = slot;
			_caller.Invoke<ContractAcceptRequest, ContractAcceptResponse>(FunctionName.ContractAccept, request, callback, true, true, takeFieldSettle(false));
		}

		// 의뢰 포기 — 진행도가 사라진다.
		public void RequestContractAbandon(int slot, ResponseCallback<ContractAbandonResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			ContractAbandonRequest request = new ContractAbandonRequest();
			request.slot = slot;
			_caller.Invoke<ContractAbandonRequest, ContractAbandonResponse>(FunctionName.ContractAbandon, request, callback);
		}

		// 수배 출현 — 수배 런을 받는다. 전투 중이라 딤은 띄우지 않는다.
		public void RequestContractBountyStart(int slot, ResponseCallback<ContractBountyStartResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			ContractBountyStartRequest request = new ContractBountyStartRequest();
			request.slot = slot;
			_caller.Invoke<ContractBountyStartRequest, ContractBountyStartResponse>(FunctionName.ContractBountyStart, request, callback, false);
		}

		// 수배 처치 — 밀린 처치를 먼저 보내 서버 출현 처치 수를 따라잡게 한다. 전투 중이라 딤은 띄우지 않는다.
		public void RequestContractBountySettle(int runId, ResponseCallback<ContractBountySettleResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			ContractBountySettleRequest request = new ContractBountySettleRequest();
			request.runId = runId;
			_caller.Invoke<ContractBountySettleRequest, ContractBountySettleResponse>(FunctionName.ContractBountySettle, request, callback, false, true, takeFieldSettle(false));
		}

		// 승급 시험 입장 — 지금 계급의 시험 런을 받는다.
		public void RequestMercenaryTrialStart(int rank, ResponseCallback<MercenaryTrialStartResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			MercenaryTrialStartRequest request = new MercenaryTrialStartRequest();
			request.rank = rank;
			_caller.Invoke<MercenaryTrialStartRequest, MercenaryTrialStartResponse>(FunctionName.MercenaryTrialStart, request, callback);
		}

		// 승급 시험 종료 — 클리어면 서버가 계급을 올린다. 결과 연출 중이라 딤은 띄우지 않는다.
		public void RequestMercenaryTrialSettle(int runId, bool cleared, ResponseCallback<MercenaryTrialSettleResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			MercenaryTrialSettleRequest request = new MercenaryTrialSettleRequest();
			request.runId = runId;
			request.cleared = cleared;
			_caller.Invoke<MercenaryTrialSettleRequest, MercenaryTrialSettleResponse>(FunctionName.MercenaryTrialSettle, request, callback, false);
		}

		// ── 월드보스 ──────────────────────────────────────────────────────

		// 월드보스 입장 · 재소환 — 무료 입장 또는 배수만큼 소환석을 쓰고 판을 받는다.
		public void RequestWorldBossStart(int bossId, int multiplier, ResponseCallback<WorldBossStartResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			WorldBossStartRequest request = new WorldBossStartRequest();
			request.bossId = bossId;
			request.multiplier = multiplier;
			_caller.Invoke<WorldBossStartRequest, WorldBossStartResponse>(FunctionName.WorldBossStart, request, callback, true, true, takeFieldSettle(true));
		}

		// 월드보스 판 종료 — 처치면 서버가 배수 보상을 굴려 지급한다. 결과 연출 중이라 딤은 띄우지 않는다.
		public void RequestWorldBossSettle(int runId, bool victory, ResponseCallback<WorldBossSettleResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			WorldBossSettleRequest request = new WorldBossSettleRequest();
			request.runId = runId;
			request.victory = victory;
			_caller.Invoke<WorldBossSettleRequest, WorldBossSettleResponse>(FunctionName.WorldBossSettle, request, callback, false);
		}

		// ── 도감 ──────────────────────────────────────────────────────────

		// [모두 받기] — 받을 수 있는 등록 · 처치 단계 보상과 완성 보너스를 서버가 한 번에 준다.
		// 아직 보내지 않은 처치부터 올려 서버 처치 수를 최대한 맞춘다.
		public void RequestCodexClaim(ResponseCallback<CodexClaimResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<CodexClaimRequest, CodexClaimResponse>(FunctionName.CodexClaim, new CodexClaimRequest(), callback, true, true, takeFieldSettle(false));
		}

		// ── 재능 ──────────────────────────────────────────────────────────

		// 바뀐 재능의 최종 상태를 저장한다(재능 화면 닫기·앱 일시정지/종료 트리거).
		// 서버가 레벨로 포인트를 검증하므로 미정산 처치를 함께 실어 레벨을 먼저 따라오게 한다.
		public void FlushTalentIfDirty()
		{
			if (IsLoggedIn == false || _talentInFlight == true)
			{
				return;
			}

			TalentBook book = Account.Instance.Talent;
			if (book.IsDirty == false)
			{
				return;
			}

			string settle = takeFieldSettle(false);
			SaveTalentRequest request = new SaveTalentRequest();
			request.talent = book.TakeDirty();
			_talentInFlight = true;
			_caller.Invoke<SaveTalentRequest, SaveTalentResponse>(FunctionName.SaveTalent, request, onTalentFlushed, false, true, settle);
		}

		// 실패하면 다시 dirty 로 표시해 다음 트리거에 재전송한다 — 필드 배치가 정산되면(서버 레벨이 따라오면) 통과한다.
		private void onTalentFlushed(bool success, SaveTalentResponse data, string error)
		{
			_talentInFlight = false;
			if (success == false)
			{
				Debug.LogWarning($"[NetworkManager] 재능 저장 실패 — 다음에 재전송: {error}");
			}

			Account.Instance.Talent.OnSaved(success);
		}

		// ── 랭킹 ──────────────────────────────────────────────────────────

		// 랭킹 목록 — offset 부터 50명. 첫 페이지(offset 0)에는 내 순위가 함께 온다.
		// 스크롤 중에 이어 받는 다음 페이지는 딤을 띄우지 않는다.
		public void RequestRankList(int offset, ResponseCallback<RankListResponse> callback, bool showOverlay)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			RankListRequest request = new RankListRequest();
			request.offset = offset;
			_caller.Invoke<RankListRequest, RankListResponse>(FunctionName.RankList, request, callback, showOverlay);
		}

		// 다른 유저의 정보 스냅샷.
		public void RequestRankProfile(RankProfileRequest request, ResponseCallback<RankProfileResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			_caller.Invoke<RankProfileRequest, RankProfileResponse>(FunctionName.RankProfile, request, callback);
		}

		// ── 닉네임 ────────────────────────────────────────────────────────

		// 닉네임 변경 — 서버가 규칙·중복을 판정하고 비용을 차감한다.
		public void RequestChangeNickname(ChangeNicknameRequest request, ResponseCallback<ChangeNicknameResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			// 거절 사유(중복 등)는 닉네임 팝업이 직접 안내한다.
			_caller.Invoke<ChangeNicknameRequest, ChangeNicknameResponse>(FunctionName.ChangeNickname, request, callback, true, false, takeFieldSettle(true));
		}

		// ── 필드 처치 배치 정산 ───────────────────────────────────────────

		// 처치 배치(+ 방문 · 사냥 중 사망)만 보낸다 — 주기·일시정지·종료 트리거. 다른 요청이 있으면 그 요청에 싣는다(takeFieldSettle).
		// 응답 전 재호출은 실을 것이 없어 아무것도 보내지 않는다.
		public void FlushFieldBatch()
		{
			string settle = takeFieldSettle(false);
			if (settle == null)
			{
				return;
			}

			_caller.Invoke<FieldSettleRequest, ServerResponse>(FunctionName.FieldSettle, null, null, false, true, settle);
		}

		// 지난 접속에서 정산하지 못한 처치(기기 기록)를 보낸다 — 로그인 직후, 서버가 새 세션을 발급하기 전에만 쓴다.
		public void RequestFieldSettleSaved(long sessionSeed, FieldKillBatchDto kills, FieldSettleCallback callback)
		{
			if (IsLoggedIn == false)
			{
				Debug.LogWarning("[NetworkManager] 미로그인 — 함수 호출 무시");
				callback?.Invoke(null);
				return;
			}

			FieldSettleRequest request = new FieldSettleRequest();
			request.sessionSeed = sessionSeed;
			request.kills = kills;
			request.resume = true;

			_fieldSyncInFlight = true;
			_savedSettleCallback = callback;
			_caller.Invoke<FieldSettleRequest, ServerResponse>(FunctionName.FieldSettle, null, null, false, true, JsonUtility.ToJson(request));
		}

		// 필드 정산 응답을 기다리는 중인가 — 정산은 한 번에 하나만 싣는다.
		public bool IsFieldSettling()
		{
			return _fieldSyncInFlight;
		}

		// 요청에 실을 정산 — 정리가 끝난 처치 · 쌓인 방문 · 사냥 중 사망. 실을 것이 없거나 앞 정산이 응답 전이면 null.
		// 서버는 그 요청보다 먼저 정산하므로, 주운 장비·재화를 쓰는 요청(forSpend)도 정산을 따로 보내지 않아도 된다.
		// forSpend 면 지금 주울 수 있는 드랍을 먼저 줍는다 — 처치는 순서대로만 보낼 수 있어 바닥에 남은 드랍 하나가 뒤를 모두 막는다.
		private string takeFieldSettle(bool forSpend)
		{
			if (IsLoggedIn == false || _fieldSyncInFlight == true)
			{
				return null;
			}

			if (forSpend == true && DropManager.HasInstance == true)
			{
				DropManager.Instance.CollectPickableRewardDrops();

				// 가방이 가득 차 못 줍는 장비가 이미 받은 재화·상자의 정산을 막고 있으면 그 장비는 포기한다.
				if (FieldKillLedger.Instance.HasBlockedGrant() == true)
				{
					DropManager.Instance.DiscardRewardDrops();
				}
			}

			FieldKillLedger ledger = FieldKillLedger.Instance;
			FieldKillBatchDto kills = ledger.BuildBatch();
			int[] visits = FieldProgress.PeekVisits(out int visitSeq);
			FieldDeathDto[] deaths = ledger.PeekDeaths();
			if (kills == null && visits == null && deaths == null)
			{
				return null;
			}

			FieldSettleRequest request = new FieldSettleRequest();
			request.sessionSeed = ledger.Seed;
			request.kills = kills;
			request.visits = visits;
			request.deaths = deaths;

			_fieldSyncInFlight = true;
			_settleSeed = ledger.Seed;
			_settleStart = (kills != null) ? kills.startIndex : 0;
			_settleCount = (kills != null) ? kills.groupIndexes.Length : 0;
			_settleVisitSeq = visitSeq;
			return JsonUtility.ToJson(request);
		}

		// 로딩 시점 세션 교체 — 남은 처치 정산 + 새 시드. 주기 배치(FieldSettle)와 action 이 달라 중복 차단에 걸리지 않는다.
		public void RequestFieldRotate(long sessionSeed, FieldKillBatchDto kills, int[] visits, FieldDeathDto[] deaths, ResponseCallback<FieldRotateResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			FieldRotateRequest request = new FieldRotateRequest();
			request.sessionSeed = sessionSeed;
			request.kills = kills;
			request.visits = visits;
			request.deaths = deaths;
			_caller.Invoke<FieldRotateRequest, FieldRotateResponse>(FunctionName.FieldSessionRotate, request, callback, false);
		}

		// 수호자 조우 승리 — 최초 클리어 보상 + 연결된 방 개방.
		public void RequestFieldRoomClear(int roomId, ResponseCallback<FieldRoomClearResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			string settle = takeFieldSettle(false);
			FieldRoomClearRequest request = new FieldRoomClearRequest();
			request.roomId = roomId;
			fillUnsettledKills(out request.sessionSeed, out request.kills, out request.deaths);
			_caller.Invoke<FieldRoomClearRequest, FieldRoomClearResponse>(FunctionName.FieldRoomClear, request, callback, false, true, settle);
		}

		// 층 완주 보상 — 층의 모든 방을 클리어했으면 층마다 1회.
		public void RequestFieldFloorReward(int fieldId, ResponseCallback<FieldFloorRewardResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			FieldFloorRewardRequest request = new FieldFloorRewardRequest();
			request.fieldId = fieldId;
			_caller.Invoke<FieldFloorRewardRequest, FieldFloorRewardResponse>(FunctionName.FieldFloorReward, request, callback);
		}

		// 오프라인 보상 수령 — 정산을 먼저 실어 서버의 마지막 사냥터 · 게이지를 맞춘 뒤 계산한다(오프라인보상 설계 3장).
		public void RequestOfflineClaim(ResponseCallback<OfflineClaimResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			OfflineClaimRequest request = new OfflineClaimRequest();
			_caller.Invoke<OfflineClaimRequest, OfflineClaimResponse>(FunctionName.OfflineClaim, request, callback, true, true, takeFieldSettle(false));
		}

		// 제단 활성화 — 인장 1개를 쓰고 판을 받는다.
		public void RequestFieldAltarStart(int altarId, int stage, ResponseCallback<FieldAltarStartResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			FieldAltarStartRequest request = new FieldAltarStartRequest();
			request.altarId = altarId;
			request.stage = stage;
			_caller.Invoke<FieldAltarStartRequest, FieldAltarStartResponse>(FunctionName.FieldAltarStart, request, callback, true, true, takeFieldSettle(true));
		}

		// 제단 판 종료 — 성공 판정 · 단계 개방 · 단계 보상.
		public void RequestFieldAltarSettle(int runId, int killCount, bool targetDestroyed, ResponseCallback<FieldAltarSettleResponse> callback)
		{
			if (ensureLoggedIn(callback) == false)
			{
				return;
			}

			FieldAltarSettleRequest request = new FieldAltarSettleRequest();
			request.runId = runId;
			request.killCount = killCount;
			request.targetDestroyed = targetDestroyed;
			_caller.Invoke<FieldAltarSettleRequest, FieldAltarSettleResponse>(FunctionName.FieldAltarSettle, request, callback);
		}

		// 드랍이 정리되지 않아 배치에 못 실린 처치도 게이지 몫은 먼저 반영하게 한다. 그 사이의 사냥 중 사망도 함께 싣는다.
		private static void fillUnsettledKills(out long sessionSeed, out FieldKillBatchDto kills, out FieldDeathDto[] deaths)
		{
			sessionSeed = 0;
			kills = null;
			deaths = null;
			FieldKillLedger ledger = FieldKillLedger.Instance;
			if (ledger.IsActive == true)
			{
				sessionSeed = ledger.Seed;
				kills = ledger.PeekUnsettled();
				deaths = ledger.PeekDeaths();
			}
		}

		// 정산을 실은 요청이 끝났다(BackndFunctionCaller 가 콜백보다 먼저 부른다).
		// 성공이면 반영분을 지운다. 거절(검증 실패·인덱스 불일치)도 nextKillIndex 를 실어 오므로 그 기준으로 정리한다.
		// 통신 실패(result 가 null)나 처리하지 못한 응답(실패인데 번호 없음)이면 원장 · 방문을 그대로 두고 다음 트리거에 다시 보낸다.
		private void onFieldSettled(FieldSettleResult result)
		{
			applyFieldSettled(result);
			sendDeferredQuestComplete();
		}

		private void applyFieldSettled(FieldSettleResult result)
		{
			_fieldSyncInFlight = false;

			if (_savedSettleCallback != null)
			{
				FieldSettleCallback saved = _savedSettleCallback;
				_savedSettleCallback = null;
				saved(result);
				return;
			}

			// 성공이거나, 거절이어도 정리할 번호가 왔으면 서버가 처리한 것이다(방문도 저장됐다).
			bool processed = result != null && (result.success == true || result.nextKillIndex > 0);
			if (processed == true)
			{
				FieldProgress.OnVisitsSynced(_settleVisitSeq);
			}

			// 기다리는 사이 세션이 바뀌었다 — 옛 세션의 처치 번호로 새 세션의 원장을 지우면 안 된다.
			if (FieldKillLedger.Instance.Seed != _settleSeed)
			{
				return;
			}

			if (processed == false)
			{
				Debug.LogWarning($"[NetworkManager] 필드 정산 실패 — 다음에 재전송: {((result != null) ? result.error : "no response")}");
				FieldKillLedger.Instance.OnSendFailed();
				return;
			}

			// 세션 어긋남은 아래에서 다시 맞추므로 경고로만 남긴다.
			if (result.success == false && result.error == FieldSettleResult.StaleSessionError)
			{
				Debug.LogWarning($"[NetworkManager] 필드 정산 거절 — 세션을 다시 맞춘다(nextKillIndex {result.nextKillIndex}): {result.error}");
			}
			else if (result.success == false)
			{
				Debug.LogError($"[NetworkManager] 필드 정산 거절 — 서버 기준으로 정리(nextKillIndex {result.nextKillIndex}): {result.error}");
			}

			if (result.deniedBoxes > 0)
			{
				Debug.LogError($"[NetworkManager] 게이지 상자 {result.deniedBoxes}개를 서버가 인정하지 않았다 — 클라와 서버의 게이지가 어긋났다.");
			}

			FieldKillLedger.Instance.OnSettled(result.nextKillIndex);
			FieldKillLedger.Instance.OnDeathsSettled(result.nextDeathIndex);

			// 시드가 서버와 어긋났다 — 이대로면 이후 처치도 전부 버려진다. 서버 세션을 다시 받는다.
			if (result.error == FieldSettleResult.StaleSessionError)
			{
				FieldSessionRotation.ResyncAsync(CancellationToken.None).Forget();
			}

			// 한 번에 보낼 수 있는 만큼을 채워 보냈고 모두 정산됐다 — 남은 몫을 이어 보낸다.
			if (result.success == true && _settleCount >= FieldKillBatch.MaxPerSettle && result.nextKillIndex >= _settleStart + _settleCount)
			{
				FlushFieldBatch();
			}
		}

		// 미로그인 상태면 즉시 실패 콜백 — 오프라인/Dev 경로(DevTester 는 Account 직접 설정이라 무관).
		private bool ensureLoggedIn<TResponse>(ResponseCallback<TResponse> callback)
			where TResponse : ServerResponse
		{
			if (IsLoggedIn == false)
			{
				Debug.LogWarning("[NetworkManager] 미로그인 — 함수 호출 무시");
				callback?.Invoke(false, null, "not logged in");
				return false;
			}

			return true;
		}
	}
}
