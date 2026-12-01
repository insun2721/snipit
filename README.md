<p align="center">
  <img src="docs/assets/main-banner.png" alt="SnipIt — 캡처, 편집, 공유" width="100%">
</p>

# SnipIt

SnipIt은 화면을 캡처하고, 이미지 위에 설명을 붙이거나 필요한 부분만 잘라 바로 공유할 수 있는 데스크톱 앱입니다. Windows 배포본과 macOS Intel·Apple Silicon 및 Linux x64 미리보기를 제공합니다.

![SnipIt v2.7.1 편집기에서 이미지 자르기와 캡처 기록을 보는 화면](docs/assets/snipit-editor.png)

## 다운로드

[최신 SnipIt 릴리즈](https://github.com/insun2721/snipit/releases/latest)

| 운영체제 | 배포본 | 실행 방법 |
| --- | --- | --- |
| Windows x64 | [포터블 실행 파일](https://github.com/insun2721/snipit/releases/latest/download/SnipIt-Avalonia.exe) | 내려받은 실행 파일을 바로 실행합니다. .NET 설치가 필요하지 않습니다. |
| macOS Intel | [앱 번들 미리보기](https://github.com/insun2721/snipit/releases/latest/download/SnipIt-macos-x64.tar.gz) | 압축을 풀고 `SnipIt.app`을 실행합니다. 화면 기록 권한이 필요하며, 미리보기는 서명되지 않았습니다. |
| macOS Apple Silicon | [앱 번들 미리보기](https://github.com/insun2721/snipit/releases/latest/download/SnipIt-Avalonia-macos-arm64.tar.gz) | 압축을 풀고 `SnipIt.app`을 실행합니다. 화면 기록 권한이 필요하며, 미리보기는 서명되지 않았습니다. |
| Linux x64 | [포터블 미리보기](https://github.com/insun2721/snipit/releases/latest/download/SnipIt-Avalonia-linux-x64.tar.gz) | 압축을 풀고 SnipIt 실행 파일을 실행합니다. 캡처에는 데스크톱의 XDG Screenshot 포털이 필요합니다. |

Linux 미리보기는 WSL에서 모의 캡처를 확인했습니다. 일반 Linux 데스크톱과 macOS 실기기에서는 추가 검증이 필요합니다. [다운로드 체크섬](https://github.com/insun2721/snipit/releases/latest/download/SHA256SUMS.txt)

### macOS에서 처음 열기

이 릴리즈의 Mac 미리보기는 Apple 공증을 받지 않았습니다. 공식 GitHub 릴리즈에서 내려받았고, macOS가 악성 소프트웨어 여부를 확인할 수 없다고 안내할 때는 아래 단계로 SnipIt만 허용할 수 있습니다.

1. 압축을 풀고 Finder에서 `SnipIt.app`을 한 번 열어 봅니다. 경고가 나오면 닫습니다.
2. **시스템 설정 → 개인정보 보호 및 보안**으로 이동해 **보안** 아래의 **그래도 열기 (Open Anyway)**를 누릅니다.
3. 확인 창에서 **열기**를 누릅니다. macOS가 SnipIt을 예외로 저장하므로 같은 앱은 다음부터 Finder에서 바로 열 수 있습니다.

macOS가 앱이 컴퓨터를 손상시킨다고 경고하면 실행하지 마세요. [Apple의 앱 열기 및 보안 경고 안내](https://support.apple.com/en-us/102445)

## 캡처하고 편집하기

- **화면 캡처** — Windows에서 영역, 전체 화면, 활성 창, 스크롤을 캡처하거나 GIF를 녹화할 수 있습니다. 스크롤 캡처는 영역을 지정하고 직접 또는 자동으로 스크롤한 뒤 **완료**를 누르면 긴 이미지 한 장으로 합칩니다.
- **영역 선택** — 선택하는 동안 크기(W × H)를 보여 주고, 마우스 아래 창을 강조해 클릭 한 번으로 그 창을 캡처합니다. 돋보기에 좌표와 색 코드를 표시하며 C 키로 색 코드를 복사합니다. 방향키로 1px, Shift+방향키로 10px씩 움직이고 Space로 선택을 시작·확정하며 Enter로 확정합니다. 설정 「조정 후 확정」을 켜면 영역을 다듬은 뒤 Enter나 더블클릭으로 캡처합니다.
- **지연 캡처** — 캡처 버튼을 우클릭하거나 길게 눌러 3·5·10초 뒤 캡처를 고릅니다(트레이 메뉴에도 있음). 메뉴나 툴팁을 열어 둔 채 찍을 때 씁니다. 카운트다운 창의 [취소]로 멈춥니다.
- **이미지 편집** — 캔버스 위 도구 막대에서 자르기·화살표·사각형·타원·선·펜·텍스트·번호 마커·형광펜·모자이크·블러를 고릅니다. 고른 도구의 색·두께는 바로 아래 옵션 막대에서 바꾸며 도구별로 기억합니다. 선택 도구(V)로 그린 주석을 클릭해 옮기거나 Delete로 지우고, 선택한 채 색·두께를 바꿀 수 있습니다. 번호 마커(N)는 클릭할 때마다 1, 2, 3… 순서로 붙습니다. 실행 취소와 다시 실행, 100%·창에 맞춤·확대/축소를 지원합니다.
- **캡처 직후 카드** — 캡처하면 바로 복사하고 화면 오른쪽 아래에 작은 카드를 띄웁니다. 카드에서 편집·저장·화면에 고정을 고르거나, 썸네일을 끌어 메신저·메일·탐색기 폴더에 이미지 파일로 놓을 수 있습니다. 마우스를 올리지 않으면 6초 뒤 사라집니다. 설정 「캡처 후」에서 카드·편집기 열기·복사만 중 고를 수 있습니다.
- **화면에 고정(핀)** — 캡처를 항상 위에 떠 있는 창으로 띄워 참고용으로 둡니다. 끌어서 옮기고, 휠로 확대·축소하며, 우클릭 메뉴에서 투명도를 바꿉니다. 더블클릭이나 Esc로 닫습니다.
- **저장과 클립보드** — 저장(Ctrl+S)은 저장 폴더에 바로 저장합니다. 파일 이름은 설정의 형식(기본 `SnipIt_{yyyy-MM-dd_HHmmss}`)을 따르고, 이름이 겹치면 `_2`, `_3`을 붙입니다. 저장 폴더가 없으면 만듭니다. 다른 이름으로 저장은 Ctrl+Shift+S입니다. PNG·JPEG·BMP·GIF를 지원합니다. 편집하면 잠시 뒤 결과를 클립보드에 자동으로 다시 복사하고 상단에 「클립보드 최신」을 표시합니다(설정에서 끌 수 있음). 클립보드 이미지를 붙여넣거나 이미지 파일을 창에 끌어 놓아 편집할 수 있습니다.
- **캡처 기록** — 편집기 아래 최근 캡처 줄에서 이전 캡처를 열고, Ctrl(macOS는 ⌘)·Shift 클릭으로 여러 개를 골라 삭제할 수 있습니다. F 키로 접고 펼칩니다. Windows의 기록은 기본적으로 `%LOCALAPPDATA%\SnipIt.Avalonia\History`에 PNG로 저장됩니다.
- **텍스트 인식(OCR)** — Windows에서는 설치된 Windows OCR 언어를 사용합니다. macOS와 Linux에서 OCR을 쓰려면 Tesseract가 필요합니다.
- **트레이** — Windows에서는 창을 닫아도 트레이에서 캡처 단축키를 사용할 수 있으며, 설정에서 로그인 시 실행과 트레이에서 시작을 조절할 수 있습니다.
- **설정** — 섹션(일반·캡처·편집·단축키·저장·기록·업데이트·정보)과 검색으로 찾고, 바꾸는 즉시 저장됩니다. 단축키는 입력칸을 누른 뒤 키를 눌러 지정하며, 다른 기능과 겹치거나 시스템 입력을 가로챌 수 있는 조합은 알려 줍니다. 편집기에서 `?`를 누르면 전체 단축키 목록을 봅니다.
- **테마와 창 상태** — 설정에서 시스템 설정 따름·라이트·다크 테마를 고를 수 있습니다. 편집기 창의 위치·크기·최대화 여부와 마지막으로 쓴 도구를 기억합니다.
- **오류 기록** — 알림에는 짧은 문장만 보여 주고, 원래 오류 내용은 데이터 폴더의 `logs\errors.log`(최대 약 2MB)에 남깁니다. 로그에는 저장 폴더 같은 파일 경로가 들어가므로 공유할 때 확인하세요. 로그는 외부로 전송되지 않습니다.

<details>
  <summary>기존 Windows 편집기 화면</summary>

  ![이전 Windows 편집기의 캡처 도구와 기록 화면](docs/assets/snipit-editor-classic.png)

</details>

### Windows 기본 캡처 단축키

| 동작 | 단축키 |
| --- | --- |
| 영역 선택 | Ctrl + Shift + C |
| 전체 화면 | Print Screen |
| 활성 창 | Alt + Print Screen |
| GIF 녹화 | Ctrl + Shift + G |
| 마지막 사일런트 캡처 열기 | Ctrl + Shift + E |

설정의 단축키 섹션에서 Windows 전역 캡처 단축키를 변경할 수 있습니다. 문자·숫자 키에는 Ctrl·Alt·Win 중 하나가 필요하고, 수식 키 없이 쓸 수 있는 키는 Print Screen과 F13~F24입니다. 스크롤 캡처는 캡처 메뉴와 트레이에서 시작할 수 있고, 전용 단축키도 설정할 수 있습니다. Linux 전역 단축키는 데스크톱의 Global Shortcuts 포털 지원에 따라 사용할 수 있습니다.

## Windows 업데이트

Windows 포터블 배포본은 이 저장소의 새 정식 릴리즈를 자동으로 확인합니다. 자동 확인은 기본으로 켜져 있고, **설정 → 업데이트 자동 다운로드**를 켜면 다운로드와 SHA-256 검증까지 백그라운드에서 진행합니다. 설치할 때는 편집기의 **더 보기 → 업데이트 확인**에서 **설치 및 재시작**을 선택하세요. macOS와 Linux 미리보기는 위 다운로드 링크에서 직접 교체합니다.

## 소스에서 실행

.NET 8 이상 SDK가 필요합니다.

```sh
dotnet run --project src.Avalonia/SnipIt.Avalonia.csproj
```

버그와 기능 제안은 [Issues](https://github.com/insun2721/snipit/issues)에 남길 수 있습니다.

## 라이선스

[MIT 라이선스](LICENSE). [svrforum/snipit](https://github.com/svrforum/snipit)에서 포크했습니다.
