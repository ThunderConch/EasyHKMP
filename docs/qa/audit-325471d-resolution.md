# 적대적 감사 전체 이슈 해결 대조표 (`325471d` → `hybrid19` / `hybrid17`)

> **대상 브랜치 및 버전**:
> - 통합본: `easy-hkmp` & `feat/trial-of-rivals` (0B diff) — **`3.0.0-easy24-hybrid19`** (프로토콜 **`trial-12`**)
> - 보존본: `feat/shade-revive` — **`3.0.0-easy24-hybrid17`** (프로토콜 **`shade-9`**)
>
> 본 문서는 4차 외부 적대적 감사(`325471d` 기준 미해결 **58건**: P1 15건 + P2 43건)와 3차 병행 적대적 감사(신규 회귀 **P1 2건 + P2 6건**)의 **모든 항목을 단 1건의 누락 없이** 수정·검증한 추적 대조표입니다.

---

## 1. 3차 병행 적대적 감사 신규 발견 항목 (전량 해소)

| ID | 등급 | 영역 | 수정 파일 및 핵심 변경 | 자동 검증 근거 |
|---|---|---|---|---|
| **R3-P1-1** | P1 | 결투 준비 (`easy`) | `TrialOfRivalsManager.cs`, `TrialOfRivalsManager.Cleanup.cs`, `TrialProtocol.cs`: 프로세스별 랜덤 비영 `_nextInviteId` 시드 도입, `CleanupMatchState`/`OnPartnerDisconnected`/`OnPartnerConnected`에서 `_prepGen`/`_activeSessionId`/`_config`/`_series` 완전 초기화, 호스트 권위 `ConfigSync(sessionId, rev, prepGen)` 게스트 무조건 채택 + 규칙 불변 선행 Ready 자동 재전송 | `HybridSmoke` `PR-06/P1-1`, `M6` |
| **R3-P1-2** | P1 | 적 동기화 (`양쪽`) | `EntityManager.cs`, `Entity.cs`, `ClientManager.cs`: 지연 스캔 제거 — `OnSceneChanged` 시점(`Start`/`PersistentBoolItem` 실행 전)에 즉시 결정론적 엔티티 ID 부여 후 `ClientPlayerAlreadyInScene` 수신 시 `ApplyHybridRoomShare(false)`에서만 비보스 잡몹을 `Entity.ReleaseToLocal()`로 로컬 복귀(잔여 보스 ID 불변) | 클린 클론 Release 빌드 0 오류 |
| **R3-P2-1** | P2 | 보스방 16곳 (`양쪽`) | `BossArenaDetector.cs`, `BossSummonManager.cs`: 단일 권위 31보스 `RegularBossUnbeatenPredicates` 테이블 통일 (`Crossroads_04/09`, `Fungus1_20_v02/29/35`, `Fungus2_32`, `Fungus3_40`, `Ruins1_23/31b`, `Waterways_12`, `Deepnest_32/40`, `Deepnest_East_10`, `Cliffs_02`, `RestingGrounds_02` 포함, 비보스 `Crossroads_08` 양쪽 제외) | Release 빌드 + `M2-04` 테스트 |
| **R3-P2-2** | P2 | 음향 (`shade`) | `feat/shade-revive` `NativeFx.cs`, `ProxyShade.cs`, `SummonLight.cs`: `PlayChargeCue` 이식 완료 (19초 서스테인 절단) | `feat/shade-revive` 클린 빌드 |
| **R3-P2-3** | P2 | Unix 백업 실패 (`양쪽`) | `install-linux.sh`, `install-mac.sh`: `backup_owned_file` 명령 치환 `$(...)` 완전 제거, 전역 `BACKUP_SHA` + 호출부 즉시 중단 + 롤백 | `test_unix_installers.sh` `I-01` (rc=1, main 미변경) |
| **R3-P2-4** | P2 | `hybrid16/17` 업그레이드 (`양쪽`) | `install.ps1`, `install-linux.sh`, `install-mac.sh`: 매니페스트 없는 기존 EasyHKMP(`Mods/HKMP/HKMP.dll` 존재 + 모딩 DLL + 검증된 `Assembly-CSharp.dll.vanilla.bak`) 업그레이드 시 원본 `.vanilla.bak`을 건드리지 않고 `EasyHKMP-backups/`로 복사 편입 + `MAIN` 기록 | Win/Linux/Mac 업그레이드→복원 시험 |
| **R3-P2-5 (R1)** | P2 | 변이 생존 (`easy`) | `tests/HybridSmoke/Program.cs`: 감쇠 완료 후 잔여 `castRemaining` 부분 캡(`40+30→14`) 및 단일 대형 대못(`80→54`) 회귀 추가 | 격리 변이 시험 R1 실패 확인 |
| **R3-P2-6 (R8)** | P2 | 변이 생존 (`easy`) | `EasyHKMPTransportAdapter.Dispatch.cs` 분리 + `HybridSmoke.csproj` 직접 컴파일, 송신/중계/수신 전 경로 테스트 | 격리 변이 시험 R8 실패 확인 |

