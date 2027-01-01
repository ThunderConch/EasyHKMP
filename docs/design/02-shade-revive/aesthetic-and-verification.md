# 02-B. Ink & Soul 연출 원칙 & 검증 도구

> **대상 브랜치**: `easy-hkmp` (전 모듈 공통 적용)<br>
> **관련 모듈**: `HybridCoop/Core/SoulFlare*.cs`, `HybridCoop/Core/NativeFx.cs`, `HybridCoop/Testing/VisualShowcase.cs`, `tests/HybridSmoke/`

---

## 1. 시각 언어 — `Ink & Soul` 듀얼 패스 렌더러 (`SoulFlare`)

할로우 나이트는 손그림 2D 잉크선과 부드러운 영혼 발광이 어우러진 게임입니다. 일반 유니티 단색 폴리곤이나 네온 컬러를 쓰면 즉시 "외부 모드 티"가 납니다.

- **팔레트 절제**:
  - `Ink` (`#04050B`): 깊은 공허 먹물 (알파 블렌드 바닥 레이어)
  - `Pearl` (`#F5FCFF`): 순백 영혼 코어 (Additive 발광 레이어)
  - `Blue` / `Mist`: 옅은 창백 영혼 안개
  - `Ember`: 극소수 경고/열기 강조용
- **2×2 수제 브러시 아틀라스**: 하드 엣지 사각형 대신 부드럽게 페더링된 4종 브러시(`Glow`, `Ribbon`, `Streak`, `Halo`)를 동적 메시에 매 프레임 조합해 원작 영혼 이펙트와 이질감 없이 녹아들게 구현.

---

## 2. 사운드 언어 — 100% 원작 네이티브 SFX 레이어링 (`NativeFx`)

외부 MP3/WAV를 덧붙이지 않고, **할로우 나이트 본편에 이미 로드된 SFX 클립(Focus Heal, Dash, Shadow Dash, Take Hit, Impact Tap, Wall Jump 등)**의 볼륨과 피치를 조합해 새로운 효과음을 만듭니다.
- 예: 가면 착지 잔바운스 = `ImpactTap` 피치 상승(`1.28` → `1.46`) 2연타 (`딸그랑… 톡!`, 보스 유리병 폴백은 `1.68` → `1.85`)
- 예: 스톡 순차 리필 = `NailArtChime` (`0.14f`, 미존재 시 `FocusHeal` 폴백) 피치를 `0.92 → 1.44`로 칸마다 상승 (`탁-탁-탁-탁!`)
- 예: 빈사 껍질 부활 폭발(`MaskRattle.Release`) = 본편 네이티브 차임/집중음(`NailArtChime` / `FocusHeal`)을 최우선으로 재생하고, 클립이 없을 때만 합성 폴백 클립 사용

---

## 3. UI 원칙 — 시머 우선, 지연 속삭임 (Shimmer-First, Delayed Whisper)

