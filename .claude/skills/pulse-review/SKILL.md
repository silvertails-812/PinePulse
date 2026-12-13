---
name: pulse-review
description: PinePulse(작은 성능 모니터 창)를 빌드·자동 점검·성능 측정·스크린샷으로 검토하고, 불만 사용자 에이전트와 UI 비평 에이전트를 돌려 고칠 목록을 만든 뒤 고치는 반복 루프. "펄스 검토", "PinePulse 리뷰", "모니터 다듬어줘", "/pulse-review" 에 사용.
---

# PinePulse 검토 루프

폴더: 이 스킬이 있는 프로젝트 루트 (`PinePulse.exe`, `src/*.cs`, `docs/`).

## 1. 검증 (항상 먼저, PowerShell 에서)
```
powershell -NoProfile -ExecutionPolicy Bypass -File tools\verify.ps1
```
- 빌드 → `/test`(ALL PASS) → `/perf`(PERF PASS) → `shots\latest\*.png`.
- 테스트 설정은 `.testcfg`. 사용자의 실제 설정(%APPDATA%\PinePulse)·켜 둔 PinePulse.exe 는 건드리지 않는다.
- FAIL 이 있으면 그것부터 고친다. 성능 숫자가 나빠졌으면 `/probe` 로 항목별 비용을 본다.

## 2. 검토 에이전트 두 개를 동시에 (백그라운드)
`.claude/agents/` 의 정의를 그대로 프롬프트로 넘긴다 (로드 안 됐으면 general-purpose 에 파일 내용을 붙여서):
- **pulse-users** — 불만 많은 사용자 6명(노트북 게이머·저사양·하드웨어 매니아·PineDock 미니멀리스트·색약·4K 다중 모니터).
- **pulse-ui-critic** — 스크린샷을 `docs/디자인원칙.md`·PineDock 톤 기준으로 비평.
둘 다 "고칠 목록(심각도 순, 파일:줄)" 만. 코드는 안 고친다.

## 3. 고치기
- 두 보고를 합쳐 심각도 순으로 고치고 1단계를 다시 돌린다.
- 새 기능 → `docs/요구사항.md` 에 R 번호, `src/Program.cs` 의 `Tests.Body()` 에 점검, 필요하면 `tools/verify.ps1` 에 스크린샷.
- 성능: 프레임마다 모양을 다시 계산하지 말 것(BitmapCache 그림을 옮기기만), 비싼 카운터는 그 타일이 켜졌을 때만.
- 2회 반복해도 남는 항목은 사용자에게 보고하고 멈춘다.

## 4. 금지
- 사용자 동의 없이 자동 시작(레지스트리 Run) 켜기, 실제 설정 덮어쓰기, 켜 둔 PinePulse 끄기.
- 관리자 권한·커널 드라이버(WinRing0 등) 끼워 넣기 — 온도는 NVML·디스크 IOCTL·LibreHardwareMonitor 연결로만.
