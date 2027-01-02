# EasyHKMP 기획 · 배포 의사결정 확정 기록 (Decisions Log)

> `c733a76` 및 `271cb83` 이후 수정 후보의 배포 기준입니다. 과거 감사 기록과 이전 빌드의 검증 결과는 이번 후보의 출시 판정에서 제외합니다.<br>
> **버전 체계**: 공식 공개 배포 후보 `easy-hkmp` `3.0.0-easy24-hybrid24` (`trial-16`) · 소스 보관 전용 `feat/shade-revive` `3.0.0-easy24-hybrid23` (`shade-13`)

---

## 1. 배포 · 브랜치 · 릴리스 전략

### `D-01` 기본 브랜치(`easy-hkmp`) 통합 순서
- **결정**: `[x] 단독 공개 배포 확정 (R7-21 해소)` — `easy-hkmp` 통합판이 유일한 공식 공개 릴리스 및 자동 업데이터 대상입니다(HybridCoop, 그림자 부활, 결투의 시련 Phase 1·2, 2인 오디오 믹스, 3-OS 순정 복원 설치기 포함). 결투의 시련은 투기장 도달 전까지 메인 메뉴에 노출되지 않으며 일반 Co-op 동작과 완전히 동일합니다. `feat/shade-revive`는 결투 미포함 참고·소스 보관 브랜치로만 유지하며 별도 GitHub Release를 게시하지 않습니다.
- **과거 참조 아카이브 브랜치 안내 (`D07` · `D12`)**:
  - `gh-pages@95903eb`은 설치 안내를 현행 포크로 연결하고 과거 집계 화면을 닫았습니다. 사이트 게시 여부는 실제 Pages 설정에서 확인합니다.
  - `codex/shade-qa@721638f`의 과거 QA 목차는 통합판 [결투 기획서](04-trial-of-rivals/boss-brawl-gdd.md)로 연결됩니다. 보관된 구현은 배포 원본에서 제외합니다.

