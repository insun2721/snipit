## 첫 SnipIt Avalonia 릴리즈

- Windows에서 영역, 전체 화면, 활성 창, GIF 녹화와 스크롤 캡처를 지원합니다. 스크롤 캡처는 영역을 선택한 뒤 직접 또는 자동으로 스크롤해 하나의 긴 이미지로 합칩니다.
- 이미지 편집, 텍스트 직접 입력, 크롭, 줌, 캡처 기록 미리보기와 다중 선택 삭제, 클립보드 복사·붙여넣기, OCR을 제공합니다.
- Windows에서 창을 닫으면 트레이에 남습니다. 로그인 시 자동 시작, 트레이에서 시작, 업데이트 자동 확인과 다운로드는 설정에서 조절할 수 있습니다. 업데이트 설치와 재시작은 사용자가 선택합니다.
- Settings 창의 색상을 편집기와 같은 밝은 테마로 맞췄습니다.

| 파일 | 플랫폼 |
| --- | --- |
| `SnipIt-Avalonia.exe` | Windows x64 포터블 단일 실행 파일 |
| `SnipIt-Avalonia-linux-x64.tar.gz` | Linux x64 미리보기 |
| `SnipIt-Avalonia-macos-arm64.tar.gz` | macOS Apple Silicon 미리보기, 미서명 앱 번들 |
| `SHA256SUMS.txt` | 다운로드 무결성 확인 |

Linux 캡처에는 데스크톱의 XDG Screenshot 포털이 필요합니다. Linux와 macOS용 패키지는 Windows에서 빌드한 미리보기이며, 실제 GNOME·KDE 및 Apple Silicon에서도 검증이 필요합니다. GIF 녹화, 스크롤 캡처, 로그인 자동 시작 및 설치형 업데이트는 Windows용입니다.
