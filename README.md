<p align="center">
  <img src="docs/assets/main-banner.png" alt="SnipIt — 캡처, 편집, 공유" width="100%">
</p>

# SnipIt

SnipIt은 화면을 캡처하고, 이미지 위에 설명을 붙이거나 필요한 부분만 잘라 바로 공유할 수 있는 데스크톱 앱입니다. Windows 배포본과 macOS Intel·Apple Silicon 및 Linux x64 미리보기를 제공합니다.

![SnipIt v2.7.1 편집기에서 이미지 자르기와 캡처 기록을 보는 화면](docs/assets/snipit-editor.png)

## 다운로드

[최신 SnipIt 릴리즈](https://github.com/insun2721/snipit/releases/latest)

현재 소스와 새 릴리즈는 Windows, macOS, Linux에서 사용하는 하나의 앱을 기준으로 합니다. 이전 Windows용 WPF 또는 WinUI 버전에서 전환하려면 아래 Windows x64 파일을 직접 내려받으세요.

| 운영체제 | 배포본 | 실행 방법 |
| --- | --- | --- |
| Windows x64 | [포터블 실행 파일](https://github.com/insun2721/snipit/releases/latest/download/SnipIt-Avalonia.exe) | 내려받은 실행 파일을 바로 실행합니다. .NET 설치가 필요하지 않습니다. |
| macOS Intel | [앱 번들 미리보기](https://github.com/insun2721/snipit/releases/latest/download/SnipIt-macos-x64.tar.gz) | 압축을 풀고 `SnipIt.app`을 실행합니다. 화면 기록 권한이 필요하고, 스크롤 캡처에는 손쉬운 사용 권한도 필요합니다. SnipIt 인증서로 서명되어 업데이트해도 허용한 권한이 유지됩니다. |
| macOS Apple Silicon | [앱 번들 미리보기](https://github.com/insun2721/snipit/releases/latest/download/SnipIt-Avalonia-macos-arm64.tar.gz) | 압축을 풀고 `SnipIt.app`을 실행합니다. 화면 기록 권한이 필요하고, 스크롤 캡처에는 손쉬운 사용 권한도 필요합니다. SnipIt 인증서로 서명되어 업데이트해도 허용한 권한이 유지됩니다. |
| Linux x64 | [포터블 미리보기](https://github.com/insun2721/snipit/releases/latest/download/SnipIt-Avalonia-linux-x64.tar.gz) | 압축을 풀고 SnipIt 실행 파일을 실행합니다. X11에서는 바로 캡처합니다. Wayland에서는 데스크톱 포털이 화면 공유를 묻고, GIF·스크롤 캡처에 GStreamer PipeWire 플러그인(`gstreamer1.0-pipewire` 또는 `pipewire-gstreamer`)이 필요합니다. |

macOS 기능은 Intel Mac 실기기에서 확인했습니다. Linux는 X11 가상 데스크톱(Xvfb·openbox, GTK 앱)에서 모든 캡처 모드를, Wayland는 PipeWire 화면 공유 경로를 시험 영상으로 확인했습니다. GNOME·KDE Wayland 실기기와 Apple Silicon Mac에서는 추가 검증이 필요합니다. [다운로드 체크섬](https://github.com/insun2721/snipit/releases/latest/download/SHA256SUMS.txt)

### macOS에서 처음 열기

이 릴리즈의 Mac 미리보기는 Apple 공증을 받지 않았습니다. 공식 GitHub 릴리즈에서 내려받았고, macOS가 악성 소프트웨어 여부를 확인할 수 없다고 안내할 때는 아래 단계로 SnipIt만 허용할 수 있습니다.

1. 압축을 풀고 Finder에서 `SnipIt.app`을 한 번 열어 봅니다. 경고가 나오면 닫습니다.
2. **시스템 설정 → 개인정보 보호 및 보안**으로 이동해 **보안** 아래의 **그래도 열기 (Open Anyway)**를 누릅니다.
3. 확인 창에서 **열기**를 누릅니다. macOS가 SnipIt을 예외로 저장하므로 같은 앱은 다음부터 Finder에서 바로 열 수 있습니다.

macOS가 앱이 컴퓨터를 손상시킨다고 경고하면 실행하지 마세요. [Apple의 앱 열기 및 보안 경고 안내](https://support.apple.com/en-us/102445)

## 캡처하고 편집하기

- **화면 캡처** — Windows, macOS, Linux에서 영역, 전체 화면, 활성 창, 스크롤을 캡처하거나 GIF를 녹화할 수 있습니다. 활성 창 캡처에서는 표시된 창을 클릭해 선택합니다. 스크롤 캡처는 영역을 드래그하지 않습니다. 스크롤되는 페이지나 목록 위에 포인터를 두고 스크롤 캡처 단축키를 누르면 그 부분을 찾아 자동으로 아래로 스크롤하며 긴 이미지 한 장으로 합칩니다. 메뉴나 트레이에서 시작하면 캡처할 페이지를 한 번 클릭합니다. 끝까지 내려가면 저절로 끝나고, 도중에 **Esc**나 **완료**를 누르면 그때까지 합친 이미지를 편집기로 엽니다. **취소**는 이미지를 버립니다. Windows에서는 멈춘 화면 위에서 돋보기를 보며 영역을 드래그합니다. 드래그하는 동안 스페이스바를 누르고 있으면 영역이 통째로 움직이고, 드래그하기 전에 스페이스바를 누르면 창을 클릭해 고를 수 있습니다. macOS에서는 macOS의 선택 화면으로 영역을 고르고, **설정 → 캡처 → macOS 기본 선택 화면 사용**을 끄면 Windows와 같은 돋보기 선택 화면을 씁니다(Mac 실기기에서는 아직 시험하지 않았습니다). macOS에서 창은 macOS의 선택 화면으로 고르고, 스크롤 캡처는 포인터 위치에서 스크롤하므로 캡처하는 동안 포인터를 페이지 위에 둡니다. Linux X11에서는 고정된 화면 위에서 영역을 드래그하거나 창을 클릭하고, 스크롤 캡처는 macOS처럼 포인터 위치에서 스크롤합니다. Linux Wayland에서는 영역·창 캡처를 데스크톱의 스크린샷 화면으로 고르고, GIF와 스크롤 캡처는 처음 한 번 화면 공유를 허용합니다. Wayland는 다른 앱의 창 위치를 알려 주지 않아 스크롤 캡처할 부분을 드래그로 지정하며, 원격 입력 포털이 있는 데스크톱(GNOME·KDE 등)에서는 SnipIt이 스크롤하고 없는 데스크톱에서는 직접 스크롤한 뒤 **완료**를 누릅니다.
- **GIF 녹화** — 녹화 영역 창을 옮기고 가장자리를 조절한 뒤 **녹화 시작**을 누릅니다. 녹화 중에는 화면에 빨간 테두리가 표시됩니다. **정지**를 누르면 편집기에서 GIF를 재생하고 캡처 기록에서 다시 열 수 있습니다. 편집기의 **저장**으로 애니메이션 전체를 GIF 파일로 내보낼 수 있습니다.
- **이미지 편집** — 모서리와 가장자리를 드래그해 자르고, 화살표·사각형·타원(정사각형·원 포함)·텍스트·형광펜·모자이크·블러를 추가할 수 있습니다. 실행 취소와 다시 실행, 이미지 크기 표시, 100%·창에 맞춤·확대/축소를 지원합니다.
- **이미지 고정** — **캡처 후 고정**으로 새 캡처를 바로 띄우고, **공유 → 이미지 고정**으로 편집 중인 이미지를 고정할 수 있습니다. 캡처 기록의 미리보기나 클립보드 이미지도 바로 고정할 수 있습니다. 여러 장을 위에 띄운 채 이미지나 상단 손잡이를 드래그해 옮기고, 모퉁이를 드래그하거나 Ctrl(맥에서는 ⌘)+휠로 크기를 조절할 수 있습니다. 이미지 위에서 휠을 돌리거나 위·아래 방향키를 눌러 투명도를 조절할 수 있습니다. 마우스를 올리면 슬라이더와 도구 막대가 나타나고, 벗어나면 숨겨집니다. 고정창에서 이미지나 OCR 텍스트를 복사하거나 편집기로 열 수 있고, 고정 이미지를 우클릭해도 같은 동작과 크기·불투명도 초기화를 쓸 수 있습니다.
- **이미지 우클릭 메뉴** — 편집기 이미지와 캡처 기록의 미리보기에서 복사·고정·다른 이름으로 저장·OCR을 실행할 수 있습니다. 기록은 편집기로 열거나 삭제할 수 있고, 편집기 이미지는 배율을 바꿀 수 있습니다.
- **저장과 클립보드** — 캡처를 자동 복사하거나 PNG·JPEG·BMP·GIF로 저장할 수 있습니다. 클립보드 이미지도 붙여넣어 편집할 수 있습니다.
- **단축키 안내** — 편집 도구에 마우스를 올리면 단축키가 표시됩니다. 편집기에서 F1을 누르거나 **공유 → 단축키 안내**를 열면 캡처·편집·캡처 기록·고정 이미지의 단축키를 한눈에 볼 수 있습니다.
- **캡처 기록** — 편집기 오른쪽에서 이전 캡처를 열고, 하나씩 또는 여러 개를 선택해 삭제할 수 있습니다. 목록에서 Enter로 열고 Delete로 삭제할 수 있습니다. 설정에서 보관 개수를 정하고 기록 패널의 폴더 버튼으로 저장 위치를 열 수 있습니다. Windows의 기록은 기본적으로 `%LOCALAPPDATA%\SnipIt.Avalonia\History`에 이미지 캡처는 PNG로, 녹화는 GIF로 저장됩니다.
- **텍스트 인식(OCR)** — Windows에서는 설치된 Windows OCR 언어를 사용합니다. macOS와 Linux에서 OCR을 쓰려면 Tesseract가 필요합니다.
- **밝은·어두운 테마** — **설정 → 일반 → 테마**에서 시스템 설정, 밝은 테마, 어두운 테마를 고를 수 있습니다. 고르는 즉시 열려 있는 모든 창에 반영되고, 시스템 설정은 운영체제의 밝은/어두운 모드를 따라갑니다. 테마는 SnipIt 화면에만 적용되며 캡처한 이미지의 색은 바뀌지 않습니다.
- **퀵 카드** — **설정 → 캡처 → 캡처 후**에서 켜면 캡처 직후 미리보기에서 편집기를 열거나, 지정한 폴더에 저장하거나, 이미지를 고정할 수 있습니다. 기본 동작은 편집기 열기입니다.
- **사일런트 캡처와 트레이** — 편집기를 띄우지 않고 캡처를 복사할 수 있습니다. Windows, macOS, Linux에서는 창을 닫아도 트레이(macOS에서는 메뉴 막대)에서 캡처 단축키를 사용할 수 있으며, 설정에서 로그인 시 실행과 트레이에서 시작을 조절할 수 있습니다.

<details>
  <summary>기존 Windows 편집기 화면</summary>

  ![이전 Windows 편집기의 캡처 도구와 기록 화면](docs/assets/snipit-editor-classic.png)

</details>

### 기본 캡처 단축키

| 동작 | Windows | macOS |
| --- | --- | --- |
| 영역 선택 | Ctrl + Shift + C | ⌘ + ⇧ + C |
| 전체 화면 | Print Screen | 지정 안 됨 |
| 활성 창 | Alt + Print Screen | 지정 안 됨 |
| GIF 녹화 | Ctrl + Shift + G | ⌘ + ⇧ + G |
| 마지막 사일런트 캡처 열기 | Ctrl + Shift + E | ⌘ + ⇧ + E |

설정에서 전역 캡처 단축키를 변경할 수 있습니다. macOS에서는 ⌘ 또는 ⌥가 들어간 조합이나 F1~F12를 지정할 수 있습니다. Linux X11에서는 Windows와 같은 조합을 쓰며, 데스크톱이 이미 쓰는 키(예: 많은 데스크톱의 Print Screen)는 사용할 수 없다고 알려 줍니다. 입력란을 클릭하고 사용할 키 조합을 누르면 됩니다. 스크롤 캡처는 캡처 메뉴와 트레이에서 시작할 수 있고, 전용 단축키도 설정할 수 있습니다. Linux Wayland의 전역 단축키는 데스크톱의 Global Shortcuts 포털을 통해 등록되며, 데스크톱이 확인을 요청하거나 자체 키보드 설정에서 바꾸게 할 수 있습니다.

## 업데이트

Windows, macOS, Linux 포터블 배포본은 새 정식 릴리즈를 자동으로 확인합니다. 새 버전이 있으면 편집기 상단에 **새 버전 있음** 버튼이 나타납니다. **설정 → 업데이트 → 지금 확인**에서 수동으로 확인할 수도 있습니다. **업데이트 자동 다운로드**를 켜면 다운로드와 SHA-256 검증까지 백그라운드에서 진행합니다. **설치 및 재시작**을 선택하면 SnipIt만 재시작합니다.

macOS에서는 쓰기 권한이 있는 위치의 `SnipIt.app`에서, Linux에서는 압축을 풀었을 때 생성된 프로그램 폴더에서 설치할 수 있습니다. macOS·Linux에서 v2.7.1, v2.7.7 또는 v2.7.8을 쓰고 있다면, 첫 업데이트는 [최신 배포본](https://github.com/insun2721/snipit/releases/latest)을 직접 내려받아 SnipIt을 종료한 뒤 교체하세요.

## 소스에서 실행

.NET 8 이상 SDK가 필요합니다.

```sh
dotnet run --project src.Avalonia/SnipIt.Avalonia.csproj
```

포터블 배포용 빌드는 `python scripts/build-snipit.py win-x64`로 만듭니다. Linux는 `linux-x64`, Intel Mac은 `osx-x64`, Apple Silicon은 `osx-arm64`를 지정합니다. 앱 소스나 리소스가 바뀌면 패치 버전을 한 번 올리고, 같은 작업 폴더에서 같은 입력을 다시 빌드하면 운영체제와 상관없이 그 버전을 재사용합니다. 빌드 버전 상태는 `.snipit-build/version.json`에 기록합니다. macOS 번들 패키징도 빌드된 앱의 버전을 읽어 사용합니다. 정식 릴리즈는 해당 버전 태그의 깨끗한 체크아웃에서 같은 명령에 `--release`를 추가해 빌드합니다.

버그와 기능 제안은 [Issues](https://github.com/insun2721/snipit/issues)에 남길 수 있습니다.

## 라이선스

[MIT 라이선스](LICENSE). [svrforum/snipit](https://github.com/svrforum/snipit)에서 포크했습니다.
