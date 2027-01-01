# EasyHKMP — HybridCoop & Trial of Rivals 설계 문서

> **그림자 QA 보관본** · `codex/shade-qa` 당시의 기능과 구현 상태를 기록한 문서입니다. 현재 기능과 배포 기준은 [통합판 설계 목차](https://github.com/ThunderConch/EasyHKMP/blob/easy-hkmp/docs/design/README.md)와 [설치 안내](https://github.com/ThunderConch/EasyHKMP/blob/easy-hkmp/README.md)에서 확인하세요. 결투 설계는 통합판 문서로 연결합니다.

> **핵심 철학**: *"모드 티를 지우고, 팀 체리가 직접 만든 것처럼."*  
> 할로우 나이트(Hollow Knight)의 침묵, 긴장감, 원작 레벨 디자인을 훼손하지 않으면서 **둘이서 함께 모험하고, 보스를 공략하고, 때로는 투기장에서 겨루는** 2인 멀티플레이 확장 설계 문서 모음입니다.

---

## 설계 4대 원칙

1. **원작 감성 최우선 (`Ink & Soul`)**
   - 촌스러운 원색 UI·설명 텍스트·게이지 바를 배제하고, **칠흑 공허(Ink) · 순백 영혼(Soul) · 도자기 가면 파편 · 원작 SFX 레이어링**으로 상태를 전달합니다.
2. **텍스트 0줄 다이이제틱(Diegetic) 전달**
   - "체력 몇 칸 남음", "부활 3/5", "보스 선택 메뉴" 같은 텍스트 대신, **캐릭터 몸체 오라·균열 빛·유리병 금·아레나 석판 레버**처럼 세계관 안의 물체로 직관적으로 읽히게 만듭니다.
3. **레벨 디자인 & 밸런스 존중 (악용 차단)**
   - 코옵이라고 해서 원작의 플랫포밍 긴장감이나 시퀀스 브레이크 방지를 무너뜨리지 않습니다. 모든 편의 기능(필드 부활, 미방문 벤치 워프 등)은 **기본값부터 원작 경험을 지키는 방향**으로 설계했습니다.
4. **세이브 안전 & 진입 장벽 제거**
   - 싱글 플레이어 세이브는 절대 오염시키지 않으며(전용 코옵 프로필 분리 · PvP 평준화 무오염 스냅샷), 모딩 지식이 없는 친구도 **파일 1개 더블클릭**으로 바로 합류할 수 있어야 합니다.

---

## 문서 구조 (기능 · 브랜치별 정리)

| 디렉터리 | 문서 | 대상 브랜치 | 핵심 의도 |
|---|---|---|---|
| `01-hybrid-coop-core/` | [overview.md](01-hybrid-coop-core/overview.md) | `easy-hkmp` | **왜 "필드 잡몹 공유 기본 ON(F10 전환) + 공유 보스" 하이브리드인가?** 전용 세이브, 동행(Carry), 벤치 워프, 보스 소환 사인, NPC 투표, 왕의 길 침묵 각성 |
| `02-shade-revive/` | [shade-revive-gdd.md](02-shade-revive/shade-revive-gdd.md) | `feat/shade-revive` | **보스전 탈출 그림자 부활** · 다운 횟수 에스컬레이션 & 부활 체력 체감 · 일반 필드 기본 OFF 이유 · 크로스씬 그림자 처치 · 13개 엣지 케이스 |
| `02-shade-revive/` | [aesthetic-and-verification.md](02-shade-revive/aesthetic-and-verification.md) | `feat/shade-revive` | **Ink & Soul 비주얼/오디오 가이드** · 시머 우선/지연 속삭임 UI · `VisualShowcase` & `HybridSmoke` 자동 검증 |
| `03-one-click-installer/` | [installer-spec.md](03-one-click-installer/installer-spec.md) | `feat/shade-revive` | **Win · macOS · Linux/Steam Deck 원클릭 설치기** — 압축 해제 없이 파일 1개로 Steam 경로·게임 버전 자동 판별 + 세이브 백업 |
| 통합판 외부 문서 | [boss-brawl-gdd.md](https://github.com/ThunderConch/EasyHKMP/blob/easy-hkmp/docs/design/04-trial-of-rivals/boss-brawl-gdd.md) | `easy-hkmp` | **결투의 시련 (Trial of Rivals)** — 3스톡 · 4타 보스 영혼 유리병 · 15초 비대칭 보스 변신 · 40% 리키 버킷 · 준비실 석판/레버 & 드르륵 다이얼 |

---

## 보관 당시 구현 현황

- **완료 & 병합 기반 (`easy-hkmp`)**: Steam P2P 연결, 전용 코옵 프로필, 하이브리드 코옵 코어, 동행(Carry), 벤치 워프, 보스 소환 사인, NPC 선택 투표, 왕의 길 각성 연출
- **PR #1 구현 완료 (`feat/shade-revive`)**: 필드 잡몹 공유 기본 ON(F10 전환), 4단계 보스 어그로, 탈출 그림자 부활, 다운 횟수 에스컬레이션 & 부활 체력 체감, 크로스씬 원격 그림자 처치, 13개 엣지 케이스 하드닝, `VisualShowcase`, 3 OS 1-Click 설치기
- **Phase 1 구현 완료 (`feat/trial-of-rivals`)**: 바보들의 투기장 아레나 + 3↔5스톡 + 4타 유리병 + 호넷 `IBrawlBoss` + 준비실 다이이제틱 석판/레버 & 64비트 다이얼 + 솔로 표지판 인게임 오버레이 → 추후 Phase 2(거짓 기사·그림) → Phase 3+(전체 본편 보스 확장)