---

## 2. 4차 적대적 감사 (`325471d`) 미해결 58건 전수 대조표

### 2.1 설치·제거·업데이터 (9건: P1 5건 + P2 4건)

| ID | 등급 | 브랜치 | 수정 파일 및 핵심 변경 | 검증 |
|---|---|---|---|---|
| **I-01** | P1 | 양쪽 | `install-linux.sh`, `install-mac.sh`, `install.ps1`: `backup_owned_file` subshell 제거(`BACKUP_SHA`), 디렉터리 충돌 사전 거부, 교체/매니페스트 실패 시 전 파일 롤백 | Win/Linux/Mac `I-01` PASS (rc=1) |
| **I-03** | P1 | 양쪽 | `install.ps1`, `install-linux.sh`, `install-mac.sh`, `Updater.cs`: `MOD_FILE`·`API_ADDED` 현재 SHA-256 대조, `LUMAFLY` 정규화 JSON 시그니처 SHA-256 대조, 인게임 업데이트 시 매니페스트 해시 동시 갱신 | Win/Linux/Mac `I-03` PASS (rc=2) |
| **I-12** | P1 | 양쪽 | 3-OS 설치기: 소유 백업을 전용 하위 폴더 `Managed/EasyHKMP-backups/`(충돌 시 고유 접미사)에 저장해 기존 제3자 `*.vanilla.bak` 100% 보존 | Win/Linux/Mac `I-12` PASS |
| **I-13** | P1 | 양쪽 | 3-OS 설치기: `SIBLING` 파일 부재 시 별도 분기로 검증된 백업에서 원본 복구(복구 불가 시 백업·매니페스트 유지 + exit `2`) | Win/Linux/Mac `I-13` PASS |
| **I-14** | P1 | 양쪽 | 3-OS 설치기: `MAIN` 제거 시 `curMainSha == AFTER_SHA256` 검증 필수 — Steam 업데이트/외부 모딩 DLL은 보존 + exit `2` | Win/Linux/Mac `I-14` PASS (rc=2) |
| **I-05** | P2 | 양쪽 | 3-OS 설치기: 삭제 결과(`Remove-FileChecked` / `rm_checked`) 및 해시 읽기 예외 검증, 잠긴/실패 항목과 매니페스트 유지 + exit `2` | Win `I-05` locked-mod PASS (rc=2) |
| **I-06** | P2 | 양쪽 | `install-linux.sh`, `install-mac.sh`: 비-TTY 재시도 안내를 배포 파일명(`EasyHKMP-Installer.sh`/`.command` · `releases/latest`)으로 수정 | 스크립트 문자열 grep 검증 |
| **I-15** | P2 | 양쪽 | `HKMP/Util/Updater.cs`: 업데이트마다 격리 폴더 `.easyhkmp-upd-<guid>/` 생성 및 `EasyHKMP-updater-temp.txt` 기록으로 사용자 `*.old`/`*.new` 보호 | Release 빌드 + 코드 검증 |
| **I-16** | P2 | 양쪽 | 3-OS 설치기: 게임 파일 변경 전 `HKMP.dll`·`BouncyCastle.Cryptography.dll` 양쪽 PE(`MZ`) 사전 검증 | Win/Linux/Mac `I-16` PASS (rc=1, 0B 변경) |

