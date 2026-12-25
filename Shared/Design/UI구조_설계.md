# UI 구조 설계 (UI Toolkit)

> 2D 탑다운 방치형 핵앤슬래시 (Unity 6.4, 세로 1080 x 1920)
> 관련 문서: `스킬성장시스템_설계.md`, `아이템시스템_설계.md`
> **이 문서는 UI 전체를 UI Toolkit 으로 옮긴 뒤의 목표 구조와 전환 순서를 정의한다.** 월드 공간 UI(머리 위 게이지·피해 숫자)는 범위 밖이다.
> 빌드 구조 개편(무기 3종 · 특수공격 · 마나 · 룬 · 특성 5종)은 `빌드컨셉_지침.md` 가 기준이다. 무기 3종 · 특수공격 · 마나와 룬(20종 · 강화도 · 성급 · 소환)은 구현했고, 특성 5종과 스탯 21종 정리(지침 3.2)도 구현했다. 마나 바는 머리 위 체력바(`Prefab_HeroHp`) 아래에 붙였다(UGUI 월드 캔버스, `UnitHealthBar` 의 마나 게이지 칸).

---

## 1. 개요

### 1.1 원칙

- **그리는 층만 바꾼다.** 창 스택·Addressables 참조카운트·MVP(Presenter + IView)는 그대로 쓰고, View 만 UI Toolkit 으로 교체한다.
- **화면 수만큼 패널을 만들지 않는다.** 층(Layer)마다 UIDocument 하나, 화면은 그 루트에 붙였다 뗀다.

### 1.2 유지하는 것

| 대상 | 역할 |
|---|---|
| `UIManager` (MonoSingleton) | 층 관리, 창 스택, 팝업 스택, 뒤로가기, 네트워크 딤 |
| `UIScreen` | 모든 화면의 수명 주기(`OnOpenAsync` / `OnCloseAsync` / `HidesNavigationBar`) |
| `UIScreenCatalog` | 화면 ID → Addressable 주소 |
| `Presenter<TView>` / `IView` | Passive View MVP. Presenter 가 결정하고 View 는 그리기와 입력 이벤트만 |

---

## 2. 층(Layer) 구성

### 2.1 층 목록

`UIManager` 아래에 층마다 UIDocument 하나를 둔다. 화면 UI 는 전부 이 층에 붙고, 화면용 UGUI Canvas 는 없다.

| 층 | PanelSettings | 정렬 | 내용 |
|---|---|---|---|
| HUD | `PanelSettings_HUD` | 90 | 조이스틱, 메인 HUD, 획득 로그, 던전 HUD(시험 HUD · 도전 콘텐츠 HUD), 던전 메시지, 타이틀 |
| Window | `PanelSettings_Window` | 200 | 전체 창(장비·스킬·상점 …) |
| Navigation | `PanelSettings_Navigation` | 300 | 하단 네비게이션 바 |
| Popup | `PanelSettings_Popup` | 350 | 팝업, 툴팁 |
| System | `PanelSettings_System` | 400 | 알림 메시지, 방치 모드, 네트워크 딤 |
| Loading | `PanelSettings_Loading` | 999 | 로딩 화면 — 층 구조의 유일한 예외 |
| World | (UGUI WorldSpace Canvas 유지) | — | 머리 위 게이지 |
| World | (캔버스 없음, 정렬 레이어 `UI` 순서 1000 ~ 1003) | — | 피해 숫자, 회복 · MISS · BLOCK |

