# EasyHKMP 기획 · 배포 의사결정 확정 기록 (Decisions Log)

> **최종 갱신**: 2026-12-31 (사용자 추천안 전량 확정 및 코드/문서 반영 완료)<br>
> **버전 체계**: `feat/shade-revive` = `3.0.0-easy24-hybrid14` (`shade-6`) · `feat/trial-of-rivals` = `3.0.0-easy24-hybrid15` (`trial-8`)

---

## 1. 배포 · 브랜치 · 릴리스 전략

### `D-01` 기본 브랜치(`easy-hkmp`) 통합 순서
- **결정**: `[x] A안 확정` — 1차로 `feat/shade-revive` → `easy-hkmp` 머지(안정된 Co-op + 그림자 부활 v1) → 결투 인게임 QA 완료 후 `feat/trial-of-rivals` 머지.

### `D-02` GitHub Releases 바이너리 업로드 시점 (404 해소)
- **결정**: `[x] A안 확정` — 2인 인게임 QA 통과 직후 첫 태그(`v3.0.0-easy24-hybrid14`)로 `EasyHKMP-Installer.exe`, `.command`, `.sh`, `EasyHKMP.zip` 일괄 업로드.

### `D-03` 구버전 Hollow Knight (`1.5.78`) 병행 지원 여부
- **결정**: `[x] A안 확정 (반영 완료)` — v1은 `1.5.12620` 단독 지원 유지. `install.ps1`/`install-linux.sh`/`install-mac.sh`의 미지원 구버전 안내도 `1.5.78` 파일이 없는 단독 패키지에서 `'None' (1.5.12620)`을 권장하도록 통일 완료.

### `D-04` macOS (`.command`) / Linux (`.sh`) 배포 패키징 형태
- **결정**: `[x] A안 확정 (반영 완료)` — 단일 파일(`.command`/`.sh`) 유지 + `README.md` 및 릴리스 노트에 1줄 실행 안내(`우클릭 → 열기` / `chmod +x`) 명시.

### `D-05` `README.md` / `installer/README.txt` 업스트림 링크 정리 수준
- **결정**: `[x] A안 확정 (반영 완료)` — LGPL-2.1 포크 출처 크레딧(`Extremelyd1/HKMP`, `Connor-Kasper/EasyHKMP`, `sysHashira`)을 명확히 유지하면서 모든 다운로드·이슈·문서 링크를 `ThunderConch/EasyHKMP`로 통일하고 `README.md` 전면 개편 완료.

### `D-06` 1-Click 설치기 순정 복원(Uninstall) 기능
- **결정**: `[x] 확정 (반영 완료)` — 자동 순정 복원은 v2로 분리, v1 `README.md`에 수동 제거 경로(`hollow_knight_Data/Managed/Mods/HKMP` 삭제) 명시 완료.

---

## 2. 게임플레이 · 시스템 기획 확정

### `D-07` 조니의 축복 중간 합류 시 오라 분모 정밀도
- **결정**: `[x] A안 확정` — 현행 유지(패킷 단순성 유지, 관측 최고 총 체력 `_peakTotal` + 하한 `7` 근사).

### `D-08` 솔로 표지판(`Room_Colosseum_01`)의 비-Hybrid 방 접속 정책
- **결정**: `[x] A안 확정` — 현행 유지(결투의 시련은 HybridCoop 전용, 비-Hybrid 접속 차단 및 안내).

### `D-09` 결투의 시련 — Host 15초 `OfferEntry` 타임아웃 후 재초대 정책
- **결정**: `[x] A안 확정` — 1회 자동 발송 유지(15초 초과 시 표지판 재상호작용).

### `D-10` 결투의 시련 Phase 2 우선순위 (인게임 QA 완료 후)
- **결정**: `[x] A안 확정` — 1차 2인 인게임 QA로 호넷 전투감·아머 40% 캡·유리병 주기 실측 튜닝 → **Phase 2 보스 2종(거짓 기사 · 그림)** 우선 추가.

---

## 3. 리뷰어 감사 누적 항목 확정

### `D-11` `HKMP/Util/UserCount.cs` 플레이어 수 텔레메트리 방향
- **결정**: `[x] A안 확정 (반영 완료)` — `ModSettings.CountMe` 기본값 `false` + `UserCount._url = ""` 비활성화 + `ModMenu.cs`의 `Count Me` 항목 제거로 업스트림 `Connor-Kasper` 핑 완전 제거.

### `D-12` 솔로 표지판(`Trial-Only`) 결투 퇴장 후 연결 유지 vs 자동 해제
- **결정**: `[x] A안 확정` — 현행 유지(연결 유지 + 솔로 상점/NPC/세이브 완전 격리).

### `D-13` 공개 출시 전 버전 넘버링 · `README.md` 전면 개편 · 코드 서명
- **결정**: `[x] 전부 확정 (반영 완료)`
  1. 버전 분기: `feat/shade-revive` = `3.0.0-easy24-hybrid14`, `feat/trial-of-rivals` = `3.0.0-easy24-hybrid15` (`Updater.cs` 호환 순차 업그레이드).
  2. 루트 `README.md`: HybridCoop·그림자 부활·결투의 시련·1-Click 설치기 중심 한/영 문서 전면 개편 완료.
  3. 코드 서명: 미서명 배포 + `README.md`/릴리스 노트에 SmartScreen(`추가 정보 → 실행`)·Gatekeeper(`우클릭 → 열기`) 안내 명시.

---

## 4. `codex/*` 브랜치 통합 확정

### `D-14` `feat/*` vs `codex/*` 최종 통합 브랜치 전략
- **결정**: `[x] A안 확정 (반영 완료)` — `codex/shade-qa` → `feat/shade-revive`, `codex/trial-feel` → `feat/trial-of-rivals` Fast-Forward 통합 완료.

### `D-15` Hybrid 방 `FriendSkins = Off` 시 2인 외형 구분 정책
- **결정**: `[x] A안 확정` — `FriendSkins = Off` 존중, `BuiltIn` 설정 시에만(기본값은 `All`) 커스텀 파일 대신 `Three Prongs` 대체 가면으로 2인 구분.

### `D-16` 보스 변신 중 체력 보호막 테두리 비주얼 (`TrialStockHud`)
- **결정**: `[x] A안 확정` — 깔끔한 순백 펄스 테두리 유지(조니+생명혈 21칸 폭 대응 완료).

### `D-17` 스톡 리필 차임 볼륨 튜닝
- **결정**: `[x] 0.14f 유지 (QA-42 실청감 후 필요 시 0.25f 상향)`.
