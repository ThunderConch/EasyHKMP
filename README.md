<p align="center">
  <img src="docs/images/banner.png" alt="Easy HKMP: Hollow Knight HybridCoop" width="100%">
</p>

<h3 align="center">
  할로우 나이트 2인 협동 & 결투 모드 (HybridCoop · 그림자 부활 · 결투의 시련 · 1-Click 설치기)<br>
  Hollow Knight 2-Player Co-op & PvP Boss Brawl Mod over Steam — No VPN, No Port Forwarding.
</h3>

<p align="center">
  Steam 최신판 <b>Hollow Knight 1.5.12620</b> 지원 (Windows · macOS · Linux / Steam Deck)<br>
  Built on <a href="https://github.com/Extremelyd1/HKMP">HKMP</a>, <a href="https://github.com/Connor-Kasper/EasyHKMP">EasyHKMP</a>, and Steam P2P by sysHashira.
</p>

---

## 주요 기능 (Highlights)

| 기능 | 설명 |
|---|---|
| **HybridCoop 탐험 & 전용 프로필** | 각자 개인 세이브를 건드리지 않는 코옵 전용 프로필, **공유 획득**(열쇠·기술·주문·일반 부적 획득·가면/영혼 조각·NPC 투표) / **개인 장착·경제·강화**(장착 부적·지오·대못 장인 강화) 분리, `F10` 호스트 설정창(Ink & Soul 스타일) |
| **그림자 부활 (Shade Revive)** | 보스전 빈사 시 원작 죽음 연출 직후 바닥 껍질에서 원작 그림자(`Hollow Shade`)가 빠져나와 동료와 교전 — 제압 시 순백 영혼 실크 리본 귀환과 함께 부활(회차별 체력 체감·3~4회차 보이드 영혼 탄 폭주). `F10`으로 일반 필드 빈사 ON/OFF 지원 |
| **원격 원작 그림자 대리 처치** | 일반 필드 사망 후 남은 파트너의 원작 그림자를 대신 처치해 어느 방에 있든 깨진 영혼 그릇과 지오를 원격 복구 |
| **4단계 보스 어그로 & 보스방 소환** | 보스방 입구 엘든링식 영혼 빛기둥 소환(`B` / `G`), 최소 2초 유지·폭딜 위협도·지속 피로도·힐 견제/부활 보호 4단계 보스 어그로, 보스 체력 기본 `1.5x` |
| **필드 잡몹 공유 (기본 ON)** | 일반 필드 잡몹도 원작 체력 `1.0x` + 개인 지오 드랍으로 함께 사냥(`F10`에서 다음 방부터 토글 가능, 생명혈 고치는 개인 유지) |
| **원작 톤 미감 · 오디오 믹스 & 다이이제틱 HUD** | 청록 유령 염색 제거, 닉네임·체력 숫자 기본 OFF(설정에서 ON 가능), 파트너 몸체 다이이제틱 체력 오라, 2인 외형 자동 구분/중복 방지(`Three Prongs`), 2인 청감 검증 기반 피격 헤드룸·클리핑 방지 오디오, 왕의 길 첫 조우 각성 연출, 업기(`G`)·벤치 워프(`V` 홀드) |
| **결투의 시련 (Trial of Rivals)** | 바보들의 투기장 4번째 영혼 표지판 & 멀티플레이 메뉴 해금 · 9가면/순수 대못/40부적/11칸 임시 평준화(세이브 100% 원복) · 3/5 스톡 시스템 · 수집가 보스 유리병 4타 막타 쟁탈 → **호넷 · 거짓 기사 · 그림** 3대 역할군 보스 직접 변신(0.7초 포효 락 · 40% 폭딜 캡 · 그로기) · 텍스트 0줄 다이이제틱 석판/레버 · 채워지는 선승제 기둥(`∞`/2선승/3선승) · 스킨 교체 거울 석상 |

---

## 1-Click 설치 (Installation)