- HUD 층 안에서는 붙는 순서가 곧 위아래다: 조이스틱 → 메인 HUD → 획득 로그 → 던전 HUD → 던전 메시지. 획득 로그는 창과 팝업을 가리지 않는다. HUD 의 빈 곳은 `pickingMode = Ignore` 라 터치가 맨 아래 조이스틱까지 내려간다.
- 타이틀(`TitleHUD`)은 2.Title 씬에 놓인 화면이라 `Start` 에서 `UIManager.AttachToHudLayer` 로 스스로 붙고, 씬이 내려가면 떨어진다.
- 로딩 화면(`LoadingUI`)은 `LoadingManager` 가 UIManager 와 따로 띄우고 모든 UI 를 덮어야 해서, 층에 붙지 않고 자기 UIDocument 를 가진다.
- 모든 PanelSettings 는 기준 해상도 1080 x 1920 · Expand 다 — 어느 비율에서도 이 크기보다 작아지지 않는다. 긴 화면(20:9)은 폭 1080 그대로 세로가 2400 으로 늘고, 넓은 화면(태블릿)은 세로 1920 그대로 가로가 는다.
- 모든 PanelSettings 는 테마 `Theme.tss`(기본 테마 + `Theme.uss`)를 쓴다. 층 루트에 바로 붙는 요소(툴팁·네트워크 딤)도 테마를 받는다. 각 UXML 도 `<Style>` 로 `Theme.uss` 를 가져온다.
- 층 루트는 `pickingMode = Ignore` 로 두어 빈 곳의 입력을 아래 층으로 통과시킨다. 자식 UIDocument 는 `UIManager.Awake` 시점에 루트가 없으므로 층을 처음 쓸 때 설정한다.
- 안전 영역(노치 · 홈 막대)은 `SafeArea` 가 `Screen.safeArea` 를 UI 단위로 바꿔 들고, `ToolkitScreen` 이 자기 컨테이너를 그 크기로 줄인다. 값이 바뀔 때만 다시 맞춘다. 화면 USS 에서는 신경 쓰지 않는다.
  - 화면 끝까지 채워야 하는 요소에는 `safe-bleed` 클래스를 붙인다. 팝업 딤(`.popup__dim`)과 전체창(`.screen`) 뒤의 검은 바탕은 자동으로 채운다.
  - 층 루트의 padding 으로는 처리하지 않는다 — 절대 배치한 자식은 부모의 padding 을 무시한다.

### 2.2 입력

- EventSystem 은 `UIManager` 가 하나 보장한다.
- 클릭음은 층 루트에 올라오는(bubble) `ClickEvent` 하나를 걸어 일괄로 낸다. 버튼마다 연결하지 않는다.
  - 대상: `Button`, 탭(`.tab` · `.nav-tab` — 탭 소리), 버튼이 아닌데 누르는 요소(`.sfx-click` — 아이템 칸·목록 행 등. 클릭 콜백을 걸 때 이 클래스도 붙인다).
  - 소리는 FMOD 이벤트다(`UIManager._clickSfx` / `_tabClickSfx`).
  - 끌어서 스크롤한 뒤의 클릭은 `ScrollDragManipulator` 가 삼키므로 소리가 나지 않는다.
- 모바일 게임이라 hover 표시를 쓰지 않는다. `Theme.uss` 가 기본 테마의 버튼 hover·눌림 배경을 같은 강도로 덮고, 색 배경 버튼은 화면 USS 에서 `:hover:enabled` 로 자기 색을 다시 지정한다.
- 뒤로가기(안드로이드 뒤로 · Esc)는 `UIManager` 가 받아 **맨 위 팝업 → 맨 위 창 → 종료 확인** 순으로 하나씩 닫는다. 로딩 · 응답 대기 · 방치 모드에서는 무시한다.
  - 기본 동작은 이름이 `close` 인 버튼을 누른 것과 같다(`ToolkitScreen.OnBackPressed`). 그 버튼이 없는 창은 그대로 닫는다. 새 팝업은 닫기 버튼 이름을 `close` 로 짓고, 그럴 수 없으면 재정의한다.
  - 화면 안에 먼저 닫을 것(장비 보관함 · 스킬 상세 · 지도 설정)이 있는 창과, 닫기 버튼 이름이 다른 팝업(닉네임 변경 · 보상 · 월드보스 결과)은 재정의한다. 계속하기(사망) 화면은 뒤로가기로 닫히지 않는다.

---

## 3. 화면(창)

### 3.1 ToolkitScreen

```csharp
// UI Toolkit 화면의 베이스. UIDocument 를 갖지 않고, UIManager 가 넘겨준 층 루트에 붙는다.
public abstract class ToolkitScreen : UIScreen
{
	[SerializeField] private VisualTreeAsset _layout;

	protected bool IsBound { get; }			// OnBind 가 끝났는가 (Update·OnDestroy 에서 거른다)
	protected VisualElement Root { get; }

	public void Attach(VisualElement layerRoot);	// 처음이면 _layout 을 생성해 OnBind 호출, 층 루트에 붙인다
	public void Detach();							// 층 루트에서 뗀다 (OnDestroy 가 부른다)
	protected void PlayPopupOpen();				// .popup 표시 + 한 프레임 뒤 .popup--open

	// Q()·입력 연결·Presenter 연결은 여기서 한 번만 한다
	protected abstract void OnBind(VisualElement root);
}
```

