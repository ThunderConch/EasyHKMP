# 03. 원클릭 설치기 (1-Click Single-File Installer)

> **대상 브랜치**: `easy-hkmp` (통합 기본 브랜치)<br>
> **관련 모듈**: `installer/OneClickInstaller/`, `installer/package.py`, `installer/install*.{ps1,sh}`

---

## 1. 기획 의도 — *"모딩을 한 번도 안 해본 친구도 더블클릭 한 번으로"*

할로우 나이트 멀티플레이의 가장 큰 진입 장벽은 코드가 아니라 **설치 과정**입니다.
- 기존 방식: Lumafly 설치 → Modding API 패치 → HKMP 수동 압축 해제 → `Managed/Mods` 폴더 찾기 → Steam 1.5.78 vs 1.5.12620 버전 불일치로 크래시.
- **목표**: 친구에게 **파일 딱 1개**만 보내주면, 압축 해제도 터미널 명령어도 없이 **더블클릭 한 번으로 자동 설치 및 완전 순정 복원 완료**.

---

## 2. 플랫폼별 단일 파일 패키징 전략

`installer/package.py`가 빌드 산출물(`HKMP.dll` 등)과 OS별 스크립트를 묶어 **3대 OS 원클릭 아티팩트**를 자동 생성합니다.

| 플랫폼 | 배포 파일 | 동작 방식 |
|---|---|---|
| **Windows** | `EasyHKMP-Installer.exe` | .NET 단일 파일 실행기(`OneClickInstaller.csproj`). 내부에 임베드된 `EasyHKMP.payload.zip`을 임시 폴더에 풀고 `install.ps1`을 `-ExecutionPolicy Bypass`로 자동 실행 후 임시 파일 정리(`--uninstall` 인자 전달 지원). |
| **macOS** | `EasyHKMP-Installer.command` | 페이로드가 자체 포함된(Self-extracting) `.command` 번들. Finder에서 실행하면 터미널이 자동 실행되며 App Management 권한 안내 및 `--uninstall` 플래그까지 처리. |
| **Linux / Steam Deck** | `EasyHKMP-Installer.sh` + `.desktop` | Steam Deck 데스크톱 모드에서 바로 실행 가능한 단일 쉘 번들. Native Linux 및 Proton(Compatdata) 경로와 `--uninstall` 플래그 모두 지원. |

---

## 3. 자동 판별 & 안전장치