- **원칙**: 화면을 가리는 큰 모달 창·설명 팝업을 피합니다.
- **시머 우선**: 상호작용 가능한 지점(소환 사인, 영혼 표지판, 빈사 껍질 등)에 다가가면 먼저 **은은한 영혼 빛과 차임음**으로 존재를 알립니다.
- **지연 속삭임**: 키 안내가 꼭 필요한 경우에만 원작 폰트(한국어 명조체 글리프 포함)로 작고 절제된 속삭임 문구만 표시.
- **패널 통일**: F10 호스트 설정·멀티플레이 패널·지도 핀 모두 `Ink & Soul` 단색 테두리 톤으로 통일.
- **파트너 체력 및 보스 아머 다이이제틱 기준 (모드별 경계 분리)**:
  - 본인 체력은 원작 좌상단 가면 HUD + 원작 1칸 위기 연출을 그대로 사용(중복 오라 없음).
  - **일반 Co-op 파트너 몸체 (체력 비율 기준)**: `> 50%` 깨끗(9칸 기준 5~9 · 5칸 기준 3~5) → `25~50%` 옅은 영혼 연기(3~4칸 / 2칸) → `≤ 25%` 또는 `1칸` 칠흑 공허 입자 + 옅은 균열 빛(1~2칸 / 1칸).
  - **결투의 시련 상대 기사 몸체 (절대 잔여 칸 수 기준, 생명혈 포함)**: 총 잔여 체력(`health + healthBlue`)이 **`≥ 5칸` 깨끗**(예: 11칸 중 5칸 남음도 깨끗) → **`3~4칸` 옅은 영혼 연기** → **`1~2칸` 칠흑 공허 입자 + 옅은 균열 빛**(+ 우상단 마름모 미세 떨림).
  - **결투의 시련 보스 아머 균열 (엄격 `<` 비율 경계)**: `ratio ≥ 0.60` 깨끗(`120/200` 깨끗) → `0.25 ≤ ratio < 0.60` 1단계 균열(`119/200` 시작, `50/200` 1단계 유지) → `ratio < 0.25` 2단계 위기 균열(`49/200` 시작).
  - HybridCoop 기본값에서는 `FriendHealth`(머리 위 가면 / 좌측 리스트) 표시를 **기본 OFF**로 두되, 숫자 표시를 원하는 Co-op 유저는 설정에서 켤 수 있음 *(단, 결투의 시련 PvP 중에는 설정과 무관하게 강제 숨김)*.

---

## 4. 검증 인프라 — 눈으로 확인 + 순수 C# 회귀 테스트

### 4.1 `HybridSmoke` (유니티 없는 초고속 결정론 단위 테스트)
- 경로: `tests/HybridSmoke/Program.cs`
- 의도: 게임 실행 없이 `dotnet run` 1초 만에 순수 C# 상태 머신과 정책 계약을 결정론적으로 검증.
- **자동 테스트 범위**:
  - Co-op 코어 (`feat/shade-revive` + `easy-hkmp`): `BenchVisit`, `HybridReadyLobby`, `CarryController` 상태 전이, `BossSummonManager` 상태 전이, `BossAggroEvaluator`(4단계 어그로·캡 `25`·피로도 `-8/s`), `VfxMath`, `AudioRevivePolicies`(`FallenMaskPolicy`, `HitHeadroomState`, `CollectorGlassPolicy`), `HybridCoopPolicies`(`HybridTransportRelay`, `GrimmBanishPolicy`, `PickupRewardResolver`, `RoyalCharmPolicy`, `GivenAwayItemPolicy`, `MonotonicSequenceGate`, `ShadeEpisodeTracker`), `CoopInput`(채팅 차단·배타적 프롬프트·G 탭 캐시)
  - 결투의 시련 (`easy-hkmp` / `feat/trial-of-rivals`): `HybridPacketRouter`(패킷 `208` 필터), `TrialArmorBucket`(지터 방어 40% 캡 & 동일 프레임 대못 허용), `TrialJarState`(4타 호스트 권위·바운드 드리프트), `TrialStockState`, `TrialMatchConfig`(64비트 마스크·리비전 단조성), `TrialSeriesState`(`VoidMatch` 멱등성), `TrialPrepLayout`(무겹침 배치), `TrialDiamondMask`, `TrialCleanupGuard`(UI 예외 격리)
- **실기 QA 필수 경계**: Unity MonoBehaviour 훅(`HeroController`, `PlayMakerFSM`, `Physics2D` 레이캐스트, `ScreenCapture`/렌더링 정렬, 실제 Steam P2P 네트워크 중계)은 `HybridSmoke` 범위 밖이며, [인게임 통합 QA 가이드](../../qa/in-game-qa-guide.md) (`QA-01`~`QA-55`)에서 실기 검증합니다.

### 4.2 `VisualShowcase` (`Ctrl + Shift + F11`, 개발 전용)
- 경로: `HybridCoop/Testing/VisualShowcase.cs`
- 의도: 멀티플레이 파트너 2명을 매번 켜지 않고도 **혼자서 모든 코옵 이펙트·UI·빈사·그림자·소환 사인의 스크린샷을 원클릭으로 캡처**해 시각 품질과 레이아웃 깨짐을 빠르게 검수.
