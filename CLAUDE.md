# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## 작업 원칙

### 1. 코딩 전 사고

- 가정은 명시적으로 밝힌다. 불확실하면 묻는다.
- 해석이 여러 가지라면 조용히 선택하지 말고 제시한다.
- 더 단순한 방법이 있으면 먼저 말한다. 필요하면 반론한다.
- 모호한 부분이 있으면 멈추고 무엇이 불명확한지 이름 붙여 질문한다.

### 2. 단순함 우선

- 요청된 것만 구현한다. 투기적 기능 추가 금지.
- 단일 사용 코드에 추상화 금지.
- 요청되지 않은 "유연성"이나 "설정 가능성" 추가 금지.
- 200줄이 50줄로 될 수 있다면 다시 작성한다.

### 3. 최소 변경

- 반드시 필요한 것만 수정한다. 인접한 코드·주석·포맷 "개선" 금지.
- 기존 스타일을 그대로 유지한다 (다르게 하고 싶어도).
- 관련 없는 데드코드를 발견하면 언급만 한다 — 삭제하지 않는다.
- 내 변경으로 생긴 미사용 import/변수/함수는 직접 제거한다.
- 변경된 모든 줄은 사용자 요청으로 직접 추적 가능해야 한다.

### 4. 목표 기반 실행

다단계 작업은 사전에 검증 기준을 포함한 계획을 제시한다:

```
1. [단계] → 검증: [확인 방법]
2. [단계] → 검증: [확인 방법]
```

## 프로젝트 개요

Unity 6.4 / URP 2D 기반 게임 프로젝트. 유니티 프로젝트 루트는 `ProjectOne/`, 실제 작업 코드는 전부 `ProjectOne/Assets/Project/` 아래에 있다.

- **네임스페이스 루트**: `ProjectOne`
- **언어**: C# / 주석은 한국어
- **들여쓰기**: 탭
- **비동기**: 시간 기반 단순 대기는 코루틴, 외부 I/O·Addressables 등 실제 비동기 작업은 UniTask

## 코딩 규칙

- 변수명/함수명: camelCase
- 비공개 필드: `_` 접두사 (예: `_ownerPool`, `_isReleased`)
- 인스펙터 노출: `public` 대신 `[SerializeField]` 사용
- 조건문: 단일 라인이어도 `{}` 항상 붙이기
- 람다식: 꼭 필요한 경우 외 사용 금지 — 콜백은 메서드 그룹으로 연결
- `foreach` 사용 금지 — 인덱스 `for` 사용

## UI 작업

- UI(화면·팝업·HUD·마커·월드 UI)를 만들거나 고칠 때는 먼저 `ui-toolkit` 스킬(`.claude/skills/ui-toolkit/SKILL.md`)과 `Shared/Design/UI구조_설계.md` 를 읽고 그 테마·부품·작업 순서를 따른다.

## 커밋 규칙

- 커밋 메시지 제목은 `[양대용] ` 접두사로 시작한다
  - 예: `[양대용] 탭 전환 시 화면 튐 해소 + 창 참조카운트 누수 수정`
- 제목·본문 모두 한국어로 작성
- 본문은 필요할 때만 작성하고, 변경이 여러 갈래면 `- ` 불릿으로 요약한다

### 커밋 전 점검 (필수)

커밋 요청을 받으면 바로 커밋하지 않고 다음 순서를 따른다. 문서만 바뀐 작은 커밋도 예외가 아니다.

1. 이번 작업의 파일만 스테이징한다.
2. 새 에이전트 `commit-reviewer`(`.claude/agents/commit-reviewer.md`)에게 점검을 맡긴다. 프롬프트에는 사용자가 요청한 작업 내용만 적고, 문제가 없다는 식의 결론은 적지 않는다. 에이전트 목록에 없으면 범용 에이전트에게 그 파일을 읽고 그대로 따르게 한다.
3. **가능** 판정이면 `git write-tree` 값이 점검한 트리와 같은지 확인한 뒤 커밋·푸시하고, 남은 [권장]·[참고]를 사용자에게 알린다. 값이 다르면 다시 점검한다.
4. **수정 후 커밋 권장** 판정이면 커밋하지 않고 문제와 수정 방향을 보고한 뒤 사용자의 답을 기다린다. 고친 뒤에는 새 에이전트로 다시 점검한다.
5. "점검 대상 없음"이 나오면 커밋하지 않고 스테이징부터 확인한다.
6. 에이전트를 쓸 수 없어 점검하지 못했으면 커밋하지 않고 그 사실을 알린다.

