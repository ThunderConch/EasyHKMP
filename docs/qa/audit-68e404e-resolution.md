# 최종 적대적 재감사 48건 전량 해결 대조표 (`68e404e` → `hybrid20` / `hybrid18`)

> **대상 브랜치 및 버전**:
> - 통합본: `easy-hkmp` & `feat/trial-of-rivals` (0B diff) — **`3.0.0-easy24-hybrid20`** (프로토콜 **`trial-13`**)
> - 보존본: `feat/shade-revive` — **`3.0.0-easy24-hybrid18`** (프로토콜 **`shade-10`**)
>
> 본 문서는 외부 적대적 재감사(`68e404e` 기준 미해결 **48건**: P1 9건 + P2 39건 — 현행 제품 46건 + 과거 아카이브 브랜치 2건)의 **모든 항목을 단 1건의 누락 없이** 구조적 불변식(invariant) 수준으로 수정하고 자동 검증·변이 격파(M15 포함)를 완료한 추적 대조표입니다.

---

## 1. 설치·제거·업데이터 (9건: P1 3건 + P2 6건 — 양쪽 브랜치 공통)

| ID | 등급 | 수정 파일 및 핵심 불변식 | 검증 근거 |
|---|---|---|---|
| **I-01** | P1 | `installer/install.ps1`, `install-linux.sh`, `install-mac.sh`: 실행별 트랜잭션 스냅샷(`$txSnapshots` / `tx_record_target`)에 이미 모딩돼 있던 기존 `Assembly-CSharp.dll`·형제 DLL·모드 파일·이전 매니페스트 전량 보관 후, 어느 단계에서 실패하든 커밋 전 즉시 전체 롤백(Unix는 `finish()`에서 임시 디렉터리 삭제 전 실행) | Win/Linux/Mac `I-01 manifest-block-modded` + `backup-write-failure` PASS |
| **I-13** | P1 | `installer/install.ps1`, `install-linux.sh`, `install-mac.sh`: `SIBLING` 파일이 `curSha != AfterSha && curSha != BeforeSha`(예: 0바이트 절단)일 때 백업을 폐기하지 않고 현재 파일·소유 백업·잔여 매니페스트를 모두 보존하며 종료 코드 `2` 반환 | Win/Linux/Mac `I-13 truncated-sibling` PASS (rc=2) |
| **I-17** | P1 | `installer/install.ps1`, `install-linux.sh`, `install-mac.sh`: 매니페스트 없는 구 `.vanilla.bak` 편입 시 `Test-IsModdedGameDll` + `Find-Version`이 현재 설치판(`1.5.12620`)과 엄격 일치할 때만 편입(구판 `1.5.78` 편입 거부) + 제거 시 백업 게임 버전 이중 방어 | Win/Linux/Mac `I-17 adopt-old` (rc=2, 1.5.78 미복원) & `adopt-legacy` (rc=0) PASS |
| **I-03** | P2 | `installer/install.ps1`, `install-linux.sh`, `install-mac.sh`: 5열 서명이 없는 구 v1 4열 `LUMAFLY` 행은 제거하지 않고 보존하며 잔여 매니페스트 + 종료 코드 `2` 반환 | Win `I-03 v1-luma` PASS (rc=2) |
| **I-06** | P2 | `installer/install-linux.sh`, `install-mac.sh`: 비-TTY 실패/다중 설치 재시도 안내에 단일 파일(`EasyHKMP-Installer.sh`/`.command`)과 ZIP 압축 해제(`bash install-linux.sh`/`bash install-mac.sh`) 양쪽 명령 병기 | `test_unix_installers.sh` `I-06` PASS |
| **I-16** | P2 | `installer/package.py`, `install.ps1`, `install-linux.sh`, `install-mac.sh`: 패키징 시 `files/checksums.tsv`(크기 + SHA-256) 생성, 설치 전 `Test-IsValidPeDll` / `is_valid_pe_dll`(>=4096B + `MZ`/`PE\0\0`/PE32(+)/비영 CLR RVA) + `checksums.tsv` 전수 대조 후 실패 시 0B 변경 중단 | Win/Linux/Mac `I-16 trunc-64` & 체크섬 변조 거부 PASS |
| **I-18** | P2 | `installer/install.ps1`: `Test-ApiInstallComplete`가 `Assembly-CSharp.dll` 해시뿐 아니라 매니페스트 `SIBLING`/`API_ADDED`(및 핵심 API DLL) 존재를 모두 검사해 Windows 재설치(`REPAIR`) 시 누락된 `Mono.Cecil.dll` 자동 복구 | Win `I-18 REPAIR` PASS |
| **I-19** | P2 | `installer/install.ps1`, `HKMP/Util/UpdaterFileSwap.cs`, `install-linux.sh`, `install-mac.sh`: Windows/업데이터 매니페스트 출력 엄격 LF(`\n`) 통일 + Unix 모든 매니페스트/업데이터 읽기 루프에서 끝 `\r` 제거 | Win LF 바이트 0 CR 검사 + Linux/Mac `I-19 CRLF manifest` PASS (rc=0) + `HybridSmoke` `I-19/I-20` PASS |
| **I-20** | P2 | `HKMP/Util/UpdaterFileSwap.cs` (신규, `HybridSmoke.csproj` 직접 컴파일), `HKMP/Util/Updater.cs`: `UpdateInstallManifest` 실패 시 예외를 삼키지 않고 교체한 DLL과 매니페스트를 원자적으로 롤백 | `HybridSmoke` `I-20` PASS + 격리 변이 격파 |