- 화면은 계속 프리펩(Addressable)이다. 캐릭터 미리보기처럼 MonoBehaviour 부품이 필요한 화면이 있기 때문이다.
- `UIManager.OpenWindowAsync` 는 프리펩을 UIManager 아래에 생성한 뒤 Window 층 루트에 `Attach` 한다. 닫을 때는 파괴(→ `Detach`)·Release 한다.
- 상시 UI 도 같은 방식이다: 조이스틱·메인 HUD·획득 로그·던전 HUD·던전 메시지 → HUD 층, 네비게이션 바 → Navigation 층, 알림 메시지 → System 층.
- View 는 `ToolkitScreen` 을 상속하고 화면의 `IView` 를 구현한다.

### 3.2 View 규칙

- 화면 문구는 직접 적지 않고 키로 적는다 — UXML 은 `text="#키"`, 코드는 `Loc.Get(Localization.키)` (`다국어_설계.md` 4장).
- View 는 표시 메서드와 입력 이벤트(`event Action<...>`)만 노출한다. 판단은 Presenter 가 한다.
- 콜백은 메서드 그룹으로 연결한다(람다 금지). 요소별 식별값은 `userData` 에 붙인다.
- 상태 표시는 USS 클래스 켜고 끄기(`EnableInClassList`)로 한다. 인라인 스타일은 너비 비율·배경 이미지처럼 값이 데이터인 경우에만 쓴다.

---

## 4. 팝업

### 4.1 공통 진입점

팝업은 두 경로로 연다.

- **결과형 공용 팝업** — `ShowPopupAsync` 하나로 연다. 공용 확인 · 방 정보 · 설정 · 오픈소스 고지 팝업이 쓴다.
- **화면별 팝업** — 인자·결과 모양이 팝업마다 달라 `UIManager.ShowXxxPopupAsync` 를 둔다. 프리펩 생성은 `spawnPopup` 이 하고 `ToolkitScreen` 이면 Popup 층에 붙인다. 같은 팝업이 겹쳐 열리지 않도록 팝업별 취소 토큰을 하나씩 둔다.

```csharp
public enum UIPopupId { None, Common, RoomInfo, Settings, OpenSource, Continue }

// 결과를 await 로 받는다. 닫힘·취소 시 Release 까지 처리한다.
UniTask<TResult> ShowPopupAsync<TPopup, TArgs, TResult>(UIPopupId id, TArgs args, CancellationToken ct, TResult loadCancelledResult = default)
	where TPopup : UIPopup<TArgs, TResult>;
```

```csharp
public abstract class UIPopup<TArgs, TResult> : ToolkitScreen
{
	public UniTask<TResult> ShowAsync(TArgs args, CancellationToken ct);
	protected abstract void OnShow(TArgs args);
	protected virtual TResult CancelledResult { get; }	// 취소·닫기로 끝났을 때의 결과 (프리펩 로드 중 취소는 loadCancelledResult)
	protected void Close(TResult result);				// 내부 UniTaskCompletionSource 완료
}
```

- `UIPopupCatalog` 가 `UIPopupId` → 주소를 소유한다(`UIScreenCatalog` 와 같은 방식).
- 결과가 없는 팝업은 `TResult` 로 빈 구조체 `NoResult` 를 쓴다.
- 팝업은 Popup 층 루트에 붙는다. 서로 다른 팝업은 겹쳐 열 수 있다.
- 타이틀 복귀(`ResetForTitle`)는 떠 있는 팝업을 모두 취소한다.

### 4.2 열고 닫는 연출

- 레이아웃 최상위에 `.popup`(딤 + 창)을 둔다. 틀 스타일(`.popup` · `.popup__dim` · `.popup__window` · `.popup__head` · `.popup__buttons`)은 `Theme.uss` 에 있다.
- 열림은 `UIPopup` 이 `.popup` 을 표시한 뒤 한 프레임 뒤에 `.popup--open` 을 붙여 USS 전환을 건다(같은 프레임에 붙이면 전환이 생략된다).
- 닫힘은 결과 확정 즉시 파괴한다.

### 4.3 설정

