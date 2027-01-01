# EasyHKMP — HybridCoop & Trial of Rivals 설계 문서

> **핵심 철학**: *"모드 티를 지우고, 팀 체리가 직접 만든 것처럼."*<br>
> 할로우 나이트(Hollow Knight)의 침묵, 긴장감, 원작 레벨 디자인을 훼손하지 않으면서 **둘이서 함께 모험하고, 보스를 공략하고, 때로는 투기장에서 겨루는** 2인 멀티플레이 확장 설계 문서 모음입니다.

---

## 설계 4대 원칙

1. **원작 감성 최우선 (`Ink & Soul`)**
   - 촌스러운 원색 UI·설명 텍스트·게이지 바를 배제하고, **칠흑 공허(Ink) · 순백 영혼(Soul) · 도자기 가면 파편 · 원작 SFX 레이어링**으로 상태를 전달합니다.
2. **텍스트 0줄 다이이제틱(Diegetic) 전달**
   - "체력 몇 칸 남음", "부활 3/5", "보스 선택 메뉴" 같은 텍스트 대신, **캐릭터 몸체 오라·균열 빛·유리병 금·아레나 석판 레버·승리 기둥 영혼 구슬**처럼 세계관 안의 물체로 직관적으로 읽히게 만듭니다.
3. **레벨 디자인 & 밸런스 존중 (악용 차단)**
   - 코옵이라고 해서 원작의 플랫포밍 긴장감이나 시퀀스 브레이크 방지를 무너뜨리지 않습니다. 모든 편의 기능(필드 부활, 미방문 벤치 워프 등)은 **기본값부터 원작 경험을 지키는 방향**으로 설계했습니다.
4. **세이브 안전 & 진입 장벽 제거**
   - 싱글 플레이어 세이브는 절대 오염시키지 않으며(전용 코옵 프로필 분리 · PvP 평준화 무오염 스냅샷), 모딩 지식이 없는 친구도 **파일 1개 더블클릭**으로 설치부터 완전 순정 복원까지 바로 처리할 수 있어야 합니다.

---

## 문서 구조 (기능 · 브랜치별 정리)

| 디렉터리 | 문서 | 통합 상태 (`easy-hkmp`) | 핵심 의도 |
|---|---|---|---|
| `01-hybrid-coop-core/` | [overview.md](01-hybrid-coop-core/overview.md) | `easy-hkmp` 통합 완료 | **왜 "필드 잡몹 공유 기본 ON(F10 전환) + 공유 보스" 하이브리드인가?** 전용 세이브, 동행(Carry), 벤치 워프, 보스 소환 사인, NPC 투표, 왕의 길 침묵 각성 |
| `02-shade-revive/` | [shade-revive-gdd.md](02-shade-revive/shade-revive-gdd.md) | `easy-hkmp` 통합 완료 *(보존: `feat/shade-revive`)* | **보스전 탈출 그림자 부활** · 다운 횟수 에스컬레이션 & 부활 체력 체감 · 일반 필드 기본 OFF 이유 · 크로스씬 그림자 처치 · 13개 엣지 케이스 |
| `02-shade-revive/` | [aesthetic-and-verification.md](02-shade-revive/aesthetic-and-verification.md) | `easy-hkmp` 통합 완료 | **Ink & Soul 비주얼/오디오 가이드** · 시머 우선/지연 속삭임 UI · `VisualShowcase` & `HybridSmoke` 자동 검증 |
| `03-one-click-installer/` | [installer-spec.md](03-one-click-installer/installer-spec.md) | `easy-hkmp` 통합 완료 | **Win · macOS · Linux/Steam Deck 원클릭 설치기 & 순정 복원** — 압축 해제 없이 파일 1개로 자동 설치·백업·완전 순정 복원(`--uninstall`) |
| `04-trial-of-rivals/` | [boss-brawl-gdd.md](04-trial-of-rivals/boss-brawl-gdd.md) | `easy-hkmp` 통합 완료 *(동기화: `feat/trial-of-rivals`)* | **결투의 시련 (Trial of Rivals)** — 3↔5스톡 · 4타 수집가 유리병 · 15초 보스 변신(**호넷 · 거짓 기사 · 그림**) · 40% 리키 버킷 · 준비실 석판/레버 · 채워지는 선승제 기둥 · 스킨 거울 석상 |
| *(결정 기록)* | [open-design-decisions.md](open-design-decisions.md) | `easy-hkmp` 확정 기록 | `D-01`~`D-22` 배포·버전·기획·오디오 의사결정 확정 이력 |
| *(감사 추적)* | [../qa/audit-68e404e-resolution.md](../qa/audit-68e404e-resolution.md) | `easy-hkmp` 최종 해결 대조표 | 최종 외부 적대적 재감사(`68e404e`, 48건) 전량 수정·변이·3-OS 검증 대조표 ([이전 58건 대조표](../qa/audit-325471d-resolution.md)) |

---

## 구현 현황 요약

- **통합 완료 (`easy-hkmp`, `3.0.0-easy24-hybrid20` / 프로토콜 `trial-13`)**: Steam P2P 연결, 전용 코옵 프로필(깊은 클론 스냅샷 · 비동기 저장 벤치 재병합 · JSON 사전 격리 삭제), 결정론적 씬 로드 엔티티 ID 부여 + 서버 순번 검증 `ShareFieldEnemies`(기본 ON) · 공유 보스 4단계 어그로, 동행(Carry), 벤치 워프(영혼 33 · 확인 중 95% 대기), 단일 보스 테이블 소환 사인(문 좌표 기준 이탈·역순 취소·선입장 수락), 그림자 부활(1회성 유한 전멸 유예 · 페이즈 공백 유지 · 연속 빈사 재스폰 · 0.45s 귀환 동기화) & 크로스씬 원격 그림자 처치, 2인 외형 구분(`Three Prongs`), 2인 오디오 믹스 헤드룸, **결투의 시련 Phase 1+2 풀패키지(호넷 · 거짓 기사 · 그림 3대 역할군, 3단계 `MatchStartCommit`/`Cancel` 개전 핸드셰이크 · 게스트 초기/토글 대기 잠금 · 호스트 단독 `ScoreSeq` & 지연 `MatchAbort` 역산 · 선딜 잔여시간 동기화 · 본체 접촉 피해 동적 억제 · 준비실 채워지는 선승제 영혼 구슬 기둥 `∞`/2선승/3선승 · 스킨 거울 석상 · 수집가 유리병 균열 강화)**, **3-OS 1-Click 설치기(실행별 트랜잭션 롤백 · `checksums.tsv`+PE/CLR 검증 · 구판 백업 편입 거부 · 0바이트 `SIBLING` 보호 · 엄격 LF 매니페스트 · 업데이터 원자 롤백) & 순정 복원(`--uninstall`)**
- **보존 브랜치 (`feat/shade-revive`, `3.0.0-easy24-hybrid18` / 프로토콜 `shade-10`)**: 결투의 시련 미포함 Co-op + 그림자 부활 전용 스냅샷 (공통 수정 전량 이식 완료)
- **추후 확장 (`Phase 3+`)**: 2인 Steam 원격 QA 완료 후 `IBrawlBoss` 규격 기반 본편 추가 보스 확장