---

## 2. 네트워크·프로토콜·진행·세이브 & 변이 M15 (5건: P1 2건 + P2 3건 — 양쪽 브랜치 공통)

| ID | 등급 | 수정 파일 및 핵심 불변식 | 검증 근거 |
|---|---|---|---|
| **N13** | P1 | `HybridCoop/Infra/CoopSaveManager.cs`: `BuildSnapshotModel`이 확정 `_snapshot`을 절대 제자리 수정하지 않고 깊은 클론(`CloneSnapshot`)에서 빌드, `SaveBenchListOnly`는 확정 스냅샷 또는 빈 모델에만 병합해 미확정 픽업 확정 원천 차단 | 양쪽 Release 빌드 + `HybridSmoke` `N13` PASS |
| **N14** | P1 | `HybridCoop/Core/HybridCoopPolicies.cs` (`CoopSlotMetadataStore`), `CoopSaveManager.cs`: `OnClearSave`가 원작 DAT 삭제 **이전**에 JSON을 임시 격리(잠금 시 `false`로 즉시 중단, DAT 실패 시 복구, 성공 시 삭제) + `PrepareNewProfile` 잔존 파일 격리 | `HybridSmoke` `N14` 실파일 잠금 테스트 PASS |
| **N15** | P2 | `HKMP/Game/Server/ServerManager.cs`, `EasyHKMPTransportAdapter.Dispatch.cs`, `HostConfigMenu.cs`: 서버에 스레드 안전 `TryApplyHybridShareFieldEnemies(bool, uint seq)` 및 `ResetHybridSettingsSequence()` 도입, 호스트 `_settingsSeq` 선증가로 역순 옛 설정 덮어쓰기 차단 | `HybridSmoke` `N15` PASS |
| **N16** | P2 | `HybridCoop/Core/HybridCoopPolicies.cs` (`CoopBenchMergePolicy.MergeMissingBenches`), `CoopSaveManager.cs`: 비동기 `OnSaveGame` 성공 콜백에서 디스크 기록 직전 최신 `Benches.Values`를 `capturedSave`에 재병합 | `HybridSmoke` `N16` PASS |
| **D20 (M15)** | P2 | `HybridCoop/EasyHKMPTransportAdapter.Dispatch.cs`, `EasyHKMPTransportAdapter.cs`: 송신·서버 중계·수신 전체 게이팅을 `EasyHKMPTransportDispatch.SendOutgoing` / `RelayPacket` / `DispatchIncoming`으로 단일화해 별도 미테스트 송신 분기 제거 | `HybridSmoke` `D20/M15` (`200..208` / `200..207` 전수 큐 검증) + **M15 실변이 격파 확인** |

---

## 3. 코옵 핵심·소환·빈사 구출·벤치 워프 (7건: P1 1건 + P2 6건 — 양쪽 브랜치 공통)