메뉴 팝업의 [설정] 이 연다(`SettingsPopup`). 한 장을 스크롤하며, 바꾸는 즉시 적용 · 저장된다.

| 묶음 | 항목 | 값의 주인 |
|---|---|---|
| 소리 | 전체 · 배경음 · 효과음 (0 ~ 100) | `AudioManager` |
| 전투 | 조이스틱 위치 고정, 기본공격 사거리 표시, 스킬 범위 표시, 피해 숫자 표시, 화면 흔들림 | `SettingsManager` |
| 화면 · 언어 | 프레임 30 / 60 (기본 60), 언어 | `SettingsManager` |
| 정보 | 버전(`Application.version`), 오픈소스 고지 | — |

- 값은 이 기기에만 저장한다. 소리는 막대를 끄는 동안 적용만 하고, 기기 저장은 팝업이 닫힐 때 한 번 한다.
- 피해 숫자를 끄면 회복 · MISS · BLOCK 도 뜨지 않는다.
- 언어를 바꾸면 확인을 받고 타이틀로 돌아간다 (`다국어_설계.md` 3.2).
- 오픈소스 고지의 본문은 `Popups/Settings/OpenSourceNotices.txt` 다. 게임에 넣는 서드파티가 늘면 저장소 루트의 `THIRD_PARTY_NOTICES.md` 와 함께 고친다.

### 4.4 방치 모드

메뉴 팝업의 [방치 모드] 가 켠다(`UIManager.OpenIdleModeAsync` · `IdleModeScreen`). **필드에서만** 켤 수 있고, 저절로 켜지지 않는다.

- 사냥은 그대로 돌고 화면만 검게 덮는다. 시계, 방치한 시간, 층 · 방 이름과 방 게이지, 방치를 시작한 뒤 얻은 골드 · 경험치 · 처치 · 장비 수, 가방 칸 수를 1초마다 바뀐 것만 고친다. 자동 분해된 장비도 센다.
- 대박 보상(`보상시스템_설계.md` 7.1)이 나오면 최근 3개를 금색 글자로 남긴다.
- 부담 줄이기 — 카메라의 `cullingMask` 를 비우고 아래 층(HUD ~ Popup)을 숨긴다. 프레임은 30, 화면은 3프레임에 한 번만 그린다. 해제하면 모두 되돌린다.
- 필드 정산을 5분이 아니라 30분마다 보낸다(서버 요금). 대박 보상은 바로 보낸다 (`뒤끝서버시스템_설계.md` 7장).
- 자동전투가 꺼져 있으면 방치하는 동안만 켠다.
- 방치 중 히어로가 쓰러지면 계속하기 화면 없이 부활해 이어서 사냥한다. 방 게이지 감소는 똑같이 적용된다.
- 푸는 방법은 아래 손잡이를 오른쪽 끝까지 미는 것뿐이다. 팝업이 떠야 하거나 다른 곳으로 이동하면 저절로 풀린다.

### 4.5 공지 · 이벤트

데이터는 뒤끝 공지 · 이벤트를 클라가 직접 읽는다 (`뒤끝서버시스템_설계.md` 7장 "공지 · 이벤트").

**접속 때 띄우는 순서** — 앱을 켜고 처음 필드에 들어갈 때 한 번만. 맵 이동 · 재입장으로 필드 씬을 다시 불러올 때는 띄우지 않는다.
1. 오프라인 보상 팝업 (`오프라인보상_설계.md`)
2. 이벤트 배너 — 진행 중인 이벤트를 하나씩 연달아 띄운다. "오늘 하루 보지 않기"를 누른 이벤트는 건너뛴다
3. 공지창 — 안 본 공지가 있을 때만

**이벤트 배너 팝업** (`EventBannerPopup`)
- 배너 이미지 한 장 + [바로가기](콘솔에 링크를 넣은 이벤트만, 버튼 이름은 콘솔 값) + [닫기] + "오늘 하루 보지 않기"(누르면 기록하고 닫힌다)
- 배너 폭은 창 안쪽(880)에 맞추고 높이는 그림 비율대로, 최대 1100 — 넘으면 그 안에 비율대로 줄인다
- [바로가기]는 바깥 링크를 연다

