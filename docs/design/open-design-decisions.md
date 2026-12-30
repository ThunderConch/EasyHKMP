# EasyHKMP 기획 · 배포 의사결정 필요 사항 (Open Decisions)

> **최종 갱신**: 2026-12-31 (`feat/shade-revive` `c99a6b6` / `feat/trial-of-rivals` 최신 커밋)  
> **용도**: 코드 버그가 아닌 **기획·밸런스·배포 정책 선택이 필요한 항목**을 한 곳에 모았습니다. 리뷰어 라운드 중 새로운 기획 결정 항목이 나오면 이 문서에 계속 누적됩니다.

---

## 1. 배포 · 브랜치 · 릴리스 전략

### `D-01` 기본 브랜치(`easy-hkmp`) 통합 순서
- **배경**: 현재 기본 브랜치 `easy-hkmp`(`f02ca04`)에는 구버전 Co-op 로직(보스 HP `1.8x`, 빈사 고착 등)이 남아 있고, 최신 개선은 `feat/shade-revive`와 `feat/trial-of-rivals`에 있습니다.
- **선택지**:
  - **A안 (추천)**: 1차로 `feat/shade-revive` → `easy-hkmp` 머지(안정된 Co-op + 그림자 부활 v1 공개) → 결투 인게임 QA 완료 후 `feat/trial-of-rivals` 머지.
  - **B안**: `feat/trial-of-rivals`(Shade 포함)를 한 번에 `easy-hkmp`로 머지해 통합 v1 출시.
- **결정**: `[ ] A안` / `[ ] B안`

### `D-02` GitHub Releases 바이너리 업로드 시점 (404 해소)
- **배경**: 인게임 `Updater.cs` 및 macOS/Linux 1-Click 설치기 다운로드 경로가 `ThunderConch/EasyHKMP` Releases를 가리키고 있습니다. 아직 릴리스가 발행되지 않아 현재는 404가 반환됩니다.
- **선택지**:
  - **A안 (추천)**: 2인 인게임 QA 통과 직후 첫 태그(예: `v3.0.0-easy24-hybrid13`)로 `EasyHKMP-Installer.exe`, `.command`, `.sh`, `EasyHKMP.zip` 일괄 업로드.
  - **B안**: 내부 테스터 배포용 Pre-release(`v3.0.0-easy24-hybrid13-rc1`)를 먼저 발행해 설치기/업데이터(`QA-01`~`QA-04`)까지 실제 URL로 검증.
- **결정**: `[ ] A안` / `[ ] B안`

### `D-03` 구버전 Hollow Knight (`1.5.78`) 병행 지원 여부
- **배경**: 현재 패키징과 빌드는 최신 Steam 버전(`1.5.12620`) 단일 기준이며, 구버전 `1.5.78` 감지 시 한글/영문 안내("스팀 베타를 '없음(최신)'으로 변경")를 출력합니다.
- **선택지**:
  - **A안 (추천)**: v1은 `1.5.12620` 단독 지원 유지 (베타 전환 안내로 대응, 유지보수 부담 최소화). *(확정 시 미지원 1.4.x 구버전 안내 문구 `install.ps1:354`/`install-linux.sh:498`/`install-mac.sh:594`의 `$oldest` 권장도 `'None' (1.5.12620)`으로 함께 통일)*
  - **B안**: `1.5.78` 참조 DLL을 별도 확보해 듀얼 빌드(`HKMP/` + `HKMP-1.5.12620/`)를 인스톨러에 동시 내장.
- **결정**: `[ ] A안` / `[ ] B안`

### `D-04` macOS (`.command`) / Linux (`.sh`) 배포 패키징 형태
- **배경**: 브라우저에서 단일 스크립트(`.command` / `.sh`)를 직접 받으면 OS 보안 정책상 실행 권한(`chmod +x`)이 제거되거나 macOS Gatekeeper 경고가 발생할 수 있습니다.
- **선택지**:
  - **A안 (추천)**: 단일 파일 유지 + 릴리스 노트에 1줄 실행 안내(`우클릭 → 열기` / `chmod +x`).
  - **B안**: macOS/Linux만 실행 비트가 보존되는 `.tar.gz`/`.zip`으로 감싸 배포 (단, "압축 해제 없는 1-Click" 원칙과 트레이드오프).
- **결정**: `[ ] A안` / `[ ] B안`

### `D-05` `README.md` / `installer/README.txt` 업스트림 링크 정리 수준 *(URL 통일 완료)*
- **현재 상태**: `README.md`, `installer/README.txt`, `installer/README-manual.txt`, `docs/HKMP.md`의 모든 다운로드·이슈·문서 링크는 이미 `ThunderConch/EasyHKMP`로 통일 완료되었습니다 *(잔여 `Connor-Kasper` 참조는 `HKMP/Util/UserCount.cs:23` 1건뿐이며 `D-11`에서 별도 추적 중)*.
- **남은 선택** *(본문 개편 범위는 `D-13`과 통합 결정)*:
  - **A안 (추천)**: 포크 출처 크레딧(LGPL-2.1 준수)은 명확히 유지하면서, `README.md` 본문을 HybridCoop·그림자 부활·결투의 시련·1-Click 설치기 중심으로 개편(`D-13`).
  - **B안**: 현재 링크만 통일된 업스트림 구조 README 유지 + 상단 포크 배너만 추가.
