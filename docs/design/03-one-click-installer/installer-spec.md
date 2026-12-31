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
2. **할로우 나이트 버전 자동 판별 (`1.5.12620` 단독 지원)**: Steam 최신판 `1.5.12620`을 자동 검증하고 필수 의존성(`HKMP.dll` + `BouncyCastle.Cryptography.dll`) 누락 시 설치를 즉시 중단(구버전 감지 시 `'None' (1.5.12620)` 전환 안내).
3. **세이브 자동 백업**: 설치 직전 기존 세이브 폴더를 자동 백업(`Documents/Hollow Knight Backup` — 동일 초 충돌 시 고유 접미사로 기존 백업 보존 — 및 게임 내 `HybridCoop/EasyHKMP Backups/` 최대 10개 롤링 백업).
4. **Lumafly 공존**: Lumafly 설정 파일(`InstalledMods.json`)에 EasyHKMP를 커스텀 모드로 등록해 *"Update All"* 시 기존 HKMP로 덮어씌워지는 사고 방지(기존 사용자 커스텀 항목은 매니페스트로 구분해 보존). 중복 HKMP 사본은 `Mods/Disabled`로 안전 이동.
5. **매니페스트 기반 원클릭 완전 순정 복원 (Uninstall)**: 설치기 실행 시 **`[1] 설치 / 업데이트`** · **`[2] 완전 순정 복원 (제거)`** 선택지(및 `--uninstall` CLI 플래그)를 제공.
   - 설치 시 `Managed/EasyHKMP-install-manifest.tsv`에 모든 설치·수정 파일(`MAIN`, `SIBLING`, `API_ADDED`, `MOD_FILE`, `LUMAFLY`)의 `BEFORE_SHA256`·`AFTER_SHA256`을 기록.
   - 순정 DLL 백업(`*.vanilla.bak`)은 PE 헤더(`MZ`/`PE\0\0`) + CLR/CLI 메타데이터 + `HeroController` + `!ModHooks`까지 검증하며, Steam 업데이트로 게임이 새 순정 DLL을 내려받은 경우 옛 백업으로 덮어쓰지 않고 보존.
   - EasyHKMP가 소유하지 않은 외부 DLL/백업(`Other.dll` 등), 사용자 파일(`whitelist.json` 등), 외국 Lumafly 항목, **플레이어 세이브 파일과 백업 폴더는 절대 삭제·수정하지 않습니다.** 복원이 부분적으로만 완료된 경우 종료 코드 `2`와 Steam 무결성 검사 안내를 반환합니다.
