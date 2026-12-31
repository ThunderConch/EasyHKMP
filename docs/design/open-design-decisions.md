# EasyHKMP 기획 · 배포 의사결정 확정 기록 (Decisions Log)

> **최종 갱신**: 2026-12-31 (Phase 2 풀패키지: 거짓 기사·그림·선승제 기둥·스킨 거울·원클릭 순정 복원 반영 완료)<br>
> **버전 체계**: `easy-hkmp` / `feat/trial-of-rivals` = `3.0.0-easy24-hybrid16` (`trial-9`) · `feat/shade-revive` = `3.0.0-easy24-hybrid14` (`shade-6`)

---

## 1. 배포 · 브랜치 · 릴리스 전략

### `D-01` 기본 브랜치(`easy-hkmp`) 통합 순서
- **결정**: `[x] B안 전환 확정 (통합 완료)` — 2인 실기 회귀·음향 검증(`codex/duo-audio-qa`, `codex/duo-mix-integration`) 및 Phase 2 풀패키지까지 **HybridCoop + 그림자 부활 + 결투의 시련(호넷·거짓 기사·그림·선승제·스킨 거울) + 2인 오디오 믹스 + 설치기 순정 복원** 전체를 기본 브랜치 `easy-hkmp`(`3.0.0-easy24-hybrid16`, 프로토콜 `trial-9`)에 단일 통합 완료. (`feat/shade-revive`는 `3.0.0-easy24-hybrid14` / `shade-6` 스냅샷으로 보존.)

### `D-02` GitHub Releases 바이너리 업로드 시점 (404 해소)
- **결정**: `[x] A안 확정` — 2인 원격 Steam 인게임 QA 통과 직후 첫 태그(`v3.0.0-easy24-hybrid16`)로 통합 `easy-hkmp` 기반 `EasyHKMP-Installer.exe`, `.command`, `.sh`, `EasyHKMP.zip` 일괄 업로드.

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
- **결정**: `[x] A안 확정` — 1회 자동 발송 유지(15초 초과 시 표지판 재상호작용).

### `D-10` 결투의 시련 Phase 2 우선순위 (인게임 QA 완료 후)
- **결정**: `[x] Phase 2 구현 완료` — **거짓 기사(탱커형 · 9.5x 아머) · 그림(트릭스터형 · 7.0x 아머)** 2종 보스 + 채워지는 선승제 기둥(`∞`/2선승/3선승) + 준비실 스킨 거울 석상 + 수집가 유리병 균열 강화 구현 완료 → 2인 실기 QA(`QA-01`~`QA-47`) 후 Phase 3+ 확장 진행.

---

## 3. 리뷰어 감사 누적 항목 확정

### `D-11` `HKMP/Util/UserCount.cs` 플레이어 수 텔레메트리 방향
- **결정**: `[x] A안 확정 (반영 완료)` — `ModSettings.CountMe` 기본값 `false` + `UserCount._url = ""` 비활성화 + `ModMenu.cs`의 `Count Me` 항목을 `Check for Updates` (`업데이트 확인`) 토글로 교체해 업스트림 `Connor-Kasper` 핑 완전 제거.

### `D-12` 솔로 표지판(`Trial-Only`) 결투 퇴장 후 연결 유지 vs 자동 해제
- **결정**: `[x] A안 확정` — 현행 유지(연결 유지 + 솔로 상점/NPC/세이브 완전 격리).

### `D-13` 공개 출시 전 버전 넘버링 · `README.md` 전면 개편 · 코드 서명
- **결정**: `[x] 전부 확정 (반영 완료)`
  1. 버전 분기: `feat/shade-revive` = `3.0.0-easy24-hybrid14` (`shade-6`), 통합 `easy-hkmp` / `feat/trial-of-rivals` = `3.0.0-easy24-hybrid16` (`trial-9`, `Updater.cs` 호환 순차 업그레이드 및 프로토콜 충돌 방지).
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