- **결정**: `[ ] A안` / `[ ] B안`

### `D-06` 1-Click 설치기 순정 복원(Uninstall) 기능
- **현재 상태**: v1은 설치 전용, 자동 순정 복원은 **v2로 분리 확정**.
- **확인**: v1 릴리스 노트에 수동 제거 경로(`Managed/Mods/HKMP` 삭제) 안내만 포함할지 확인.

---

## 2. 게임플레이 · 시스템 기획 선택

### `D-07` 조니의 축복 중간 합류 시 오라 분모 정밀도
- **배경**: 현재 `FriendHealth`는 네트워크 패킷을 변경하지 않고 관측된 최고 총 체력(`_peakTotal`) + 하한 `7`로 조니의 축복 비율을 계산합니다. 풀피에서 시작해 피격되는 정상 플레이에서는 100% 정확하지만, **조니 착용자가 이미 크게 맞은 상태(예: 13→6칸)로 처음 방에 합류**하면 `6/7(85%)`로 근사 표시됩니다.
- **선택지**:
  - **A안 (추천)**: 현행 유지 (패킷 단순성 유지, 실제 멀티플레이에서는 방 진입 전 풀피 또는 직전 관측으로 대부분 정확).
  - **B안**: `PlayerHealth` 패킷에 `MaxLifeblood (1 byte)`를 추가해 어떤 중간 합류 상황에서도 100% 정확한 분모 표시.
- **결정**: `[ ] A안` / `[ ] B안`

### `D-08` 솔로 표지판(`Room_Colosseum_01`)의 비-Hybrid 방 접속 정책
- **배경**: 솔로로 투기장 4번째 표지판을 눌러 연 인게임 오버레이는 현재 **HybridCoop 방만 허용**하고, 일반 HKMP 방에 접속하면 안내 메시지 후 자동 연결 해제합니다 (인게임 중 메인 메뉴 세이브 슬롯 화면 호출로 인한 크래시 방지).
- **선택지**:
  - **A안 (추천)**: 현행 유지 (결투의 시련은 HybridCoop 전용 기능).
  - **B안**: 일반 HKMP 방 선택 시 "타이틀 화면으로 이동해 참가" 안내 추가.
- **결정**: `[ ] A안` / `[ ] B안`

### `D-09` 결투의 시련 — Host 15초 `OfferEntry` 타임아웃 후 재초대 정책
- **배경**: 현재 Host가 자동 결투 초대를 1회 발송하면 `PendingMenuLaunch = false`로 해제되며 `OfferEntry` 타임아웃은 `15초`입니다. Guest가 `PendingMenuLaunch = true`로 로딩 중이었다면 15초 안에 로딩이 끝나는 즉시 자동 수락되지만, 15초를 넘기면 타임아웃됩니다.
- **선택지**:
  - **A안 (추천 · 현행 구현)**: 1회 자동 발송 유지(15초 초과 시 표지판 재상호작용). Guest도 결투 경로로 들어온 경우만 자동 수락, 일반 접속 Guest는 `F`로 동의.
  - **B안**: Host 측 `PendingMenuLaunch`를 `AcceptEntry` 수신 시까지 유지해 15초 타임아웃 후에도 자동 재초대.
- **결정**: `[ ] A안` / `[ ] B안`

### `D-10` 결투의 시련 Phase 2 우선순위 (인게임 QA 완료 후)
- **배경**: Phase 1(호넷 1종 + 바보들의 투기장 아레나 + 다이이제틱 석판/레버 + 64비트 6슬롯 다이얼 구조) 완성 상태.
- **선택지**:
  - **A안 (추천)**: 1차 2인 인게임 QA로 호넷 전투감·아머 40% 캡·유리병 주기 실측 튜닝 → **Phase 2 보스 2종(거짓 기사 · 그림)** 추가.
  - **B안**: 보스 추가 전 **신들의 고향 석상 방식 아레나 맵 선택(발판/가시 아레나)** 먼저 추가.
- **결정**: `[ ] A안` / `[ ] B안`

---

## 3. 리뷰어 자동 누적 영역 (Round 6+)

### `D-11` `HKMP/Util/UserCount.cs` 플레이어 수 텔레메트리 방향
- **배경**: 업스트림 EasyHKMP에서 내려온 `HKMP/Util/UserCount.cs:23`가 현재 `Connor-Kasper/EasyHKMP/releases/download/player-count/`로 핑을 보냅니다.
- **선택지**:
  - **A안 (추천)**: `ThunderConch/EasyHKMP` 포크에서는 `CountMe` 기본값을 `false`로 비활성화하거나 텔레메트리 제거.
  - **B안**: `ThunderConch/EasyHKMP` 저장소의 자체 `player-count` 태그로 이전.
- **결정**: `[ ] A안` / `[ ] B안`