1. **Steam / 게임 폴더 자동 탐색**: 기본 Steam 라이브러리·보조 드라이브·SD 카드(Steam Deck)·Microsoft Store 경로를 자동 탐색하고, 못 찾으면 폴더 선택 프롬프트 제공.
2. **할로우 나이트 버전 자동 판별 (`1.5.12620` 단독 지원) & 사전 무결성 검증**: Steam 최신판 `1.5.12620`을 자동 검증하고, 게임 파일에 손대기 **전**에 `files/checksums.tsv` 기반 `HKMP.dll`·`BouncyCastle.Cryptography.dll`의 **정확한 크기·SHA-256 해시 및 PE32(+)/CLR 헤더(`>=4096B`, `MZ`, `PE\0\0`, non-zero CLR RVA)** 를 먼저 검사합니다(64바이트 절단·변조 파일 포함 손상 시 0바이트 변경으로 즉시 중단; 구버전 감지 시 `'None' (1.5.12620)` 전환 안내). Windows 재설치(`REPAIR`) 시에도 `Assembly-CSharp.dll`뿐 아니라 필수 형제 DLL(`Mono.Cecil.dll` 등) 누락 여부를 확인해 자동 복구합니다.
3. **세이브 자동 백업 & 인게임 업데이터 트랜잭션 안전성**: 설치 직전 기존 세이브 폴더를 자동 백업(`Documents/Hollow Knight Backup` — 동일 초 충돌 시 고유 접미사로 기존 백업 보존 — 및 게임 내 `HybridCoop/EasyHKMP Backups/` 최대 10개 롤링 백업). 인게임 업데이터(`Updater.cs` + `UpdaterFileSwap.cs`)도 매회 격리된 임시 스테이징 폴더를 사용해 사용자 `*.old`/`*.new` 수동 백업을 건드리지 않으며, 교체 후 설치 매니페스트(엄격 LF)의 `MOD_FILE` SHA-256 갱신에 실패하면 교체한 DLL과 매니페스트를 원자적으로 롤백합니다.
4. **Lumafly 공존**: Lumafly 설정 파일(`InstalledMods.json`)에 EasyHKMP를 커스텀 모드로 등록하고 정확한 항목 SHA-256 시그니처를 매니페스트에 기록해 *"Update All"* 덮어쓰기와 외부 수정 항목 오삭제를 모두 방지합니다. 서명이 없는 구 v1 4열 `LUMAFLY` 행은 제거 시 안전하게 보존(종료 코드 `2`)합니다. 중복 HKMP 사본은 `Mods/Disabled`로 안전 이동.
5. **매니페스트 v2 기반 원클릭 완전 순정 복원 (Uninstall) & 실행별 트랜잭션 롤백**: 설치기 실행 시 **`[1] 설치 / 업데이트`** · **`[2] 완전 순정 복원 (제거)`** 선택지(및 `--uninstall` CLI 플래그)를 제공.
   - 설치 실행 중에는 순정 장기 백업(`Managed/EasyHKMP-backups/`)과 별개로 **이미 모딩돼 있던 기존 `Assembly-CSharp.dll`과 모든 대상 파일·매니페스트의 실행별 트랜잭션 스냅샷**을 보관해, 백업·복사·매니페스트 기록 어느 단계에서 실패하든 즉시 교체 직전 상태로 100% 롤백합니다.
   - 강제 종료된 실행이 남긴 임시 파일은 다음 설치나 제거를 막지 않습니다. 임시 파일 이름은 실행마다 다르며, 남은 파일을 대신 지우지는 않습니다. Windows의 `Ctrl+C`도 롤백을 거칩니다.
   - 주 DLL이 기록과 다른 새 순정판이면 Steam이 게임을 바꾼 것으로 봅니다. 이때 함께 바뀐 형제 DLL도 새 원본으로 삼습니다. 그래서 재설치한 뒤 제거해도 이전 게임판의 파일로 돌아가지 않습니다.
   - 소유 백업은 전용 하위 폴더 `Managed/EasyHKMP-backups/`에 저장해 **기존 제3자 `*.vanilla.bak`을 절대 덮어쓰거나 삭제하지 않습니다** *(기존 pre-manifest EasyHKMP `hybrid16`/`17` 업그레이드 편입 시에도 해당 `.vanilla.bak`의 게임 버전이 현재 설치판(`1.5.12620`)과 정확히 일치할 때만 복사 편입하며, 구버전 `1.5.78` 백업은 편입·복원 거부)*.
   - 설치 매니페스트(`Managed/EasyHKMP-install-manifest.tsv`)는 3개 OS 모두 엄격한 LF(`\n`)로 기록하며 Unix 제거기는 CRLF `\r`도 안전하게 제거해 Proton 크로스환경을 방어합니다.
   - 순정 DLL 복원은 `curSha == AFTER_SHA256` 일치 및 백업 PE/CLR/CLI(`MZ`/`PE\0\0`/`HeroController`/`!ModHooks`) + 동일 게임 버전 검증 통과 시에만 수행하며, Steam 업데이트된 새 순정 DLL은 유지+구 백업 정리 후 `0` 반환, 외부 모딩 DLL·0바이트 손상 `SIBLING`·파일 잠금·외부 수정 `MOD_FILE`·서명 없는 구 `LUMAFLY`는 **현재 파일과 검증 백업 및 잔여 매니페스트를 모두 보존하고 종료 코드 `2`** 및 안내를 반환합니다.
   - 비-TTY 실패/다중 설치 감지 시 단일 파일(`.sh`/`.command`)과 압축 해제 ZIP(`bash install-linux.sh`/`bash install-mac.sh`) 재시도 명령을 구분해 안내합니다.
   - **플레이어 세이브 파일과 백업 폴더, 사용자 설정(`whitelist.json`, `Skins/`), 수동 설치 파일은 절대 삭제·수정하지 않습니다.**
