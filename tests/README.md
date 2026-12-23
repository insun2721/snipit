# SnipIt 회귀 검사

.NET 8 SDK 또는 .NET 8 런타임이 포함된 SDK 환경에서 실행합니다.

```sh
dotnet run --project tests/SnipIt.Regression -c Release
```

형광펜 수평 보정, 정사각형·원 비율 맞춤, 배포 파일 선택, 버전 비교, GitHub 다운로드 주소, 체크섬, 다운로드 취소와 실패, 업데이트 파일 교체와 복구를 검사합니다. 가짜 릴리즈 응답과 임시 폴더를 사용합니다. `--live-update`를 추가하면 공개 최신 패키지도 내려받아 체크섬을 확인합니다.

Windows에서는 PowerShell 7과 .NET 9 SDK로 배포용 단일 실행 파일의 업데이트 도우미를 검증할 수 있습니다.

```powershell
python scripts/build-snipit.py win-x64 -o .snipit-build/update-test
./tests/Test-UpdateHelper.ps1 -SnipItExe ./.snipit-build/update-test/SnipIt-Avalonia.exe
```

이 검사는 임시 실행 파일로 기존 프로세스 종료 대기, 한글·공백 경로, 실행 파일 교체와 백업, 새 프로세스 시작을 확인합니다.

현재 설치와 별도로 앱을 실행할 때는 테스트 프로세스의 `SNIPIT_DATA_DIRECTORY`를 절대 경로의 임시 폴더로 지정하면 설정과 캡처 기록이 분리됩니다. 전역 단축키 충돌을 피하려면 테스트 프로필에서 다른 키를 지정하거나 버튼을 사용하세요. 테스트가 끝나면 트레이 메뉴의 **SnipIt 종료**로 테스트 앱을 종료합니다.