### 2.2 네트워크·진행·세이브 (6건: P1 2건 + P2 4건)

| ID | 등급 | 브랜치 | 수정 파일 및 핵심 변경 | 검증 |
|---|---|---|---|---|
| **N10** | P1 | 통합 | `NpcVoteManager.cs`: `Update()`에서 `CanApplyDecisions` 회복 즉시 `FlushPendingDecisions()` 자동 재시도 + `CancelPendingVote` 시 대기열 초기화 | `HybridSmoke` 실코드 `N10`/`N10b` PASS |
| **N13** | P1 | 양쪽 | `HybridCoopPolicies.cs` (`CoopBenchMergePolicy`), `CoopSaveManager.cs`: `RecordBench`가 미확정 픽업/플래그를 쓰지 않는 `SaveBenchListOnly`만 기록 | `HybridSmoke` `N13` PASS |
| **N03** | P2 | 양쪽 | `ItemFlagSyncManager.cs`: `royalCharmState >= 4` 동일 값 재수신에서도 `ReconcileRoyalCharm` 호출 + `RefreshOvercharm()` 수행 | `HybridSmoke` `N03` + Release 빌드 |
| **N09** | P2 | 양쪽 | `CoopSaveManager.cs`: 세대/슬롯/평준화 불일치로 메타 저장을 생략한 콜백은 `ok = false` 통지 | Release 빌드 + 코드 검증 |
| **N11** | P2 | 양쪽 | `HybridCoopPolicies.cs` (`GrimmBanishPolicy.ShouldSkipCharm40Grant`), `ItemFlagSyncManager.cs`, `NpcVoteManager.cs`: 추방 후 레벨 5 미만 늦은 `gotCharm_40` 기록·지급 차단 및 `SharedBoolFlags` 정리 | `HybridSmoke` 실코드 `M9`/`N11` PASS |
| **N12** | P2 | 양쪽 | `HostConfigMenu.cs` (`ResetRulesToDefaults`), `CoopSaveManager.cs`: 새/미복원 프로필 진입 시 호스트 진행 규칙 기본값 초기화(개인 키 바인딩 보존) | Release 빌드 + 코드 검증 |

### 2.3 코옵 핵심·소환·NPC 투표·동행·미감/입력 (6건: P1 1건 + P2 5건)

| ID | 등급 | 브랜치 | 수정 파일 및 핵심 변경 | 검증 |
|---|---|---|---|---|
| **5-11** | P1 | 양쪽 | `CoopInput.cs`, `HybridCoopManager.cs`, `CarryController.cs`, `NpcVoteManager.cs`, `NpcVoteToastUI.cs`: 투표 오픈 시 양쪽 동행 제안 즉시 취소 + 배타 중재 + 게임패드 투표 승인을 `↑+지도 0.60초 홀드`로 분리(키보드 `Y`) | `HybridSmoke` 실코드 `5-11` PASS |
| **M2-04** | P2 | 양쪽 | `BossArenaDetector.cs`, `BossSummonManager.cs`: 단일 31보스 테이블 통일(미등록 목적지 `false`), 외부 문 `OutgoingOffer`도 거리/씬 이탈 시 취소 | `HybridSmoke` `M2-04` PASS |
| **M2-08** | P2 | 양쪽 | `BossSummonManager.cs`: `SendAccept(id, alreadyInRoom)`에 선입장 여부 포함, 호스트 `IsSceneHost` 데드락 회피 및 `OnBossFsmUpdate` `WaitForHost` 동결 | `HybridSmoke` `M2-08` PASS |
| **M2-09** | P2 | 양쪽 | `NpcVoteManager.cs`: `_closedRemoteVotes`로 취소/확정 이후 늦게 온 `Propose` 폐기 + 만료된 투표에 온 `Accept`에 `Cancel` 회신 | `HybridSmoke` 실코드 `M2-09` PASS |
| **5-06** | P2 | 통합 | `docs/qa/in-game-qa-guide.md`, `README.md`: 결투 초대 수락(`F`/`↑+지도`)과 준비실 Ready(`F`/석상 대못 타격) 별도 행 분리 | 문서 교차 검증 |
| **5-07** | P2 | 통합 | `docs/qa/in-game-qa-guide.md`: 19행 요약 박자를 본문·코드와 일치(`0.24초` 대기 후 `0.52초` 간격 3박자) | 문서 교차 검증 |
| **5-10** | P2 | 통합 | `TrialOfRivalsManager.cs`, `TrialOfRivalsManager.Cleanup.cs`: `_postCleanupPrompt`를 `CleanupMatchState` 이후 원래 씬 복귀/도착 시 노출 | `HybridSmoke` 실코드 `5-10` PASS |