**공지창** (`NoticePopup`) — 메뉴 팝업 4줄째의 [공지사항] 이 연다. 위에 [공지 | 이벤트] 탭.
- 공지 탭: 위에 제목 목록, 누르면 아래에 본문. 링크가 있는 공지는 본문 아래 링크 버튼(이름은 콘솔 값, 비면 [바로가기]). 버튼 자리는 링크가 없어도 비워 두어 탭 · 공지를 바꿔도 창 높이가 같다. 본문을 연 공지는 본 것으로 기록한다
- 이벤트 탭: 진행 중인 이벤트 제목 목록, 누르면 이벤트 배너 팝업
- 접속 때 자동으로 열면 안 본 공지 중 가장 최신 공지의 본문을 펼친 채 연다
- 안 본 공지가 있으면 메뉴 버튼과 [공지사항] 칸에 알림 점을 띄운다

**메뉴 팝업의 콘텐츠 버튼** — [균열] · [증명의 전장] · [콜로세움] · [룬석 광산]. 뒤의 셋은 오늘 큰 보상이 남은 버튼과 HUD 메뉴 버튼에 알림 점을 띄운다.

**증명의 전장 · 콜로세움 · 룬석 광산 화면** — 구성은 `도전콘텐츠_설계.md` 5장.
- 콘텐츠 화면(`ChallengePopup`)과 결과 화면(`ChallengeResultPopup`)은 세 콘텐츠가 함께 쓰는 팝업이다. 인자(`Challenge.ID`)로 배경 · 색 · 내용을 바꾼다
- 전투 HUD(`ChallengeHud`)는 HUD 층에 붙고, 떠 있는 동안 메인 HUD 위쪽의 겹치는 요소를 숨긴다

**메뉴 팝업 4줄째** — 공지사항. 쿠폰 · 고객 문의처럼 게임 밖 운영 기능을 같은 줄에 더한다.

---

## 5. 재사용 컴포넌트

컴포넌트는 MonoBehaviour 도 UXML 템플릿도 아닌 **일반 C# 클래스**다. 부모 요소를 받아 자기 요소를 코드로 만들거나 레이아웃에서 찾고, 화면은 `Bind…` 만 호출한다. 모양은 USS 클래스가 정한다.

| 컴포넌트 | 내용 | 쓰는 곳 |
|---|---|---|
| `ItemCellView` | 등급 틀·배경·아이콘·분류 배지·레벨·개수·품질 막대·잠금·장착 표시 | 장비·보관함·보상·상점·분해·우편 첨부 |
| `CostView` | 재화 아이콘 + 수량(부족하면 빨강) | 강화·제작·상점 비용 |
| `HoldRepeatManipulator` | 누르고 있으면 반복 클릭 | 수량 증감 버튼 |
| `ScrollDragManipulator` | 드래그 스크롤 + 드래그 뒤 클릭 막기 | 스크롤 목록 |
| `PreviewLock` | 미리보기형 잠금 — 잠긴 콘텐츠의 행동 버튼을 회색 + 자물쇠 배지로, 그 위에 해금 조건 띠. 모양은 `Components/PreviewLock.uss`(화면 USS 뒤에 링크) | 작위 팝업(승급 시험) |
| `…Cell` / `…Row` | 화면 전용 목록 칸(상점 상품·코스튬·펫·우편·랭킹·퀘스트·출석·패스) | 각 화면 |
| `Hud…` | 메인 HUD 위젯(재화·히어로 정보·맵·퀘스트·버프·보스 배너. 마나 바는 HUD 가 아니라 머리 위 체력바 아래) | 메인 HUD |

- 아이콘은 `ToolkitIconLoader` 로 Addressable 스프라이트를 개별 로드하고, 화면이 닫힐 때 일괄 Release 한다. 화면 하나가 로더 하나를 갖고 컴포넌트에 넘긴다.
- 컴포넌트 안에서 매 프레임 갱신하지 않는다. 값이 바뀔 때만 다시 그린다.
- 자기 이벤트를 직접 받는 HUD 위젯(`Hud…`)은 화면(`MainHud`)이 만들고 정리(`Dispose`)한다. 폴링이 필요한 것만 화면의 `Update` 가 `Tick` 을 불러 준다.

---

## 6. 스타일

### 6.1 테마