### `D-02` GitHub Releases 바이너리 업로드 시점 (404 해소)
- **결정**: `[x] A안 확정 (통합판 단독 릴리스)` — 통합판 `easy-hkmp`가 [실기 판정표](../qa/in-game-qa-guide.md#10-최종-go--no-go-집계표) 55/55 PASS와 자동 시험·배포물 검사를 모두 통과해야 첫 태그(`v3.0.0-easy24-hybrid24`)를 붙이고 `EasyHKMP-Installer.exe`, `.command`, `.sh`, `EasyHKMP.zip`을 일괄 업로드합니다. 실패 또는 미실시 항목이 있으면 배포를 보류합니다. 첫 릴리스 전에는 저장소 루트에서 `python installer/package.py "/path/to/Managed"`로 패키지를 생성합니다(인자는 Modding API v78이 준비된 `1.5.12620`의 전체 `Managed` 폴더). `feat/shade-revive`는 별도 `releases/latest` 릴리스를 올리지 않아 자동 업데이터 채널 충돌(`R7-21`)이 발생하지 않습니다.

### `D-03` 구버전 Hollow Knight (`1.5.78`) 병행 지원 여부
- **결정**: `[x] A안 확정 (반영 완료)` — v1은 `1.5.12620` 단독 지원 유지. `install.ps1`/`install-linux.sh`/`install-mac.sh`의 미지원 구버전 안내와 `README-manual.txt` 모두 `1.5.78` 파일이 없는 단독 패키지에서 `'None' (1.5.12620)`을 권장하도록 통일 완료.

### `D-04` macOS (`.command`) / Linux (`.sh`) 배포 패키징 형태
- **결정**: `[x] A안 확정 (반영 완료)` — 단일 파일(`.command`/`.sh`) 유지 + `README.md` 및 릴리스 노트에 1줄 실행 안내(`우클릭 → 열기` / `chmod +x`) 명시.

### `D-05` `README.md` / `installer/README.txt` 업스트림 링크 정리 수준
- **결정**: `[x] A안 확정 (반영 완료)` — LGPL-2.1 포크 출처 크레딧(`Extremelyd1/HKMP`, `Connor-Kasper/EasyHKMP`, `sysHashira`)을 명확히 유지하면서 모든 다운로드·이슈·문서 링크를 `ThunderConch/EasyHKMP`로 통일하고 `README.md` 전면 개편 완료.

### `D-06` 1-Click 설치기 순정 복원(Uninstall) 기능
- **결정**: `[x] Phase 2 구현 완료` — Windows(`install.ps1` / `EasyHKMP-Installer.exe`), macOS(`install-mac.sh`), Linux(`install-linux.sh`) 3개 OS 모두 `[1] 설치 / 업데이트` · `[2] 완전 순정 복원` 대화형 메뉴와 비대화형 `--uninstall` 플래그 구현 완료(순정 `Assembly-CSharp.dll` 백업·원복, `Mods/HKMP` 삭제, `Mods/Disabled` 격리 사본 안내, Lumafly 커스텀 항목 정리, 세이브·백업 무손상 보장).

---

## 2. 게임플레이 · 시스템 기획 확정

### `D-07` 조니의 축복 중간 합류 시 오라 분모 정밀도
- **결정**: `[x] A안 확정` — 현행 유지(패킷 단순성 유지, 관측 최고 총 체력 `_peakTotal` + 하한 `7` 근사).

### `D-08` 솔로 표지판(`Room_Colosseum_01`)의 비-Hybrid 방 접속 정책
- **결정**: `[x] A안 확정` — 현행 유지(결투의 시련은 HybridCoop 전용, 비-Hybrid 접속 차단 및 안내).

### `D-09` 결투의 시련 — Host 15초 `OfferEntry` 타임아웃 후 재초대 정책
- **결정**: `[x] A안 확정` — 1회 자동 발송 유지(15초 초과 시 표지판 재상호작용). 로비에서 시작한 결투의 15초 기한은 각자가 로딩과 오프닝을 마치고 실제로 조작할 수 있게 된 시점부터 계산합니다(로딩·오프닝 대기 상한 300초, 결투 입장 대기 중 왕의 길 첫 각성은 로비 시작부터 최대 300초 보류). 호스트가 15초 넘게 늦으면 게스트는 도착한 초대를 직접 수락하고, 수락 후에는 발신자의 입장 확인(`EntryConfirmed`, 최대 15초)을 받은 뒤 함께 진입합니다. 벤치 착석·씬 전환 중에는 입장을 시작하지 않으며, 답하지 않고 만료된 로비 초대는 발신자에게 거절을 회신합니다.

### `D-10` 결투의 시련 Phase 2 우선순위 (인게임 QA 완료 후)
- **결정**: `[x] Phase 2 구현 완료` — **거짓 기사(탱커형 · 9.5x 아머) · 그림(트릭스터형 · 7.0x 아머)** 2종 보스 + 채워지는 선승제 기둥(`∞`/2선승/3선승) + 준비실 스킨 거울 석상 + 수집가 유리병 균열 강화 구현 완료 → 2인 실기 QA(`QA-01`~`QA-55`) 후 Phase 3+ 확장 진행.

---

## 3. 리뷰어 감사 누적 항목 확정

### `D-11` `HKMP/Util/UserCount.cs` 플레이어 수 텔레메트리 방향
- **결정**: `[x] A안 확정 (반영 완료)` — `ModSettings.CountMe` 기본값 `false` + `UserCount._url = ""` 비활성화 + `ModMenu.cs`의 `Count Me` 항목을 `Check for Updates` (`업데이트 확인`) 토글로 교체해 업스트림 `Connor-Kasper` 핑 완전 제거.

### `D-12` 솔로 표지판(`Trial-Only`) 결투 퇴장 후 연결 유지 vs 자동 해제
- **결정**: `[x] A안 확정` — 현행 유지(연결 유지 + 솔로 상점/NPC/세이브 완전 격리).

### `D-13` 공개 출시 전 버전 넘버링 · `README.md` 전면 개편 · 코드 서명
- **결정**: `[x] 전부 확정 (반영 완료)`
  1. 버전 분기: 보존판 수정 후보 = `3.0.0-easy24-hybrid23` (`shade-13`), 통합 후보 = `3.0.0-easy24-hybrid24` (`trial-16`). 두 계열과 이전 프로토콜은 서로 호환되지 않습니다.
  2. 루트 `README.md`: HybridCoop·그림자 부활·결투의 시련·2인 외형 구분·오디오 믹스·1-Click 설치기 중심 한/영 문서 전면 개편 완료.
  3. 코드 서명: 미서명 배포 + `README.md`/릴리스 노트에 SmartScreen(`추가 정보 → 실행`)·Gatekeeper(`우클릭 → 열기`) 안내 명시.

---

## 4. `codex/*` 브랜치 통합 및 2인 오디오 믹스 확정

### `D-14` `feat/*` vs `codex/*` 최종 통합 브랜치 전략
- **결정**: `[x] 통합 완료` — `codex/shade-qa`, `codex/trial-qa`, `codex/trial-feel`, `codex/duo-audio-qa`, `codex/duo-mix-integration` 전체를 `easy-hkmp` 및 `feat/trial-of-rivals`에 통합하고 Round 1/2 적대적 감사 검증 완료.

### `D-15` Hybrid 방 `FriendSkins = Off` 시 2인 외형 구분 정책
- **결정**: `[x] A안 확정` — `FriendSkins = Off` 존중, `BuiltIn` 설정 시에만(기본값은 `All`) 커스텀 파일 대신 `Three Prongs` 대체 가면으로 2인 구분.

### `D-16` 보스 변신 중 체력 보호막 테두리 비주얼 (`TrialStockHud`)
- **결정**: `[x] A안 확정` — 깔끔한 순백 펄스 테두리 유지(조니+생명혈 21칸 폭 대응 완료).

### `D-17` 스톡 리필 차임 볼륨 튜닝
- **결정**: `[x] 0.14f 유지 (QA-42 실청감 후 필요 시 0.25f 상향)`.

### `D-18` 2인 멀티플레이 피격 헤드룸 (`HitHeadroom = 0.54f`) 정책
- **결정**: `[x] 현행 유지 (실기 청감 검증 완료)` — 연결된 2인 HybridCoop 방에서 본편 `HeroAudioController.takeHit` 소스에 일시적으로 `54%`(`-5.3 dB`) 헤드룸을 적용해 동시 피격·빈사·스톡 소진 시 디지털 클리핑(0 dBFS 초과)을 제거하고, 재생 종료·일시정지·연결 해제 시 원래 볼륨으로 자동 복원(솔로/비연결 상태는 100% 원작 그대로 유지).

---

## 5. 제로베이스 전수 감사 신규 의사결정 (`D-19` ~ `D-22`)

### `D-19` 벤치 착석 중 보스 소환 수락 정책 (`BossSummonManager`)
- **배경**: 벤치 착석 상태에서는 원작 `Bench Control` FSM이 `Rigidbody2D.isKinematic = true`를 걸어두므로, 앉은 채 즉시 씬 워프하면 무중력/무충돌 상태로 보스방에 도착할 수 있음.
- **결정**: `[x] A안 기본 적용 (검토/조정 가능)` — 벤치에 앉아 있어도 소환 배너는 정상 수신하되, 앉은 채 `Y`를 누르면 거절하지 않고 **"벤치에서 일어난 뒤 합류해 주세요"** 속삭임을 띄우며 제안을 유지 → `↓` 기립 직후 `Y`로 안전 수락.
- **대안 (B안)**: 수락 즉시 강제로 `Bench Control` FSM을 중단하고 워프(애니메이션/FSM 간섭 위험 있음).

### `D-20` macOS 원클릭 설치기(`.command`) 브라우저 다운로드 실행 권한 배포 형태
- **배경**: 브라우저로 `.command` 단일 파일을 직접 내려받으면 macOS가 실행 권한(`+x`)을 제거하고 quarantine 속성을 붙여 Finder `우클릭 → 열기`가 실패할 수 있음.
- **현재 적용 (A안)**: 단일 `.command` 유지 + `README.md`에 터미널 `bash EasyHKMP-Installer.command` 1줄 실행법 및 권한이 보존되는 `EasyHKMP.zip` 대안 명시.
- **미확정 검토안 (B안)**: 실제 Mac 검증(`QA-55`)에서 일반 유저 진입 장벽이 크면, 릴리스 에셋에 `0755` 권한이 보존된 `EasyHKMP-Installer-macOS.zip`(내부에 `.command` 1개)을 추가 제공. *(실기 Mac 테스트 후 확정)*

### `D-21` 솔로 표지판(`Trial-Only`) 호스트 방에 일반 Co-op 게스트가 입장할 때 정책
- **배경**: 호스트가 솔로 표지판 오버레이로 방을 연 상태(`IsTrialOnlySession`)에 게스트가 일반 Co-op 프로필로 참가하면 호스트는 솔로 세이브 보호를 위해 상점/NPC/진행 동기화를 차단함.
- **결정**: `[x] A안 기본 적용` — `Trial-Only` 호스트는 상점 요청 시 즉시 `ShopPurchaseReject`를 회신하고 진행/투표 패킷을 차단한 채 결투 초대를 자동 발송해 솔로 세이브 오염을 원천 방지.
- **대안 (B안)**: 서버 핸드셰이크에 `TrialOnly` 방 플래그를 추가해 일반 Co-op 입장 자체를 안내 메시지와 함께 차단.

### `D-22` 호스트 강제 종료/타임아웃 시 게스트 진행 보존 & `Trial-Only` 잔류 정책
- **배경**: 기존 HKMP는 연결 종료 시 `DontSave`로 타이틀에 복귀해 게스트의 마지막 벤치 이후 진행이 유실되고, 솔로 표지판 결투 도중 단절돼도 타이틀로 쫓겨나는 문제가 있었음.
- **결정**: `[x] A안 적용 완료` — 연결 정리 및 결투 평준화 복원을 먼저 수행한 뒤, 일반 Co-op 게스트는 `SaveAndContinueOnFail`로 진행을 저장하며 타이틀로 복귀하고, 솔로 표지판(`Trial-Only`) 세션은 타이틀로 이동하지 않고 원래 월드(`Room_Colosseum_01`)에 안전 잔류.

### `D-23` 통합판(`easy-hkmp`) 단독 공개 릴리스 확정 (`R7-21` 해소)
- **배경**: `easy-hkmp`(`EasyHKMP.zip`)와 `feat/shade-revive`(`EasyHKMP-shade.zip`)가 모두 `ThunderConch/EasyHKMP`의 `releases/latest`를 조회하므로, 두 계열을 별도 릴리스로 교차 게시하면 다른 계열의 다운로드와 자동 업데이트가 사라지는 문제가 있었음(`R7-21`).
- **결정**: `[x] 통합판 단독 배포 확정` — 공식 공개 릴리스·실기 QA 게이트·자동 업데이터 대상은 **통합판(`easy-hkmp`) 1개**로 단일화합니다. `feat/shade-revive`는 결투 미포함 참고·소스 보관 브랜치로만 유지하며 별도 `releases/latest`를 게시하지 않습니다.