### `D-12` 솔로 표지판(`Trial-Only`) 결투 퇴장 후 연결 유지 vs 자동 해제
- **배경**: 현재 퇴장 석판으로 `Room_Colosseum_01`에 복귀하면 재도전이 편하도록 연결을 유지하되(`IsTrialOnlySession` 유지), `CoopSaveManager`/`ItemFlagSyncManager`/`ShopSyncHooks`/`NpcVoteManager`를 모두 격리해 솔로 세이브를 보호합니다.
- **선택지**:
  - **A안 (추천)**: 현행 유지 (연결 유지 + 솔로 상점/NPC/세이브 완전 격리, 원할 때 일시정지에서 연결 해제).
  - **B안**: `Trial-Only` 세션은 퇴장 석판을 쳐서 복귀 완료하는 즉시 자동 연결 해제.
- **결정**: `[ ] A안` / `[ ] B안`

### `D-13` 공개 출시 전 버전 넘버링 · `README.md` 전면 개편 · 코드 서명
- **배경**: 현재 `feat/shade-revive`와 `feat/trial-of-rivals` 모두 `Version.String`이 `3.0.0-easy24-hybrid13`(프로토콜만 `shade-6` vs `trial-8` 분리)이며, 루트 `README.md`는 링크만 `ThunderConch`로 통일된 업스트림 구조입니다.
- **결정 필요**:
  1. 공개 출시 시 버전 문자열 분기(예: `hybrid14` / `trial1`) 여부.
  2. 루트 `README.md`를 HybridCoop·그림자 부활·결투의 시련·1-Click 설치기 중심 한글/영문 문서로 전면 개편할지 여부.
  3. Windows SmartScreen / macOS Gatekeeper 대응을 위해 코드 서명을 적용할지, 릴리스 노트 안내로 갈지.
- **결정**: `[ ] 1-버전 분기` / `[ ] 2-README 개편` / `[ ] 3-서명 없이 안내`

---

## 4. `codex/*` 브랜치 통합 검토 누적 영역

### `D-14` `feat/*` vs `codex/*` 최종 통합 브랜치 전략
- **배경**: `codex/shade-qa` · `codex/trial-qa` · `codex/trial-feel`에는 `feat/*`의 모든 Round 7~10 GO 수정분과 실기 QA 수정분(`ItemSync` 대못장인 격리, `StartAcceptingInput`, `RefreshMaskSlots`, Bronze 피트/웨이브 차단, 수집가 유리병, 2인 외형 독점)이 모두 통합되었습니다.
- **선택지**:
  - **A안 (추천)**: `codex/shade-qa`를 `feat/shade-revive`로, `codex/trial-feel`을 `feat/trial-of-rivals`로 머지해 단일 브랜치 계보로 통합.
  - **B안**: `codex/trial-feel`을 직접 최종 릴리스 PR 브랜치로 사용.
- **결정**: `[ ] A안` / `[ ] B안`

### `D-15` Hybrid 방 `FriendSkins = Off` 시 2인 외형 구분 정책
- **배경**: 현재 `PlayerManager.GetShownSkin()`은 사용자 설정 `FriendSkins == Off`를 존중해 `Off`일 때는 동료 스킨을 숨기고, 기본값 `BuiltIn`일 때만 커스텀 파일 대신 `Three Prongs` 대체 가면을 표시합니다.
- **선택지**:
  - **A안 (추천 · 현행 구현)**: `FriendSkins = Off` 존중, `BuiltIn`(기본값)에서만 대체 가면으로 2인 구분.
  - **B안**: Hybrid 방에서는 `FriendSkins = Off` 설정도 무시하고 강제로 내장 가면 구분(설정 메뉴에 안내 문구 추가 필요).
- **결정**: `[ ] A안` / `[ ] B안`

### `D-16` 보스 변신 중 체력 보호막 테두리 비주얼 (`TrialStockHud`)
- **배경**: 현재 호넷 변신 중 좌상단 가면 줄을 잠그는 표시로 순백색 직사각형 IMGUI 테두리를 사용합니다(`docs/qa/trial-feel.md`에서 화면 인상 메모 언급).
- **선택지**:
  - **A안 (현행 유지)**: 깔끔한 순백 펄스 테두리 유지(조니+생명혈 21칸 폭 대응 완료).
  - **B안 (추후 미감 업그레이드)**: 모서리 장식이나 얇은 영혼 안개 셰이더 프레임으로 교체.
- **결정**: `[ ] A안` / `[ ] B안`

### `D-17` 스톡 리필 차임 볼륨 튜닝 (실청감 확인 후)
- **배경**: `TrialOfRivalsManager.StockRefillRoutine`이 `TryGetFocusHealClip(0.44f)`에서 `TryGetNailArtChimeClip(0.14f)`로 조정되었습니다.
- **확인**: `QA-42`에서 BGM과 함께 청취 후 `0.14f`가 적절한지, `0.24~0.32f`로 올릴지 결정.
- **결정**: `[ ] 0.14f 유지` / `[ ] 0.25f 상향`