별도 압축 해제나 Lumafly 없이 **OS별 파일 1개만 받아 실행**하면 기존 세이브 백업 + Modding API `v78` + EasyHKMP 설치가 자동으로 완료됩니다.

> **지원 게임 버전**: Steam 최신판 **Hollow Knight `1.5.12620`** 단독 지원 (구버전 `1.5.78` 감지 시 Steam 베타를 **`없음(None)`** 으로 전환하도록 안내합니다).

- **Windows**: `EasyHKMP-Installer.exe` 다운로드 후 더블클릭 실행 *(Windows 10/11 기본 내장 .NET 4.7.2 사용)*
  - 서명되지 않은 커뮤니티 모드이므로 Windows SmartScreen 파란 경고창이 뜨면 **`추가 정보(More info)` → `실행(Run anyway)`** 을 클릭하세요.
- **macOS**: `EasyHKMP-Installer.command` 다운로드 후 **우클릭 → 열기(Open)** *(Gatekeeper 경고가 뜨면 `시스템 설정 > 개인정보 보호 및 보안`에서 열기 허용; 브라우저 다운로드로 실행 권한이 빠졌다면 터미널에서 `bash EasyHKMP-Installer.command` 로 실행하거나 권한이 유지되는 `EasyHKMP.zip`을 이용하세요)*
- **Linux / Steam Deck**: `EasyHKMP-Installer.sh` 다운로드 후 터미널에서 `chmod +x EasyHKMP-Installer.sh && ./EasyHKMP-Installer.sh` *(또는 파일 관리자에서 실행 권한 부여 후 더블클릭)*

### 원클릭 완전 순정 복원 / 제거 (Uninstall & Restore Vanilla)
- 설치 파일(`EasyHKMP-Installer.exe` / `.command` / `.sh`)을 다시 실행해 **`[2] 완전 순정 복원 (Uninstall & Restore Vanilla)`** 을 선택하거나 터미널에서 `--uninstall` 플래그로 실행하면 설치 매니페스트(`Managed/EasyHKMP-install-manifest.tsv`) SHA-256 검증을 거쳐 **EasyHKMP가 직접 설치·백업한 순정 `Assembly-CSharp.dll` 원복 + 설치된 `Managed/Mods/HKMP` 파일 정리 + EasyHKMP Lumafly 항목 정리**까지 안전하게 완료됩니다.
- **플레이어 세이브 파일(`user*.dat` · `HybridCoop/`), `Documents/Hollow Knight Backup`, `HybridCoop/EasyHKMP Backups`, 사용자 설정(`whitelist.json` 등), 그리고 외부 모드/백업 파일은 절대 삭제·덮어쓰지 않습니다.** (복원이 부분적으로만 완료된 경우 종료 코드 `2`와 Steam 무결성 검사 안내를 반환합니다.)
- 수동으로 모드만 비활성화하려면 사용자 설정(`whitelist.json`, `Skins/` 등)을 보존한 채 `hollow_knight_Data/Managed/Mods/HKMP` 안의 모드 바이너리(`HKMP.dll`, `BouncyCastle.Cryptography.dll`)만 제거하거나 이동하세요.

---

## 기본 조작키 (Controls)

| 기능 | 키보드 | 게임패드 |
|---|---|---|
| **호스트 설정창 (Host 전용)** | `F10` | — |
| **보스방 입구 소환** | `B` (입구 안쪽 `G`) | `↑ + 빠른 지도(LB/L1)` |
| **업기 (Carry) / 소환 수락** | `G` / `Y` | `↑ + 빠른 지도(LB/L1)` |
| **NPC 분기 투표 수락** | `Y` | `↑ + 빠른 지도(LB/L1)` `0.6초` 길게 *(업기 탭과 분리)* |
| **감정 표현 휠** | `G` 길게(`0.22초+`) | 왼쪽 스틱 클릭 |
| **합류·투표 거절** | `N` | `↓ + 빠른 지도(LB/L1)` |
| **파트너 벤치 워프** | `V` (**이동 시작까지 길게 유지**, ~1.2초+안전 확인 · **영혼 33 소모**) | `↓ + 빠른 지도(LB/L1)` 이동 시작까지 유지 (**영혼 33 소모**) |
| **결투 표지판 / 준비 벤치 / 스킨 거울** | `↑` | `↑` |
| **결투 초대 수락** | `F` | `↑ + 빠른 지도(LB/L1)` |
| **결투 준비실 Ready / 레버** | `F` 또는 **대못 공격** | **Ready 석상·레버 대못 공격 전용** |
| **채팅** | `T` | 설정에서 지정 가능 |

