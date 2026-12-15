---
name: ui-toolkit
description: ProjectOne 의 UI(UI Toolkit 화면·팝업·HUD 위젯·마커, 월드 UI)를 이 게임의 테마·부품·작업 방식대로 만들거나 고친다. "UI 만들어줘", "화면/팝업/창 추가", "HUD 에 ~ 넣어줘", "버튼·탭·칸 디자인", "시안 만들어줘", "UI 가 이상하다/겹친다/떨린다" 같은 요청, 또는 UXML·USS·Hud*·*Popup·*Screen 코드를 새로 쓰거나 손댈 때 사용한다.
---

# UI 작업 (ProjectOne)

UI 는 UI Toolkit(UXML·USS + 일반 C# 클래스)으로 만든다. 이미 정한 테마·부품이 있으니 **새로 고안하기 전에 있는 것을 먼저 찾아 쓴다.**

작업 전에 반드시 읽는다:
- `Shared/Design/UI구조_설계.md` — 층·화면·팝업·컴포넌트·목록·성능 규칙의 최종 기준
- 기능별 설계서 `Shared/Design/*.md` 의 UI 절 (예: 필드 HUD 는 `월드진행_설계.md` 8장)
- 비슷한 기존 화면의 UXML·USS·View 코드 한 벌 (아래 "참고할 기존 화면")

---

## 1. 무엇으로 만드나

| 대상 | 방식 |
|---|---|
| 창·팝업·네비·HUD·알림·화면에 붙는 마커 | UI Toolkit. 층(PanelSettings)은 `UI구조_설계.md` 2.1 |
| 월드에 붙어 따라다녀야 하는 것(머리 위 게이지 등) | UGUI 월드 캔버스 — `UIManager.WorldCanvas` 아래 프리팹(`Prefabs/UI/WorldUI/`, Addressable 그룹 `Prefabs_UI`) |
| 그 밖의 UGUI | 쓰지 않는다. 남은 UGUI 화면은 전환 대상 |

- 화면은 `ToolkitScreen` 상속, 프리팹은 에디터 메뉴 `ProjectOne/UI Toolkit/층·프리펩 전체 만들기`(`ToolkitSetupBuilder`)로 만든다 — 새 화면은 빌더에 등록.
- 컴포넌트는 MonoBehaviour·UXML 템플릿이 아닌 **일반 C# 클래스**(`ItemCellView`, `CostView`, `…Cell`, `Hud…`). 부모 요소를 받아 요소를 찾거나 만들고, 모양은 USS 클래스가 정한다.
- HUD 위젯은 `MainHud.OnBind` 에서 만들고 `OnDestroy` 에서 `Dispose`. 폴링이 필요할 때만 `MainHud.Update` 의 `Tick`.
- 아이콘은 `ToolkitIconLoader`(`SetAsync` = 배경, `LoadAsync` = 스프라이트) — 화면 하나가 로더 하나, 닫힐 때 `ReleaseAll`.
- 월드 좌표를 따라가는 화면 요소는 `Update` 가 아니라 `CinemachineCore.CameraUpdatedEvent` 에서 위치를 잡는다 — Update 에서 잡으면 한 프레임 늦어 떨린다. 월드 오브젝트에 고정된 표시는 아예 월드 UI 로 만든다.

## 2. 테마

- **바이올렛 테마가 기본 외형**이다. 팝업은 루트에 `theme-violet` + `Common/Violet.uss` 링크, 제목줄에 `item-head` 를 붙이면 공용 팝업 틀을 그대로 쓴다. 부품 그림은 `UIToolkit/Violet/`(btn_active/gold/blue/danger_large, btn_equip, slot_round, cell_glow, icon_* 등).
- 모든 UXML 은 `Common/Theme.uss` 를 가져온다. 색은 Theme.uss 변수(`--text`, `--gold`, `--green` …)와 기존 클래스(`.btn--*`, `.chip--*`, `.tab`, `.gauge`, `.popup`, `.cost`)를 쓴다. 화면 USS 에서 색·글꼴 체계를 새로 만들지 않는다.
- 아이템 등급색은 `ItemGradeColorTable`(`Get(grade).border`)에서 가져온다. 하드코딩 금지.
- 화면별로 정한 톤(상점 스티커 카드, 숙련도 카드형, 제작 작업대, 히어로 패스 영역 등)은 해당 화면 USS 가 기준 — 같은 계열 화면을 만들면 그것을 따른다.
- 버튼·탭·프레임 디테일이 필요하면 `Assets/ThirdParty/Layer Lab/`(구매 에셋)의 스프라이트를 색만 입혀 한 장으로 구워 9-slice 로 쓴다(`Tools/pixelui/generate_violet_ui.py` 방식).
- 장비 태생 단계 표기: 배지 `T1`, 문장 `1티어` — ★·N성 금지.

## 3. 글꼴

- **Pretendard 하나.** 본문 SemiBold(`:root` 기본), 제목·버튼·중요 수치는 ExtraBold.
- 외곽선은 `:root` 공통 2px(#0A0814). 외곽선을 켠 글자에는 `-unity-font-style: bold` 를 같이. 30px 미만 글자는 ExtraBold, 외곽선 대신 그림자도 가능.
- 시안(외곽선 없음)대로 만드는 새 글자 클래스는 `-unity-text-outline-width: 0` 을 꼭 넣는다 — 빠뜨리면 2px 가 상속돼 뭉개진다.
- 그림자는 아래로 글자 크기의 약 1/12.
- 월드 UI(TMP)는 `Pretendard-ExtraBold SDF.asset` + `Pretendard-ExtraBold SDF Outline Shadow.mat`.
- 글꼴·크기 체계를 바꾸는 작업은 시안부터.

## 4. 배치 원칙

- HUD 기준 자리(위→아래): 상단 바(재화·메뉴, ~110) / 왼쪽 퀘스트 카드(250~404, 접힘 · 필드에서는 412~) / 위쪽 가운데 필드 정보 판(필드, 보스 배너와 같은 자리 156~924 · 122~400) / 오른쪽 위 미니맵 링(마을·던전, 필드에서는 숨김) / 가운데 보스 배너(뜨면 `hud--boss`) / 하단 네비(~155px) / 궁극기·자동 버튼. 필드에 있는 동안 HUD 루트에 `hud--field` 가 붙는다.
- 요소는 **정한 영역 안에서만** 그린다. 다른 HUD 를 감지해 비켜 가는 배치는 만들지 않는다(다른 UI 를 열고 닫을 때 따라 움직인다).
- ScrollView 에는 반드시 `AddManipulator(new ScrollDragManipulator(sv))`. 탭·필터 클릭 핸들러에서 `scrollOffset = Vector2.zero`.
- 기본 `flex-shrink: 1` 에 주의.

## 5. 작업 순서

1. 비슷한 기존 화면·부품을 찾는다.
2. **시안 여부 판단**
   - 기존 부품 조합, 크기·색·간격 조정, 버그성 수정 → 시안 없이 바로 구현.
   - 구조가 갈리는 선택(목록/탭/격자), 테마에 없는 새 시각 요소 → **시안 2~4안**을 PIL 로 그려 고르게 한다. 실제 아이콘·글꼴(`Art/UI/...`)을 쓰고, 고른 안의 변형을 다시 요청받으면 그 안을 기준으로만 바꾼다.
   - 시안 파일은 저장소 밖 `E:\GameProjects\ProjectOne_시안` 에 저장하고 SendUserFile 로 보여준다. 설계서·주석에 시안 경로를 적지 않는다.
3. 파일 작성은 사용자가 진행하라고 한 뒤에만.
4. 구현 → 컴파일 확인 → 플레이 캡처로 확인 → 결과를 캡처 근거로 보고.
5. 내 작업으로 안 쓰게 된 UXML·USS 클래스·코드·프리팹·Addressable 항목은 같은 작업에서 삭제.
6. 최종 결정만 설계서에 반영(채택 안 한 안·변경 이력은 남기지 않는다).

## 6. Unity 에서 확인할 때 (유니티 CLI)

에디터 조작은 unity-mcp 가 아니라 유니티 CLI 로 한다 — `unity-pipeline` 스킬을 먼저 읽고 `unity command <그룹> <이름> --project-path E:/GameProjects/ProjectOne/ProjectOne` 로 부른다. 여러 줄 코드는 저장소 밖(스크래치패드) .cs 에 써서 `script run --file <절대경로> --entry 클래스.메서드` 로 돌린다.

- **플레이 중에는 USS·UXML, 그리고 USS 가 url() 로 쓰는 텍스처를 고치거나 다시 만들지 않는다** — 리임포트되면 UI Toolkit 화면이 통째로 사라진다. 정지(`script eval "UnityEditor.EditorApplication.isPlaying=false;"`) → 수정 → `asset refresh` → `console status` 로 컴파일 확인 → 플레이.
- 플레이 시작은 `script eval` 로 `Application.runInBackground=true; EditorApplication.isPlaying=true;` (`editor.playmode start`·`script recompile` 이 실패할 때의 우회).
- 게스트 진입: `TitleHUD.onGuestClicked` 리플렉션 호출 → `FindAnyObjectByType<MainHud>() != null` 확인 후 → `ProjectOne.Map.MapNavigator.EnterField(101)`. HUD 생성 전에 넘어가면 필드에 HUD 가 없다.
- 필드 방 이동: `FieldDirector.Instance.TeleportTo(roomId)`(방문한 방만, `CanTeleport` 로 확인), 수호자 조우: `FieldDirector.Instance.StartChallenge()`(`CanChallenge` 일 때).
- HUD 요소는 `ToolkitScreen.Root`(protected)를 리플렉션으로 꺼내 `Q()` 로 찾는다. `script eval` 에서는 `using UnityEngine.UIElements;` 를 맨 앞에 둔다.
- 터치 검증: `PointerDownEvent`/`PointerUpEvent` 를 `GetPooled(new UnityEngine.Event{…})` 로 만들어 `panel.visualTree.SendEvent` 로 보내면 실제 입력 경로로 반응한다.
- 캡처: `capture game_view --width 1080 --height 1920 --output-path Temp/<이름>.png` — 크기를 안 주면 1280x720 으로 찌그러져 나온다. 타이머·연출을 잡을 땐 직전에 `Time.timeScale = 0` 으로 멈춘다. 캡처 파일은 확인 뒤 지운다.
- 작은 요소는 캡처를 PIL 로 잘라 확대해서 본다.

## 7. 성능

- `Q()` 는 바인드 때 한 번. 글자·위치·스타일은 값이 바뀔 때만 쓴다(이전 값 비교, 0.5px 미만 변화 무시).
- 매 프레임 스타일을 바꾸지 않는다. 연출은 USS 전환 + 클래스 토글.

## 참고할 기존 화면

| 유형 | 파일 |
|---|---|
| 메인 HUD·위젯 | `UIToolkit/HUD/MainHud/MainHud.uxml·uss`, `Scripts/UI/HUD/Toolkit/Hud*.cs` |
| 월드 UI | `Scripts/UI/World/InteractionGauge.cs`, `Prefabs/UI/WorldUI/` |
| 바이올렛 팝업 | `UIToolkit/Popups/`, `Common/Violet.uss` |
| 아이템 칸 | `Scripts/UI/Toolkit/Components/ItemCellView.cs`, `UIToolkit/Components/ItemCell.uss` |
| 화면(카드·목록·탭) | `UIToolkit/Screens/`(상점·숙련도·제작·코스튬·펫·장비) |

USS 의 `url()` 상대 경로는 파일 깊이에 맞춘다 — 예: `UIToolkit/HUD/MainHud/MainHud.uss` → `../../../Art/...`.