- 모든 UXML 이 `Common/Theme.uss` 를 `<Style>` 로 가져온다. `Theme.uss` 는 색 변수, 글꼴, 도트 부품(9-slice), 버튼·칩·게이지·팝업 틀 공통 클래스를 가진다.
- 도트 부품은 `UIToolkit/Pixel/` 에 있고 `Tools/pixelui/generate_pixel_ui.py` 가 생성한다. 도트 1칸 = 4px(`-unity-slice-scale: 4px`).
- 화면별 USS 는 그 화면 배치만 다룬다. 색·글꼴을 화면 USS 에서 새로 정하지 않는다.

### 6.2 글꼴

- **Pretendard** 하나만 쓴다(없는 한자·가나는 대체 글꼴이 그린다 — `다국어_설계.md` 6장). 본문은 SemiBold(`:root` 기본), 제목·버튼·중요 정보는 ExtraBold.
- 외곽선은 `:root` 공통 2px(#0A0814) 한 곳에서 정한다. 외곽선을 켠 글자에는 `-unity-font-style: bold` 를 같이 건다.
- 외곽선 없이 그릴 글자 클래스는 `-unity-text-outline-width: 0` 을 명시한다(넣지 않으면 2px 가 상속된다).
- 30px 보다 작은 글자는 ExtraBold. 그림자는 아래로 글자 크기의 약 1/12.
- 월드 UI(TextMeshPro)는 `Pretendard-ExtraBold SDF` + `Pretendard-ExtraBold SDF Outline Shadow` 재질을 쓴다.
- 레벨·수치 강조는 배경 칩 없이 숫자만 크게 금색, 단위·접두어(`Lv.`, `/ 최대`)는 작은 기본색으로 쓴다.

---

## 7. 목록

| 경우 | 방식 |
|---|---|
| 개수가 적고 고정(장착 칸, 스킬 칸) | UXML 에 미리 배치 |
| 수십 개 이하(스킬 목록) | 요소를 만들어 두고 재사용(풀) |
| 많아질 수 있음(가방, 우편, 랭킹) | `ListView` 가상화. 격자는 한 줄에 N 칸씩 묶은 행을 항목으로 쓴다 |

- 스크롤은 `ScrollDragManipulator` 로 드래그 스크롤을 붙인다. 모든 ScrollView 가 이것을 쓴다.
  - 내용이 보이는 영역보다 작으면 움직이지 않는다. 마우스 끌기는 스크롤 범위 안으로만 옮기고, 터치는 누를 때마다 Elastic(넘치면 튕김) / Clamped 를 고른다.
  - 범위는 `verticalScroller` 의 값으로 판단한다(줄바꿈 격자는 내용 컨테이너 높이가 실제 내용과 다르다).
- 스크롤 영역을 감싼 틀의 안쪽 여백은 틀 테두리보다 두껍게 둔다(도트 석판 `px-paper` 는 26px 이상) — 얇으면 스크롤 중인 칸이 테두리 위에 비친다.

---

## 8. 성능 규칙

- `Q()` 는 `OnBind` 에서 한 번만 한다.
- 글자·너비는 값이 바뀔 때만 쓴다. HUD 처럼 자주 갱신되는 값은 이전 값을 들고 비교한다.
- 매 프레임 스타일을 바꾸지 않는다. 애니메이션(접기·사라짐·팝업 열림)은 USS 전환을 쓰고, 코드는 클래스만 붙이고 뗀다.
- HUD 의 폴링 위젯(버프)은 0.1초 간격으로 읽고, 남은 시간 글자는 정수 초가 바뀔 때만 쓴다.
- 프로파일러로 HUD 의 UI Toolkit 갱신 비용(Layout·Repaint)을 확인한다.

---

## 9. 폴더 구조

```
Assets/Project/UIToolkit/
  Common/       Theme.tss · Theme.uss · PanelSettings_* (층 5종 + Loading)
  Components/   ItemCell.uss
  Pixel/        도트 9-slice 부품 (pixelui 생성)
  Equipment/ · Skill/     장비·스킬 화면
  Screens/      Title/ · Shop/ · Craft/ · Costume/ · Pet/ · Map/
  Popups/       Popups.uss(공통) · Common/ · Settings/ · Reward/ · ItemInfo/ · Mail/ · Ranking/ · Quest/ · Dungeon/ …
  HUD/          MainHud/ · Joystick/ · Dungeon/ · Navigation/ · Notice/ · SystemLog/ · IdleMode/ · Loading/

Assets/Project/Scripts/UI/
  Core/         UIManager · UIScreen · UIScreenCatalog · UIPopupCatalog · LoadingUI · MVP/
  Toolkit/      ToolkitScreen · SafeArea · UIPopup · ToolkitIconLoader · ScrollDragManipulator · Components/ · Editor/
  Screen/ · Popup/ · HUD/ · Notice/   화면별 View 와 Presenter (HUD/Toolkit/ 에 Hud… 위젯)
```

---

## 10. UGUI 로 남기는 것

| 대상 | 이유 |
|---|---|
| 머리 위 게이지·리스폰 타이머 (`UIManager._worldCanvas` 등 World Space) | 월드 좌표에 붙어 유닛을 따라간다 |
| 개발용 모션 보기(`DevMotionViewer`, Dev 씬) | 게임에 들어가지 않는 개발 도구다 |

화면 UI 는 전부 UI Toolkit 이다. 새 화면 UI 에 UGUI 를 쓰지 않는다.

### 10.1 피해 숫자

전투 이벤트를 받아 띄우는 입구는 `DamageTextManager` 하나다.

| 종류 | 그리는 방법 | 모양을 정하는 곳 |
|---|---|---|
| 몬스터 일반 · 치명타, 히어로 피격 | `DamageNumberBatch` — 떠 있는 숫자 전부를 한 메시로 묶어 한 번에 그린다 | `DamageTextManager` 프리팹의 `DamageNumberBatch` (색 · 등장 배율 · 떠오르는 높이) |
| 회복 · MISS · BLOCK | DamageNumbersPro 프리팹 | `Prefabs/UI/FloatingText/` |

- 동시에 뜨는 수를 제한하지 않는다. 버퍼가 모자라면 두 배로 늘리고, 한 번 늘린 뒤로는 메모리를 새로 할당하지 않는다.
- 겹치면 몬스터 일반 → 치명타 → 히어로 피격 순으로 위에 그리고, 같은 종류는 나중에 뜬 것이 위다.
- 글자 모양과 간격은 시작할 때 TextMeshPro 로 0 ~ 9 를 한 번 만들어 복사해 둔다. 글꼴을 바꾸면 자동으로 따라간다.
- 표기는 유효 숫자 7자리까지다. 그 아래 자리는 반올림해 0 으로 채운다 (`12345678` → `12345680`).
- 씬이 로드되면 떠 있던 숫자를 모두 지운다.

---

## 11. 전환 순서

| 단계 | 내용 | 완료 기준 |
|---|---|---|
| 0. 기반 | 층 UIDocument 5개, `ToolkitScreen`, `UIPopup` + `ShowPopupAsync`, 공통 컴포넌트. 장비·스킬 화면을 이 구조로 이전 | UGUI 창과 UI Toolkit 창이 섞여 열려도 그리는 순서·입력·뒤로가기가 정상 |
| 1. 창 | 상점 · 월드 · 제작 · 코스튬 · 펫 | 화면별 플레이 확인 |
| 2. 팝업 | 공통 → 보상 → 아이템 정보 → 나머지 | 팝업별 플레이 확인 |
| 3. 상시 UI | 네비게이션 바 · 알림 메시지 · 로딩 · 네트워크 딤 | 층 정렬 확인 |
| 4. HUD | 메인 HUD · 획득 로그 · 조이스틱 | 필드·보스 전투에서 확인 |
| 5. 나머지 | 타이틀 · 승급 시험(HUD·메시지·이어하기) | 타이틀 로그인, 시험 입장~종료 확인 |
| 6. 정리 | 옛 UGUI 화면·부품 스크립트와 프리펩, UIManager 의 화면 Canvas 삭제 | 화면 UI 에 `UnityEngine.UI` 사용처 없음, 컴파일 확인 |

- 층·프리펩은 에디터 메뉴 `ProjectOne/UI Toolkit/층·프리펩 전체 만들기`(`ToolkitSetupBuilder`)로 만든다. 새 UI Toolkit 화면·팝업을 추가하면 이 빌더에 함께 등록한다.

### 11.1 스냅샷 도구

- 에디터 메뉴로 화면별 샘플 데이터를 채워 1080 x 1920 PNG 로 찍는 도구를 둔다(편집 모드 렌더).
- 전환 단계마다 화면을 찍어 배치가 깨졌는지 확인한다. 글자 크기·테마를 바꿀 때도 전 화면을 다시 찍는다.