| ID | 등급 | 수정 파일 및 핵심 불변식 | 검증 근거 |
|---|---|---|---|
| **S2** | P1 | `HybridCoop/Core/HybridCoopPolicies.cs` (`RescueHitTracker`), `DownedController.cs`: 회차당 1회성 유한 전멸 유예(`IsWipeGraceActive` / `HasExpiredGrace` / `ArmGraceOnce`)로 만료 후 영구 재설정 차단 + 쌍방 빈사 중 늦은 `ReviveHit`에 `DownedProgress(HitSeq)` 응답 | `HybridSmoke` `S2` (20×1.5s 영구 루프 차단) + **S2 실변이 격파 확인** |
| **M2-04** | P2 | `HybridCoop/BossInstance/BossSummonManager.cs`: 제안 시 선택된 실제 문 좌표(`OriginGatePosition`) 저장 및 문 기준 거리로 이탈 취소 | `HybridSmoke` `M2-04` (gate=0, start=3.5, walk=9.5 취소) PASS |
| **M2-10** | P2 | `HybridCoop/BossInstance/BossSummonManager.cs`: `_cancelledRemoteRequests` 집합으로 취소 선도착 후 늦은 `SummonRequest` 폐기 + 취소/미존재 ID의 `SummonAccept`에 `Cancel` 회신 | `HybridSmoke` `M2-10` PASS |
| **M2-11** | P2 | `HybridCoop/BossInstance/BossSummonManager.cs`: `ReceiveOffer`에서 현재 방이 제안 목적지와 동일한 미격파 일반 보스방이면 선입장 합류 제안 허용 | `HybridSmoke` `M2-11` PASS |
| **S6** | P2 | `HybridCoop/Revive/DownedController.cs`, `ReviveGaugeUI.cs`: 소환 없이 진입한 미격파 보스전을 `_activeRegularBossScene` + `IsBossReviveContext(scene)`로 단계 전환 공백까지 유지해 송신·수신·그림자 스펙 일치 | 양쪽 Release 빌드 + 코드 경로 검증 |
| **S10** | P2 | `HybridCoop/Revive/DownedController.cs`, `ReviveGaugeUI.cs`: 직전 `Revived`보다 다음 `EnteredDowned`가 먼저 도착해도 새 회차 수락 시 기존 그림자를 폐기하고 새 회차 `ReviveShade`로 교체(`_partnerShadeEpisode != PartnerDownEpisode`) | 양쪽 Release 빌드 + 코드 경로 검증 |
| **D17** | P2 | `HybridCoop/Exploration/PartnerWarpController.cs`, `README.md`, `overview.md`, `in-game-qa-guide.md`: `AwaitingConfirm` 대기 중 진행 바를 `95%`로 캡하고 이동 시작까지 유지하도록 문서 통일 | 양쪽 Release 빌드 + 문서 교차 검증 |

---

## 4. 결투의 시련 & UX (19건: P1 3건 + P2 16건 — `easy-hkmp` & `feat/trial-of-rivals`)