---

## 문서 · 설계 · 빌드 (Docs & Building)

- **전체 기획 · 설계 문서 인덱스**: [docs/design/README.md](docs/design/README.md)
  - [HybridCoop 핵심 아키텍처](docs/design/01-hybrid-coop-core/overview.md)
  - [그림자 부활 & 첫 조우 GDD](docs/design/02-shade-revive/shade-revive-gdd.md) · [미감 & 검증](docs/design/02-shade-revive/aesthetic-and-verification.md)
  - [3-OS 1-Click 설치기 사양](docs/design/03-one-click-installer/installer-spec.md)
  - [결투의 시련 (Trial of Rivals) GDD](docs/design/04-trial-of-rivals/boss-brawl-gdd.md)
  - [기획 · 배포 의사결정 기록 (`D-01`~`D-22`)](docs/design/open-design-decisions.md)
- **인게임 통합 QA 가이드 (`QA-01`~`QA-55`)**: [docs/qa/in-game-qa-guide.md](docs/qa/in-game-qa-guide.md) · [최종 재감사 48건 해결 대조표](docs/qa/audit-68e404e-resolution.md) · [이전 감사 해결 대조표](docs/qa/audit-325471d-resolution.md) · [로컬 2인 회귀 기록](docs/qa/local-duo-regression.md) · [결투 연출 & 2인 음향 검증](docs/qa/trial-feel.md)
- **HKMP 명령어 · 서버 설정 · 커스텀 스킨 · 개발 빌드 가이드**: [docs/HKMP.md](docs/HKMP.md) · [FORK_CHANGES.md](FORK_CHANGES.md)
- **개인정보 / 텔레메트리**: 이 포크(`ThunderConch/EasyHKMP`)는 플레이어 수 집계 텔레메트리를 비활성화했으며, 게임 시작 시 GitHub 최신 릴리스 버전 확인만 수행합니다(`설정 > HKMP`에서 끌 수 있습니다).
- **1-Click 패키징 명령** *(사전 요구사항: .NET 9 SDK + Python 3 + Hollow Knight `1.5.12620` `Managed` 참조 경로; `HKMP.csproj`·`HKMPServer.csproj`·`OneClickInstaller` 모두 깨끗한 클론에서 최초 1회 실행으로 빌드/패키징 가능)*:
  ```bash
  dotnet restore HKMP/HKMP.csproj
  dotnet restore HKMPServer/HKMPServer.csproj
  dotnet restore installer/OneClickInstaller/OneClickInstaller.csproj
  python installer/package.py REFERENCES_1.5.12620
  ```

---

## Credits & License

- Built on **[HKMP](https://github.com/Extremelyd1/HKMP)** by Extremelyd1 and contributors, and **[EasyHKMP](https://github.com/Connor-Kasper/EasyHKMP)** by Connor-Kasper.
- Steam P2P transport builds on work by **sysHashira**.
- This is an unofficial community fork (`ThunderConch/EasyHKMP`). Please report issues on **[ThunderConch/EasyHKMP Issues](https://github.com/ThunderConch/EasyHKMP/issues)**, not to upstream HKMP or Team Cherry.
- Licensed under **LGPL-2.1** — see [LICENSE](LICENSE).
