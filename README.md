# PinePulse

PineDock과 같은 톤의 **작은 성능 모니터 창** (Windows). 작업 관리자 ‘성능’ 탭처럼 보되, 1초마다 뚝뚝 끊기지 않고 **부드럽게 흐르는** 실시간 차트를 그려요.

## 특징
- **52개 안팎의 항목**(CPU·코어별·메모리·GPU·디스크·네트워크·온도·전력·배터리·프로세스 …) 중 원하는 것만 골라 보기
- 창 크기·열 수에 맞춰 **배치와 높이가 자동으로 바뀜** (작게/보통/크게)
- 온도: NVIDIA GPU(NVML), 디스크(관리자 권한 없이), CPU는 LibreHardwareMonitor가 켜져 있으면 연결
- 테마 8종 + PineDock 테마 따라가기, 투명도, 클릭 통과(게임 오버레이), 단축키 `Ctrl+Alt+P`
- **문제 진단**: CPU·메모리·디스크·온도 문제의 원인과 해결 방법 안내 (앱 끝내기·임시 파일 정리는 확인 후에만)
- 가벼움: 기본 9항목에서 PC 전체 CPU의 약 1%, 배터리일 땐 자동 절전

## 쓰는 법
[Releases](../../releases)에서 `PinePulse.exe`를 받아 실행하면 끝 (설치 없음). Windows 10/11 64비트, .NET Framework 4.x(기본 포함).
서명되지 않은 파일이라 처음 실행할 때 SmartScreen이 경고하면 “추가 정보 → 실행”.

## 안전
- 관리자 권한·커널 드라이버·서비스 변경을 쓰지 않아요. 설정은 `%APPDATA%\PinePulse`에만 저장해요.
- 레지스트리는 **‘시작 시 실행’을 직접 켰을 때만**, 내 사용자 영역(HKCU Run)에 한 줄 써요 (기본은 꺼짐).
- 시스템·보안 프로세스(explorer, svchost, 백신 등)와 Windows 폴더의 프로그램은 ‘끝내기’ 대상에서 제외돼요. 끝내기·임시 파일 정리는 누를 때마다 확인을 받아요.
- 임시 파일 정리는 `내 프로필\AppData\Local\Temp`가 기본 위치일 때만 동작해요 (정션·OneDrive 등으로 옮겨져 있으면 거부).
- DLL은 System32에서만 불러와요 (exe 옆의 가짜 DLL을 먼저 읽지 않게).
- 받은 파일 확인: 릴리스 노트의 SHA-256과 비교하세요 — `Get-FileHash PinePulse.exe`. 서명이 없는 파일이라 SmartScreen 경고가 뜰 수 있어요. 직접 빌드(`build.ps1`)하는 것도 가능해요.
- 자세한 기준은 `docs/요구사항.md`(R31–R34).

## 빌드
`powershell -File build.ps1` (Windows에 있는 .NET Framework csc만 필요). 전체 점검: `powershell -File tools\verify.ps1`.

## 한계
개발 PC 한 대(Intel + NVIDIA 노트북)에서만 시험했어요. AMD/Intel 전용 그래픽이나 데스크톱에서는 일부 항목이 안 보일 수 있어요.