| ID | 등급 | 수정 파일 및 핵심 불변식 | 검증 근거 |
|---|---|---|---|
| **PR-01** | P1 | `TrialProtocol.cs` (`TrialPrepHandshake`, `MatchStartCommit=29`, `MatchStartCancel=30`), `TrialOfRivalsManager.cs`: 3단계 개전 핸드셰이크 — 게스트는 ACK 후 확정(`MatchStartCommit`) 전까지 준비실 대기, 호스트 중도 규칙 변경/취소 시 `MatchStartCancel`로 양쪽 준비실 유지 + 제안별 고유 `proposalId` | `HybridSmoke` `PR-01` PASS + **실변이 격파 확인** |
| **TC-01** | P1 | `TrialProtocol.cs` (`TrialSeriesState._scoredMatchWinners`), `TrialOfRivalsManager.cs`: 모든 완료 라운드 승자를 맵으로 보존해 다음 판이 시작·점수화된 뒤 도착한 직전 라운드 `MatchAbort`도 역산 무효화 및 `ConfigSync` 동기화 + 이전 결과 확정 전 다음 준비실 설정 보류 | `HybridSmoke` `TC-01` PASS |
| **TC-12** | P1 | `TrialProtocol.cs`, `TrialOfRivalsManager.cs`: 호스트가 `ScoreSeq`를 단독 발급하고 `MatchEnd`와 `ConfigSync`가 동일 `(matchGen, scoreSeq)`를 운반해 게스트 1승 중복 집계(`0-2`) 원천 차단 | `HybridSmoke` `TC-12` PASS + **실변이 격파 확인** |
| **PR-07** | P2 | `TrialProtocol.cs` (`TrialPrepHandshake`), `TrialOfRivalsManager.cs`: 게스트는 호스트 최초 `ConfigSync` 수신 전 규칙 조작/Ready 차단, 규칙 요청 중 `toggleSeq` 에코(`ackedToggleSeq`) 수신 전까지 Ready 및 자동 재-Ready 차단 | `HybridSmoke` `PR-07` PASS |
| **PR-08** | P2 | `TrialOfRivalsManager.cs`: 게스트 `PrepArrived` 수신 시 호스트가 `ConfigSync`와 함께 현재 준비 회차의 `SendReadyState` 재송신 | Release 빌드 + 코드 경로 검증 |
| **TE-02** | P2 | `TrialOfRivalsManager.cs`: 동시 신청 판정 전 만료된 발신 초대(`_outgoingOfferExpiresAt <= now`)를 먼저 정리해 만료 프레임 자동 수락 차단 | Release 빌드 + 코드 경로 검증 |
| **TE-03** | P2 | `TrialOfRivalsManager.cs`: `_closedSessionIds`로 미결 초대보다 먼저 도착한 `LeaveTrial`을 기록해 초대만 안전 종료하고 뒤늦은 `AcceptEntry`/`PrepArrived` 폐기 | Release 빌드 + 코드 경로 검증 |
| **TE-10** | P2 | `TrialSignpost.cs`: `_savingForOverlay` + `_saveRequestGen` + `(sceneName, profileId)` 대조로 저장 중 중복 입력 차단 및 씬 이탈·취소 후 지연 콜백 무시 | Release 빌드 + 코드 경로 검증 |
| **TE-11** | P2 | `TrialOfRivalsManager.cs`: 청동 단일 문자열 비교를 `BossArenaDetector.IsColosseumScene`으로 교체해 원작 청동·은·금 시련 웨이브 도중 신청/수락 전면 차단 | Release 빌드 + 코드 경로 검증 |
| **TC-02** | P2 | `TrialOfRivalsManager.cs`: `BossExpire` 수신 즉시 동일 변신 `_remoteGroggyHurtbox` 파괴, 보너스 타격 성공 VFX/SFX를 `GroggyBonusConfirm` 승인 응답으로 이동 | Release 빌드 + 코드 경로 검증 |
| **TC-06** | P2 | `TrialOfRivalsManager.cs`: `StockRefillRoutine`이 실제 바닥 레이캐스트(`groundY`)까지 안전 하강해 공중 3유닛 리필 종료 방지 | Release 빌드 + 코드 경로 검증 |
| **TC-09** | P2 | `TrialProtocol.cs` (`TrialJarState`): 첫 타 단일 시계 앵커 제거 → 유리병 활성 생존 구간(`now - _landedAt + 0.35f`) 기준 경계 검증으로 선행 타격 후 역순 `[10.00, 10.52, 10.26]` 수용 & 위조 클록 거부 | `HybridSmoke` `TC-09` PASS |
| **TC-13** | P2 | `TrialOfRivalsManager.cs`: `_endedJarIds` + `_pendingJarMinHits` 추적 및 `BossTransform`에 `jarId` 포함으로 생성보다 먼저 온 갱신/변신 뒤 유령 유리병 생성 차단 | Release 빌드 + 코드 경로 검증 |
| **B02** | P2 | `TrialProtocol.cs` (`TrialActionOrderTracker.TryConsumeLandImpact`), `FalseKnightBrawlBoss.cs`, `TrialOfRivalsManager.cs`: `BossActionEnd`에 `(landed, landPos, landFacing)` 실착지 정보 포함, 착지 여부 `hero.cState.onGround` 분리 및 종료 선도착 후에도 착지 충격파 1회 보장 | `HybridSmoke` `B02` PASS |
| **B05** | P2 | `GrimmBrawlBoss.cs`: `_uppercutAscentStarted` 추적로 대형 `dt` 스파이크에서도 상승 1회 보장, 3화염구는 오직 상승 후 정점/천장 접촉에서만 발사(시간 초과는 동작 복구 전용) | Release 빌드 + 코드 경로 검증 |
| **B09** | P2 | `IBrawlBoss.cs`, 보스 3종, `TrialOfRivalsManager.cs`: `BossAction` 패킷에 조작자 기준 `ownerRemainingSeconds` 전달해 선딜을 끝낼 수 없는 취소 공격은 원격에서 미활성화 | Release 빌드 + 코드 경로 검증 |
| **B10** | P2 | `TrialOfRivalsManager.cs`: 로컬 만료 잠정 중지(`_remoteBossLocallyPausedGen`)와 실제 종료 통지(`_endedTransformGens`)를 분리해 만료 직전 정상 브레이크의 남은 그로기 보너스 상자 생성 보장 | Release 빌드 + 코드 경로 검증 |
| **B11** | P2 | `HKMP/Game/Client/PlayerManager.cs`, `ClientManager.cs`, `TrialOfRivalsManager.cs`: `SetBossBodyDamageSuppressed` / `ComputeBodyDamageEnabled`로 변신 중 `/set bodydamage on` 변경 시 본체 억제를 유지하고 해제 시 최신 설정 재계산 | Release 빌드 + 코드 경로 검증 |
| **5-12** | P2 | `HybridCoop/Core/HybridCoopManager.cs`, `TrialOfRivalsManager.cs`: `CoopInput.ExclusivePromptActiveProvider`에 `TrialOfRivals.HasIncomingOffer` 포함해 결투 초대와 보스 소환 패드 조합 충돌 차단 | Release 빌드 + 코드 경로 검증 |