### 2.4 빈사 구출·첫 각성·원격 그림자 (5건: P1 2건 + P2 3건)

| ID | 등급 | 브랜치 | 수정 파일 및 핵심 변경 | 검증 |
|---|---|---|---|---|
| **S2** | P1 | 양쪽 | `HybridCoopPolicies.cs` (`RescueHitTracker`), `RevivePackets.cs`, `DownedController.cs`, `ReviveShade.cs`, `RemoteDownedHitbox.cs`: 타격 순번 `HitSeq` + 미확인 누적 피해 합산으로 연속타 막타 전멸 유예 | `HybridSmoke` `S2` PASS |
| **S7** | P1 | 양쪽 | `DownedController.cs`: 모든 `Revived` 송신 전 `RemainingHits = 0` 강제, 진입보다 먼저 도착한 `Revived`도 `_completedPartnerEpisode` 기록 | Release 빌드 + 코드 검증 |
| **S6** | P2 | 양쪽 | `DownedController.cs`: 전투 빈사 `controlReqlinquished` 가드 + 미격파 일반 보스(`HasUnbeatenRegularBoss`) 단계 전환 중 `EndEncounter()` 조기 해제 차단 | Release 빌드 + 코드 검증 |
| **S8** | P2 | 양쪽 | `FallenMask.cs`, `ReviveGaugeUI.cs`, `DownedController.cs`: `SoulReturn.Duration(0.45s)` 단일 신호로 본체 표시(`FinishLocalReveal`)·폭발·조작 해제 동시 정렬 | Release 빌드 + 코드 검증 |
| **S9** | P2 | 양쪽 | `PartnerWarpController.cs`, `MapPinTracker.cs`: `PartnerShade` 단조 순번 `_localShadeSeq` + `MonotonicSequenceGate`로 소멸 후 지연 위치 패킷 유령 스폰 차단 | Release 빌드 + 코드 검증 |

### 2.5 결투의 시련 (19건: P1 5건 + P2 14건 — `easy-hkmp` & `feat/trial-of-rivals`)