### 포트폴리오 기록 (커밋 후)

커밋·푸시가 끝나면 노션 "ProjectOne 포트폴리오 기록"(page `439d7532e64681a28c1ae506335c19a5`)에 작업을 남긴다. `git commit` 실행 시 훅(`.claude/hooks/portfolio-reminder.js`)이 이 절차를 상기시킨다.

1. 허브 페이지를 열어 하위 페이지 제목 목록을 본다.
2. 이번 커밋이 어느 쪽인지 판단한다.
   - **새 시스템 추가**: 새 하위 페이지를 만들어 무엇을 왜 어떻게 만들었는지 설명과 함께 바로 쓴다. 같은 시스템을 여러 커밋에 걸쳐 단계별로 만드는 중이면 그 페이지를 갱신한다.
   - **기존 시스템의 개편·리팩터링**(구조나 방식이 바뀜): 새 하위 페이지를 만든다. 옛 페이지는 지우지 않는다. 어떤 문제나 이유로 바꿨는지, 이전 방식에서 무엇이 어떻게 바뀌었는지, 그 결과 어떤 효과를 얻었는지를 적는다.
   - **기록 안 함**: 버그 수정, 수치·데이터 조정, 문서·에셋 변경처럼 시스템 구조에 변화가 없는 커밋. 페이지를 건드리지 않고 사용자에게 한 줄로 알린다.
3. 하위 페이지는 허브에 적힌 틀(한 줄 요약 / 배경·문제 / 해결 방식 / 기술 키워드 / 결과 / 관련 커밋)을 따른다. 기술 키워드에는 디자인 패턴·알고리즘·자료구조 이름을 쓰고, 결과에는 측정한 수치가 있으면 적는다. 코드로 확인되지 않은 내용은 쓰지 않는다.
4. 무엇을 갱신·생성했는지 사용자에게 페이지 이름으로 알린다.

## 폴더 구조

```
ProjectOne/Assets/Project/Scripts/
  Core/
    Audio/      AudioManager, AudioSfxHandle (FMOD)
    Event/      EventManager, EventChannel, Events.cs
    Managers/   ResourceManager (+ Editor/AddressableHelper)
  GamePlay/
    Combat/     Damage, HitDetector (IDamageable)
    Projectile/ Projectile, ProjectileData, ProjectilePool, ProjectileLauncher, Trajectory/
    Unit/       UnitBase, Hero, Attribute/, Movement/, Animation/
  Utils/
    Pooling/    PoolBase<T>, IPoolable
    Singleton/  Singleton<T>, MonoSingleton<T>
```

## 아키텍처

### 싱글톤 (`Utils/Singleton/`)

매니저 계열은 모두 CRTP 싱글톤 위에 얹혀 있다. 두 종류가 있으니 용도에 맞게 선택한다.

- `Singleton<T>` — 순수 C# 싱글톤. Holder 중첩 클래스 + `Activator.CreateInstance(nonPublic: true)`로 지연 초기화. 생성자는 `protected`로 막는다. 예: `EventManager`.
- `MonoSingleton<T>` — MonoBehaviour 싱글톤. `Awake`에서 중복 인스턴스 자동 파괴 + `DontDestroyOnLoad`. 씬에 없으면 런타임에 `GameObject`를 생성해 붙인다. 하위 클래스가 `Awake/OnDestroy`를 오버라이드할 땐 반드시 `base.Awake()`/`base.OnDestroy()` 호출. 예: `ResourceManager`, `AudioManager`.

### 이벤트 시스템 (`Core/Event/`)