---

## 5. 문서·QA·CI·과거 아카이브 안내 (8건: 모두 P2)

| ID | 브랜치 | 수정 파일 및 핵심 변경 | 검증 근거 |
|---|---|---|---|
| **D03** | 양쪽 | `docs/HKMP.md`: `HKMP.csproj` 전체 직접 참조 목록(`MonoMod.RuntimeDetour`, `Animation`/`UnityWebRequest`/`IMGUI`/`JSONSerialize` 포함) 완비 및 개별 복사 대신 전체 `Managed` 폴더 `-p:References` 단일 권장 | 문서 검증 |
| **D07** | 과거 `origin/gh-pages` | `docs/design/open-design-decisions.md`: `origin/gh-pages@795c75a`의 업스트림 링크 잔존 및 Pages 게시 원본 제외 상태 명시 | 문서 검증 |
| **D12** | 과거 `codex/shade-qa` | `docs/design/open-design-decisions.md`: `codex/shade-qa@54603a6`의 누락 경로와 현행 대체 경로(`easy-hkmp:docs/design/README.md`) 명시 | 문서 검증 |
| **D13** | 양쪽 | `.github/workflows/dotnet.yml`, `tests/test_unix_installers.sh`, `tests/test_installers.ps1`: 푸시/PR마다 `test_unix_installers.sh` 필수 실행 + 별도 `release-verify` 잡에서 `HK_REFS_DIR` 미설정 시 실패 및 깨끗한 사본 `package.py` 최초 실행·서버 빌드·격리 설치 검증 강제 | 클린 아카이브 최초 패키징 + `test_unix_installers.sh` 실행 확인 |
| **5-13** | 통합 | `docs/design/02-shade-revive/aesthetic-and-verification.md`, `docs/qa/in-game-qa-guide.md` (`QA-39`): 결투 기사 절대 잔량 기준(`≥5` 깨끗, `3~4` 연기, `1~2` 위기) 분리 및 보스 아머 엄격 `<` 경계(`120`/`119`/`50`/`49` / 200) 명시 | 문서·코드 대조 완료 |
| **D16** | 통합 | `docs/qa/in-game-qa-guide.md` (`QA-47`, `QA-55`): 사용자 파일(`whitelist.json` 등) 보존 + 종료 `0`, Steam 업데이트 새 순정 보존 + 구 백업 정리 + 종료 `0`, 외부 모딩/0바이트 `SIBLING` 보존 + 종료 `2` 분리 | 문서·테스트 대조 완료 |
| **D18** | 통합 | `docs/qa/in-game-qa-guide.md` (`QA-22`): `0.60초` 잔존 문구 제거 → 각 화면 리본 출발 기준 `0.45초` 본체·폭발·`Release()`·조작 해제 일치 및 통신 지연 분리 기록 | 문서·코드 대조 완료 |
| **D19** | 통합 | `docs/qa/in-game-qa-guide.md` (`QA-23`, `QA-35`): 연결 유지 중 `DownedAck` 1회/5회 누락 재시도·안전 종료 및 연결 유지 중 `MatchEnd` >3초 지연 `MatchAbort` 상호 승수 롤백 절차 분리 추가 | 문서·코드 대조 완료 |