| ID | 등급 | 수정 파일 및 핵심 변경 | 검증 |
|---|---|---|---|
| **TE-03** | P1 | `TrialOfRivalsManager.cs`, `TrialProtocol.cs`: 전 사전 단계(워프/2프레임/준비)에서 `DeclineEntry` 수용 + 상대 `PrepArrived(sessionId)` 응답으로만 도착 확정 | Release 빌드 + 코드 검증 |
| **TE-04** | P1 | `TrialOfRivalsManager.cs`: `LeaveTrial(sessionId)`에 합의된 세션 ID 포함, 비참가 원작 청동 시련 종료 차단 | Release 빌드 + 코드 검증 |
| **TC-01** | P1 | `TrialProtocol.cs`, `TrialOfRivalsManager.cs`: `TrialSeriesState.ScoreSeq` 단조 순번 + `MatchAbort`를 전투/종료/2프레임 공백/준비실 전 구간 수용 | `HybridSmoke` `TC-01` PASS |
| **PR-01** | P1 | `TrialOfRivalsManager.cs`, `TrialProtocol.cs`: 호스트 단독 `_prepGen` 발급 + 2단계 `MatchStart`/`MatchStartAck` + 거부 시 동일 `_prepGen` 복귀 | Release 빌드 + `P1-1` 테스트 |
| **PR-06** | P1 | `TrialProtocol.cs`, `TrialOfRivalsManager.cs`: 세션 스코프 `TrialMatchConfig.ResetForSession(sessionId, ...)` + `ConfigSync` 세션 ID 포함 | `HybridSmoke` `PR-06/P1-1` PASS |
| **TE-02** | P2 | `TrialOfRivalsManager.cs`: 미결 초대 재발신 차단, 수락 초대 ID 고정, 수신 시점 만료 직접 검사 | Release 빌드 + 코드 검증 |
| **TE-07** | P2 | `TrialOfRivalsManager.cs`, `TrialOfRivalsManager.Cleanup.cs`: `BeginPrepInArenaRoutine` 전체 `try/catch` → `LeaveTrialAndReturn()` + 실코드 `CleanupMatchState` `HybridSmoke` 직접 검증 | `HybridSmoke` 실코드 `M6` PASS |
| **TC-02** | P2 | `TrialOfRivalsManager.cs`: `_endedTransformGens` 추적으로 종료 뒤 늦게 온 `BossBreak`의 +33 영혼 정산과 만료된 그로기 타격 영역 생성 분리 | Release 빌드 + 코드 검증 |
| **TC-03** | P2 | `TrialProtocol.cs`: 최근 16타 양방향 `Math.Abs(senderNow - prev.SenderAt) < 0.14f` + `burstId` 중복 검사로 역순 정상 대못 2타 모두 허용 | `HybridSmoke` `TC-03` + `R1` PASS |
| **TC-05** | P2 | `TrialOfRivalsManager.cs`: 동일 변신 내 `BossArmorSync` 단조 감소(`nextRatio <= _remoteArmorRatio`) 강제 | Release 빌드 + 코드 검증 |
| **TC-06** | P2 | `TrialOfRivalsManager.cs`: `StockRefillRoutine` 마지막 구간 바닥 하강 보간 + 마지막 가면 점등/완료 차임/조작 해제 동시 처리 | Release 빌드 + 코드 검증 |
| **TC-09** | P2 | `TrialProtocol.cs`, `TrialOfRivalsManager.cs`: `hitSeq` + 플레이어별 양방향 간격 검사로 역순 정상 유리병 타격 허용 | `HybridSmoke` `TC-09` PASS |
| **TC-10** | P2 | `BrawlBossCommon.cs`, 보스 3종, `TrialOfRivalsManager.cs`: 미확정 로컬 타격 SFX/플래시 제거(호스트 승인 시 재생) + 수신부 `+0.05s` 비대칭 제거 | Release 빌드 + 코드 검증 |
| **TC-11** | P2 | `TrialOfRivalsManager.cs`: `StockSync`에서 최초 스톡 감소(`stocks < _lowestObservedRemoteStocks`)를 가면 순번 검사보다 우선 판정 | Release 빌드 + 코드 검증 |
| **PR-02** | P2 | `TrialProtocol.cs` (`TrialCharmSnapshot`), `TrialPrepRoom.cs`: 충돌 정수 해시 제거 → 정렬된 실제 부적 ID 목록 + 과부하 상태 직접 대조 | `HybridSmoke` `PR-02` PASS |
| **PR-07** | P2 | `TrialOfRivalsManager.cs`: 게스트 규칙 토글 즉시 `_localReady` 해제 + `_awaitingConfigSync` 동안 `MatchStart` 거부 | Release 빌드 + 코드 검증 |
| **B02** | P2 | `IBrawlBoss.cs`, 보스 3종, `TrialProtocol.cs`, `TrialOfRivalsManager.cs`: 동작별 단조 `actionId` + `TrialActionOrderTracker` + 거짓 기사 실착지 `BossLandImpact` | `HybridSmoke` `B02` PASS |
| **B05** | P2 | `GrimmBrawlBoss.cs`: 상승 구동(`0.48s`) 종료 후 실제 정점(`vy <= 0.1f`) 또는 `0.85u` 천장 접촉 첫 프레임에 1회 화염구 발사 | Release 빌드 + 코드 검증 |
| **B09** | P2 | `TrialOfRivalsManager.cs`: 원격 보스도 `remaining <= 0f` 즉시 공격/투사체 비활성화 + 피해 적용 시 변신 활성/만료 재검사 + `_expiredKnockbackGens` 1회 넉백 | Release 빌드 + 코드 검증 |