타입 기반 pub/sub. `EventManager`(순수 C# 싱글톤)가 `Dictionary<Type, object>`로 `EventChannel<T>`를 관리한다.

```csharp
// 이벤트 정의 — Events.cs에 readonly struct로 추가
public readonly struct SomeEvent { public readonly int Value; ... }

// 구독 / 발행 / 해제
EventManager.Instance.Subscribe<SomeEvent>(OnSomeEvent);
EventManager.Instance.Publish(new SomeEvent(...));
EventManager.Instance.Unsubscribe<SomeEvent>(OnSomeEvent);
```

- 모든 이벤트는 `Events.cs`에 `readonly struct`로 정의
- 핸들러는 반드시 `OnDestroy`에서 `Unsubscribe` 호출 (메서드 그룹으로 등록 — 람다 금지)

### 오브젝트 풀 (`Core/Pooling/`)

`PoolBase<T>`는 Unity `ObjectPool<T>` 래퍼. 새 풀 클래스는 `PoolBase<T>`를 상속하고 `CreateItem()`만 구현한다.

```csharp
public class MyPool : PoolBase<MyItem>
{
  [SerializeField] private MyItem _prefab;
  protected override MyItem CreateItem() => Instantiate(_prefab, transform);

  public MyItem Spawn(...)
  {
    MyItem item = GetFromPool();
    item.Initialize(...);
    item.OnActivate();
    return item;
  }
}
```

풀링 대상 MonoBehaviour는 `IPoolable`을 구현해야 한다 (`OnActivate` / `OnDeactivate`).  
`PoolBase`는 Awake에서 `capacity`만큼 예열(prewarm)한다.

### 투사체 시스템 (`Gameplay/Projectile/`)

- `ProjectileData` (struct): 속도·수명·방향·시작위치 등 값 타입으로 전달
- `Projectile`: `IPoolable` 구현, Update에서 직접 이동, 수명은 코루틴으로 관리
- `ProjectilePool`: `PoolBase<Projectile>` 구현, `Spawn()` 외부 API 제공
- `ProjectileLauncher`: 씬에 배치되어 `ProjectilePool.Spawn()`을 호출하는 진입점
- `Trajectory/`: 직선·유도·포물선 이동 방식 변형 (구현 예정)

### 리소스/Addressables (`Core/Managers/ResourceManager.cs`)

Addressables 위에 얹은 참조카운트 캐시. 같은 `address`를 여러 곳에서 `Acquire`/`Release` 해도 핸들은 한 번만 로드/해제된다. 동시 로드는 내부 `UniTaskCompletionSource`로 직렬화된다.

```csharp
T asset = await ResourceManager.Instance.AcquireAsync<T>(address, ct);
// ... 사용 ...
ResourceManager.Instance.Release(address); // 참조카운트 0이 되면 실제 해제
```

- 인스턴스(GameObject)는 캐시 대상이 아님 → `AddressableHelper.InstantiateAsync` 직접 사용
- 라벨 단위 사전로드는 `PreloadByLabelAsync` + `ReleasePreloaded` 쌍으로
- 씬 전환 시 `ReleaseAll()`로 일괄 정리

### 오디오 (`Core/Audio/`)

`AudioManager`(`MonoSingleton`)가 진입점. 재생은 전부 FMOD Studio 이벤트다 (Unity 내장 오디오는 꺼져 있다 — `AudioSource`/`AudioClip` 은 소리가 나지 않는다).

- FMOD Studio 프로젝트: `ProjectOne/FMOD/ProjectOne_FMOD/`. 이벤트를 추가·수정하면 Studio 에서 뱅크를 빌드해야 Unity 에 반영된다
- SFX: `PlaySFX(name, baseVolume)` → `event:/SFX/<name>`. 테이블·테마의 SFX 값이 곧 `<name>` 이다. 피격음은 `PlaySFXThrottled`
- BGM: `PlayBGM(name, fade)` / `StopBGM(fade)` → `event:/BGM/<name>`. 페이드 길이는 이벤트의 AHDSR 로 정한다
- 볼륨: FMOD 버스 3개(`bus:/`, `bus:/BGM`, `bus:/SFX`)에 건다. 재생 중인 소리에도 즉시 반영된다
- 이벤트가 없는 이름은 1회 경고 후 조용히 무시한다
- 볼륨은 `PlayerPrefs`(`MasterVolume` / `BGMVolume` / `SFXVolume`)로 자동 저장/복원

### Unit / Combat (`GamePlay/Unit/`, `GamePlay/Combat/`)

- `UnitBase`(abstract, `IDamageable`) → `Hero` 등 구체 유닛. 컴포지션으로 `Attribute`, `UnitMover`, `UnitAnimator`를 둔다.
- 데미지는 `DamageInfo`를 `in` 매개변수로 전달 (`TakeDamage(in DamageInfo)`).
- 충돌 판정은 `HitDetector`가 담당.