### 2.6 문서·QA·CI·배포 안내 (13건: 모두 P2)

| ID | 브랜치 | 수정 파일 및 핵심 변경 | 검증 |
|---|---|---|---|
| **N08** | 양쪽 | `README.md`, `docs/design/01-hybrid-coop-core/overview.md`: 공유 획득 vs 개인 장착 vs 개인 경제/대못 강화 명확 분리 | 문서 검증 |
| **D01** | 통합 | `docs/qa/in-game-qa-guide.md` (`QA-26`): 동일 방·동일 좌표 재사망 + 지연 1차 통지 절차 추가 | 문서 검증 |
| **D02** | 양쪽 | `README.md`, `overview.md`, `in-game-qa-guide.md` (`QA-16`): 파트너 벤치 워프 **영혼 33 소모**(32 거절·33→0·66→33·취소 무차감) 명시 | 문서 검증 |
| **D03** | 양쪽 | `docs/HKMP.md`: 독립 서버 배포처를 `ThunderConch/EasyHKMP`로 수정, 전체 `Managed` 폴더 참조 안내, `HKMPServer` 출력 폴더 단위 배포(비내장) 교정 | 문서 검증 |
| **D04** | 양쪽 | 3-OS 설치기 완료 문구: `Multiplayer > Host a game > HybridCoop with Steam friends > both choose a Co-op profile > Host clicks Start co-op` 명시 | Win/Linux/Mac 검증 |
| **D07** | 양쪽 | `.github/workflows/docs.yml`: 수동 실행 조건을 `if: github.event_name == 'workflow_dispatch'`로 교정 + `open-design-decisions.md`에 업스트림 `gh-pages@795c75a` 아카이브 상태 명시 | 워크플로 검증 |
| **D08** | 통합 | `TrialOfRivalsManager.Cleanup.cs`, `NpcVoteManager.cs`, `EasyHKMPTransportAdapter.Dispatch.cs`를 `HybridSmoke.csproj`에 직접 컴파일해 **M6·M9·R1·R8 전량 격파** | 격리 변이 시험 4/4 FAIL 확인 |
| **D11** | 통합 | `docs/qa/in-game-qa-guide.md` (`QA-55`): 사례별 독립 모딩 사본 시작, 종료 코드 `2`·거부 로그·전후 SHA-256 검증 절차 재작성 | 문서 검증 |
| **D12** | 통합 | `docs/design/open-design-decisions.md`: 과거 아카이브 `codex/shade-qa@54603a6` 이력 성격 명시(현행 3브랜치 깨진 링크 0건 유지) | 링크 검사 0건 |
| **D13** | 양쪽 | `.github/workflows/dotnet.yml`: 절대 경로 `PayloadZip` 전달 + 컴파일된 EXE 내부 `EasyHKMP.payload.zip` 리소스 검증 + `HK_REFS_DIR` 시 클라이언트·서버·최초 `package.py` 필수 실행 | 로컬 클린 클론 CI 단계 직접 실행 |
| **D14** | 양쪽 | `installer/README-manual.txt`, `installer/README.txt`, `README.md`: 수동 설치 전 `Assembly-CSharp.dll` 별도 백업 필수, 제거 시 `whitelist.json`/사용자 파일 보존 후 복사본만 삭제 안내 | 문서 검증 |
| **D15** | 통합 | `docs/qa/in-game-qa-guide.md` (`0.1`, `QA-31`, `QA-51`, `QA-52`): 루트 솔로 세이브 + `HybridCoop/` 전용 프로필(`user*.dat`, `user*.modded.json`, `hybrid_coop_slot*.json`) 분리 백업·해시 확인 명시 | 문서 검증 |
| *(Brain)* | 로컬 | `in_game_qa_guide.md` 및 `design_decisions_needed.md` 아티팩트 동기화 완료 | 아티팩트 동기화 |
