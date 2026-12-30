using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;

namespace SnipIt.Desktop;

internal static class UiLanguage
{
    internal static bool Korean { get; set; }

    private static readonly Dictionary<string, string> Translations = new(StringComparer.Ordinal)
    {
        ["Capture"] = "캡처", ["Open image"] = "이미지 열기", ["Copy"] = "복사", ["Save"] = "저장",
        ["Edit"] = "편집", ["Crop"] = "자르기", ["Rectangle"] = "사각형", ["Arrow"] = "화살표",
        ["Freehand"] = "자유 그리기", ["Line"] = "직선", ["Ellipse"] = "타원", ["Text"] = "텍스트",
        ["Highlighter"] = "형광펜", ["Mosaic"] = "모자이크", ["Blur"] = "블러",
        ["Undo"] = "실행 취소", ["Redo"] = "다시 실행", ["Color"] = "색상", ["Width (px)"] = "굵기 (px)",
        ["Apply crop"] = "자르기 적용", ["Done"] = "완료", ["Cancel"] = "취소", ["Apply"] = "적용",
        ["Capture your screen"] = "화면을 캡처하세요",
        ["Open an image to edit, or use the shortcut."] = "이미지를 열거나 캡처 단축키를 사용하세요.",
        ["Capture modes"] = "캡처 방식", ["Select area"] = "영역 선택", ["Full screen"] = "전체 화면",
        ["Active window"] = "활성 창", ["Record GIF"] = "GIF 녹화", ["More actions"] = "더 보기",
        ["More"] = "더 보기", ["Pointer"] = "포인터",
        ["Pick a capture mode, or open an image to edit."] = "캡처 방식을 선택하거나 편집할 이미지를 여세요.",
        ["Pin image"] = "이미지 고정", ["Pinned image"] = "고정 이미지", ["Capture and pin"] = "캡처 후 고정",
        ["Pin clipboard image"] = "클립보드 이미지 고정",
        ["Close pinned image"] = "고정 이미지 닫기", ["Close all pinned images"] = "고정 이미지 모두 닫기",
        ["Pin new captures above other windows"] = "새 캡처를 다른 창 위에 고정",
        ["Save as…"] = "다른 이름으로 저장…",
        ["After capture"] = "캡처 후", ["Quick card"] = "퀵 카드",
        ["Capture ready"] = "캡처 완료", ["Save to the capture folder"] = "지정한 폴더에 저장",
        ["Could not copy the capture."] = "캡처를 클립보드에 복사하지 못했습니다.",
        ["Open in editor"] = "편집기로 열기", ["Image opacity"] = "이미지 불투명도",
        ["Opacity"] = "불투명도", ["Drag to move"] = "드래그해서 이동",
        ["Drag corner to resize"] = "모퉁이를 드래그해서 크기 조절",
        ["Scroll over the image or use Up and Down to adjust opacity"] = "이미지 위에서 휠을 돌리거나 위·아래 방향키로 불투명도를 조절하세요.",
        ["Copy text (OCR)"] = "텍스트 복사 (OCR)", ["No text recognized."] = "인식한 텍스트가 없습니다.",
        ["Finish the current SnipIt action first."] = "현재 SnipIt 작업을 먼저 마쳐 주세요.",
        ["Open SnipIt"] = "SnipIt 열기", ["Paste image"] = "클립보드 이미지 붙여넣기",
        ["Open last silent capture"] = "최근 사일런트 캡처 열기", ["Silent capture"] = "사일런트 캡처",
        ["Settings"] = "설정", ["Exit SnipIt"] = "SnipIt 종료", ["Capture history"] = "캡처 기록",
        ["Recognize text (OCR)"] = "텍스트 인식 (OCR)", ["Fit image to window"] = "창에 맞추기",
        ["Actual size (100%)"] = "실제 크기 (100%)", ["Check for updates"] = "업데이트 확인",
        ["Check now"] = "지금 확인",
        ["Drag an edge or corner to crop. Drag the image to move it."] = "가장자리·모서리를 드래그해 자르세요. 이미지를 드래그하면 이동합니다.",
        ["Drag diagonally to draw a rectangle. Hold Shift for a square."] = "드래그해 사각형 그리기 · Shift는 정사각형",
        ["Drag from the tail to the arrow tip."] = "화살표의 시작점에서 끝점까지 드래그하세요.",
        ["Drag on the image to draw."] = "이미지 위를 드래그해 그리세요.",
        ["Drag between two points."] = "두 점 사이를 드래그하세요.",
        ["Drag to draw an ellipse. Hold Shift for a circle."] = "드래그해 타원 그리기 · Shift는 원",
        ["Square"] = "정사각형", ["Circle"] = "원", ["Keep the sides equal (Shift)"] = "가로세로 길이를 같게 (Shift)",
        ["Draw a square or circle"] = "정사각형·원 그리기",
        ["Click the image to type. Enter applies, Esc cancels."] = "이미지를 클릭해 입력하세요. Enter로 적용, Esc로 취소.",
        ["Drag to highlight. Hold Shift for a horizontal stroke."] = "드래그해 강조하세요. Shift를 누르면 수평으로 그립니다.",
        ["Drag a rectangle to pixelate it."] = "모자이크를 적용할 부분을 드래그하세요.",
        ["Drag a rectangle to blur it."] = "흐리게 할 부분을 드래그하세요.",
        ["Drag to select · Space picks a window, or moves the area while dragging · Esc cancels"] = "드래그해 영역 선택 · 스페이스바는 창 선택, 드래그 중에는 영역 이동 · Esc는 취소",
        ["Point at a window and click to capture it · Space goes back to the area · Esc cancels"] = "캡처할 창에 마우스를 올리고 클릭 · 스페이스바는 영역 선택으로 · Esc는 취소",
        ["Move the area while dragging"] = "드래그 중 영역 이동", ["Hold Space"] = "스페이스바 누르기",
        ["Pick a window instead of an area"] = "영역 대신 창 선택", ["Space"] = "스페이스바",
        ["Point at a window and click to capture it · Esc cancels"] = "캡처할 창에 마우스를 올리고 클릭 · Esc는 취소",
        ["Click the page to capture while it scrolls · Esc cancels"] = "스크롤하며 캡처할 페이지를 클릭 · Esc는 취소",
        ["Could not bring the selected window to the front."] = "선택한 창을 앞으로 가져오지 못했습니다.",
        ["GIF recording area"] = "GIF 녹화 영역", ["Start recording"] = "녹화 시작",
        ["Recording {0} / {1}"] = "녹화 중 {0} / {1}", ["Up to {0} · {1} fps"] = "최대 {0} · {1}fps",
        ["Recording {0} / about {1}"] = "녹화 중 {0} / 약 {1}", ["Up to about {0} · {1} fps"] = "최대 약 {0} · {1}fps",
        ["If the whole area keeps changing, the free disk space runs out in about {0}. With less movement it records longer, up to {1}."] =
            "영역 전체가 계속 바뀌면 약 {0} 뒤에 디스크 여유 공간이 부족해집니다. 움직임이 적으면 최대 {1}까지 더 길게 녹화됩니다.",
        ["The recording is too large to open as a GIF. Record a smaller area or a shorter time."] =
            "녹화가 너무 커서 GIF로 열 수 없습니다. 더 작은 영역이나 더 짧은 시간으로 녹화하세요.",
        ["Change the time limit and frame rate in Settings."] = "최대 녹화 시간과 초당 프레임은 설정에서 바꿀 수 있습니다.",
        ["The recording stopped early because the disk is almost full."] = "디스크 여유 공간이 부족해 녹화를 일찍 멈췄습니다.",
        ["GIF preview"] = "GIF 미리보기",
        ["Choose a .gif filename to keep the animation."] = "애니메이션을 유지하려면 확장자가 .gif인 파일 이름을 선택하세요.",
        ["Move the window or resize its edges to set the recording area."] = "창을 옮기거나 가장자리를 드래그해 녹화 영역을 지정하세요.",
        ["Could not show the recording frame."] = "녹화 영역 테두리를 표시하지 못했습니다.",
        ["Copied to clipboard."] = "클립보드에 복사했습니다.",
        ["Capture copied to clipboard."] = "캡처를 클립보드에 복사했습니다.",
        ["Capture copied to clipboard"] = "캡처를 클립보드에 복사했습니다",
        ["No image on the clipboard."] = "클립보드에 이미지가 없습니다.",
        ["Allow SnipIt under System Settings → Privacy & Security → Screen & System Audio Recording, then quit and reopen SnipIt."] =
            "시스템 설정 → 개인정보 보호 및 보안 → 화면 및 시스템 오디오 녹음에서 SnipIt을 허용한 뒤, SnipIt을 종료하고 다시 열어 주세요.",
        ["Capture cancelled."] = "캡처를 취소했습니다.", ["Crop applied."] = "자르기를 적용했습니다.",
        ["Edit undone."] = "편집을 실행 취소했습니다.", ["Edit reapplied."] = "편집을 다시 적용했습니다.",
        ["Enter text"] = "텍스트 입력",
        ["System font"] = "시스템 글꼴", ["Font"] = "글꼴", ["Bold"] = "굵게", ["Italic"] = "기울임", ["Size (px)"] = "크기 (px)",
        ["Recognized text"] = "인식한 텍스트", ["Copy text"] = "텍스트 복사", ["Copied"] = "복사 완료",
        ["Open"] = "열기", ["Delete"] = "삭제", ["Delete selected"] = "선택 항목 삭제", ["Delete all"] = "전체 삭제",
        ["Hide capture history"] = "캡처 기록 접기",
        ["Open history folder"] = "캡처 기록 폴더 열기",
        ["Could not open the history folder."] = "캡처 기록 폴더를 열 수 없습니다.",
        ["Select capture"] = "캡처 선택", ["Delete this capture"] = "이 캡처 삭제",
        ["Select all"] = "전체 선택", ["Deselect all"] = "전체 해제",
        ["Scrolling capture"] = "스크롤 캡처", ["Finish"] = "완료",
        ["Scrolling and capturing · Esc keeps what is captured"] = "스크롤하며 캡처 중 · Esc를 누르면 여기까지 저장",
        ["{0} × {1} px · Esc keeps what is captured"] = "{0} × {1} px · Esc를 누르면 여기까지 저장",
        ["Release the shortcut keys to start scrolling"] = "단축키에서 손을 떼면 스크롤을 시작합니다",
        ["Point at a page or list in another window that scrolls, then start the scrolling capture again."] =
            "다른 창의 스크롤되는 페이지나 목록 위에 포인터를 올린 뒤 스크롤 캡처를 다시 시작하세요.",
        ["The content under the pointer did not scroll. Point at a page or list that scrolls and try again."] =
            "포인터 아래 내용이 스크롤되지 않았습니다. 스크롤되는 페이지나 목록 위에서 다시 시도하세요.",
        ["The window under the pointer changed before anything was captured."] =
            "캡처를 시작하기 전에 포인터 아래 창이 바뀌었습니다.",
        ["The content under the pointer changed too much while it scrolled to be joined."] =
            "스크롤되는 동안 내용이 너무 많이 바뀌어 이어 붙이지 못했습니다.",
        ["Currently open"] = "현재 열려 있음", ["Delete from history"] = "기록에서 삭제",
        ["Zoom out"] = "축소", ["Zoom in"] = "확대", ["Current zoom"] = "현재 배율", ["Fit"] = "맞춤",
        ["Confirm delete all"] = "전체 삭제 확인", ["No saved captures."] = "저장된 캡처가 없습니다.",
        ["General"] = "일반", ["Updates"] = "업데이트", ["About"] = "앱 정보", ["Version"] = "버전",
        ["Search settings"] = "설정 검색", ["Settings sections"] = "설정 항목", ["No matching settings."] = "검색 결과가 없습니다.",
        ["On"] = "켬", ["Off"] = "끔",
        ["SnipIt settings"] = "SnipIt 설정", ["Copy captures without opening the editor"] = "편집창을 열지 않고 캡처 복사",
        ["Save from the silent notification directly to the folder"] = "사일런트 알림에서 저장 시 지정 폴더에 바로 저장",
        ["Keep capture history"] = "캡처 기록 저장", ["Include the pointer (Windows)"] = "포인터 포함 (Windows)",
        ["Maximum history entries"] = "캡처 기록 최대 개수",
        ["0 keeps all captures. Applying a limit deletes the oldest captures above it."] = "0은 제한 없음입니다. 한도를 적용하면 초과한 기록은 오래된 것부터 삭제됩니다.",
        ["Copy every new capture"] = "새 캡처를 클립보드에 복사", ["Play a capture sound (Windows)"] = "캡처 소리 재생 (Windows)",
        ["Start in tray"] = "트레이에서 시작", ["Run at Windows sign-in"] = "Windows 로그인 시 실행",
        ["Fit new images to the window"] = "새 이미지를 창에 맞추기",
        ["Check for SnipIt updates"] = "SnipIt 업데이트 확인",
        ["Download updates automatically"] = "업데이트 자동 다운로드",
        ["Checking for SnipIt updates…"] = "SnipIt 업데이트 확인 중…",
        ["SnipIt is up to date."] = "현재 최신 버전입니다.",
        ["Update available"] = "새 버전 있음", ["Update downloaded"] = "업데이트 다운로드 완료",
        ["SnipIt update"] = "SnipIt 업데이트",
        ["Download and verify"] = "다운로드 및 검증",
        ["Download and checksum verified."] = "다운로드와 체크섬 검증을 완료했습니다.",
        ["Verified download:"] = "검증된 다운로드 파일:",
        ["Install and restart"] = "설치 및 재시작",
        ["Preparing the update…"] = "업데이트 설치 준비 중…",
        ["Save any edits you want to keep before restarting SnipIt."] = "편집한 내용을 보관하려면 SnipIt을 재시작하기 전에 저장하세요.",
        ["Save folder"] = "저장 폴더", ["Default output format"] = "기본 저장 형식", ["Browse…"] = "찾아보기…",
        ["Selection shade (%) · Windows"] = "영역 선택 화면 어둡기 (%) · Windows",
        ["Magnifier position · Windows"] = "돋보기 위치 · Windows",
        ["GIF frames per second · Windows"] = "GIF 초당 프레임 · Windows",
        ["GIF time limit (seconds) · Windows"] = "GIF 최대 녹화 시간 (초) · Windows",
        ["Combine duplicate GIF frames"] = "동일한 GIF 프레임 합치기",
        ["Global capture shortcuts"] = "전역 캡처 단축키",
        ["Editor shortcuts · use a letter or leave blank"] = "편집 단축키 · 영문 한 글자 또는 비워 두기",
        ["Interface language"] = "앱 언어",
        ["Theme"] = "테마", ["System"] = "시스템 설정", ["Light"] = "밝은 테마", ["Dark"] = "어두운 테마",
        ["Default save folder"] = "기본 저장 폴더", ["Choose where to save captures"] = "캡처를 저장할 폴더 선택",
        ["Automatic"] = "자동", ["Top left"] = "왼쪽 위", ["Top"] = "위",
        ["Top right"] = "오른쪽 위", ["Right"] = "오른쪽",
        ["Bottom right"] = "오른쪽 아래", ["Bottom"] = "아래",
        ["Bottom left"] = "왼쪽 아래", ["Left"] = "왼쪽",
        ["Region"] = "영역 캡처", ["Desktop"] = "전체 화면", ["Window"] = "활성 창",
        ["Gif"] = "GIF 녹화", ["LastSilent"] = "최근 사일런트 캡처 열기", ["Scrolling"] = "스크롤 캡처",
        ["None"] = "선택", ["Pencil"] = "자유 그리기", ["Highlight"] = "형광펜",
        ["Open an image"] = "이미지 열기", ["Save screenshot"] = "스크린샷 저장",
        ["Recognizing text…"] = "텍스트 인식 중…", ["Clipboard unavailable."] = "클립보드를 사용할 수 없습니다.",
        ["Silent capture enabled."] = "사일런트 캡처를 켰습니다.",
        ["Silent capture disabled."] = "사일런트 캡처를 껐습니다.",
        ["Assign a different letter to each editor shortcut."] = "편집 단축키마다 서로 다른 글자를 지정하세요.",
        ["Use unique global shortcuts such as Ctrl+Shift+C or PrintScreen."] =
            "Ctrl+Shift+C, PrintScreen처럼 서로 다른 전역 단축키를 지정하세요.",
        // Shortcut hints, status messages and labels that used to stay in English.
        ["Keyboard shortcuts"] = "단축키 안내", ["SnipIt keyboard shortcuts"] = "SnipIt 단축키",
        ["Show or hide capture history"] = "캡처 기록 열기/접기",
        ["Close"] = "닫기", ["Stop"] = "정지", ["Save GIF"] = "GIF 저장", ["Recording"] = "녹화 중",
        ["No frames"] = "녹화된 프레임이 없습니다", ["{0} frames"] = "{0}프레임",
        ["Preparing GIF…"] = "GIF 준비 중…", ["Saved"] = "저장 완료", ["Save GIF recording"] = "GIF 녹화 저장",
        ["GIF image"] = "GIF 이미지", ["JPEG image"] = "JPEG 이미지", ["Bitmap image"] = "비트맵 이미지",
        ["Saved {0}"] = "{0} 저장 완료", ["Downloading {0}%"] = "다운로드 중 {0}%",
        ["Unavailable shortcuts: {0}. Another app may be using them."] = "사용할 수 없는 단축키: {0}. 다른 프로그램이 사용 중일 수 있습니다.",
        ["Ctrl+Shift+C is available in this window."] = "Ctrl+Shift+C는 이 창에서 사용할 수 있습니다.",
        ["Red"] = "빨강", ["Blue"] = "파랑", ["Green"] = "초록", ["Amber"] = "노랑", ["Black"] = "검정", ["White"] = "흰색",
        ["No active window is available to capture."] = "캡처할 활성 창이 없습니다.",
        ["Windows could not capture the desktop."] = "Windows에서 화면을 캡처하지 못했습니다.",
        ["OCR requires Tesseract on this system."] = "이 시스템에서 OCR을 사용하려면 Tesseract가 필요합니다.",
        ["Could not start OCR."] = "OCR을 시작하지 못했습니다.",
        ["Opacity {0}%"] = "불투명도 {0}%", ["Size {0}%"] = "크기 {0}%",
        ["Reset opacity (100%)"] = "불투명도 초기화 (100%)",
        ["Confirm delete all ({0})"] = "전체 삭제 확인 ({0}개)",
        ["Captured {0}"] = "{0} 캡처",
        ["Use unique global shortcuts with ⌘ or ⌥, such as ⌘⇧C."] = "⌘⇧C처럼 ⌘ 또는 ⌥를 포함한 서로 다른 전역 단축키를 지정하세요.",
        ["Could not listen for global shortcuts."] = "전역 단축키를 등록하지 못했습니다.",
        ["Open at login"] = "로그인 시 열기",
        ["Drag over the area to capture, or click a window · Esc cancels"] = "캡처할 영역을 드래그하거나 창을 클릭하세요 · Esc로 취소",
        ["Click the window to capture · Esc cancels"] = "캡처할 창을 클릭하세요 · Esc로 취소",
        ["Drag over the part of the window that scrolls · Esc cancels"] = "스크롤되는 부분을 드래그해 지정하세요 · Esc로 취소",
        ["No window is at that place to capture."] = "그 위치에 캡처할 창이 없습니다.",
        ["On Wayland the desktop may ask to confirm these shortcuts, and they can be changed in its keyboard settings."] =
            "Wayland에서는 데스크톱이 단축키 확인을 요청할 수 있으며, 데스크톱의 키보드 설정에서 바꿀 수 있습니다.",
        ["Global shortcuts are not available on this desktop. Use the tray or this window to capture."] =
            "이 데스크톱에서는 전역 단축키를 쓸 수 없습니다. 트레이나 이 창에서 캡처하세요.",
        ["Scroll the page yourself · Finish keeps what is captured"] = "페이지를 직접 스크롤하세요 · 완료를 누르면 여기까지 저장",
        ["The desktop did not share a screen."] = "데스크톱이 화면을 공유하지 않았습니다.",
        ["Recording the screen on Wayland needs GStreamer with its PipeWire plugin (gstreamer1.0-pipewire or pipewire-gstreamer)."] =
            "Wayland에서 화면을 녹화하려면 GStreamer PipeWire 플러그인(gstreamer1.0-pipewire 또는 pipewire-gstreamer)이 필요합니다.",
        ["No picture came from the shared screen. Recording on Wayland needs GStreamer with its PipeWire plugin (gstreamer1.0-pipewire or pipewire-gstreamer)."] =
            "공유된 화면에서 영상이 오지 않았습니다. Wayland에서 녹화하려면 GStreamer PipeWire 플러그인(gstreamer1.0-pipewire 또는 pipewire-gstreamer)이 필요합니다.",
        ["SnipIt needs a 24-bit colour X display to read the screen."] = "화면을 읽으려면 24비트 색상 X 디스플레이가 필요합니다.",
        ["Could not connect to the X server."] = "X 서버에 연결하지 못했습니다.",
        ["Scrolling and capturing · keep the pointer on the page · Esc keeps what is captured"] =
            "스크롤하며 캡처 중 · 포인터를 페이지 위에 두세요 · Esc를 누르면 여기까지 저장",
        ["Click the page or list to capture while it scrolls · Esc cancels"] = "스크롤하며 캡처할 페이지나 목록을 클릭하세요 · Esc로 취소",
        ["Allow SnipIt under System Settings → Privacy & Security → Accessibility so it can scroll other apps, then try again."] =
            "다른 앱을 스크롤할 수 있도록 시스템 설정 → 개인정보 보호 및 보안 → 손쉬운 사용에서 SnipIt을 허용한 뒤 다시 시도하세요.",
        ["Drag into another app"] = "다른 앱으로 끌어다 놓기",
        ["Could not start dragging the image."] = "이미지 끌어 놓기를 시작하지 못했습니다.",
        ["That capture file no longer exists."] = "그 캡처 파일이 더 이상 없습니다.",
        ["Editor"] = "편집기", ["Tools"] = "편집 도구", ["Select (leave the tool)"] = "선택 (도구 해제)",
        ["Leave the tool or cancel text"] = "도구 해제 또는 텍스트 취소", ["Zoom"] = "확대/축소",
        ["wheel"] = "휠", ["Drag"] = "드래그", ["Drag a corner"] = "모퉁이 드래그", ["Right-click"] = "우클릭",
        ["Move"] = "이동", ["Resize"] = "크기 조절", ["Image menu"] = "이미지 메뉴",
        ["Cancel the selection"] = "영역 선택 취소", ["Selection overlay"] = "영역 선택 화면",
        ["Not assigned"] = "지정 안 함", ["Change shortcuts in Settings."] = "단축키는 설정에서 바꿀 수 있습니다.",
        ["Capture and editing"] = "캡처와 편집", ["Startup and updates"] = "시작과 업데이트",
        ["Saving"] = "저장", ["Area selection"] = "영역 선택 화면", ["GIF recording"] = "GIF 녹화",
        ["Include the pointer"] = "포인터 포함", ["Play a capture sound"] = "캡처 소리 재생",
        ["Selection shade (%)"] = "영역 선택 화면 어둡기 (%)", ["Magnifier position"] = "돋보기 위치",
        ["Use the macOS area selection"] = "macOS 기본 선택 화면 사용",
        ["Turn it off to select with SnipIt's magnifier. The macOS selection leaves the pointer out."] = "끄면 돋보기가 있는 SnipIt 선택 화면을 씁니다. macOS 선택 화면에는 포인터가 포함되지 않습니다.",
        ["GIF frames per second"] = "GIF 초당 프레임", ["GIF time limit (seconds)"] = "GIF 최대 녹화 시간 (초)",
        ["Editor tool shortcuts"] = "편집 도구 단축키",
        ["Click a box and press the keys to use. Backspace clears it."] = "입력란을 클릭하고 사용할 키 조합을 누르세요. Backspace로 지웁니다.",
        ["One letter per tool. Leave blank for no shortcut."] = "도구마다 영문 한 글자를 지정합니다. 비워 두면 단축키를 쓰지 않습니다.",
        ["Select tool"] = "선택 도구"
    };

    internal static string Format(string text, params object[] values) => string.Format(Get(text), values);

    internal static string Get(string text) => Korean && Translations.TryGetValue(text, out var translation) ? translation : text;

    private static readonly Dictionary<string, string> English = Translations
        .GroupBy(pair => pair.Value, StringComparer.Ordinal)
        .ToDictionary(group => group.Key, group => group.First().Key, StringComparer.Ordinal);

    internal static void Apply(Control root)
    {
        ApplyControl(root);
        foreach (var control in root.GetLogicalDescendants().OfType<Control>())
            ApplyControl(control);
    }

    private static void ApplyControl(Control control)
    {
        switch (control)
        {
            case Window window:
                Update(window.Title, value => window.Title = value);
                break;
            case TextBlock text:
                Update(text.Text, value => text.Text = value);
                break;
            case TextBox input:
                Update(input.PlaceholderText, value => input.PlaceholderText = value);
                break;
            case MenuItem { Header: string header } menu:
                Update(header, value => menu.Header = value);
                break;
            case ContentControl { Content: string label } content:
                Update(label, value => content.Content = value);
                break;
        }
        Update(AutomationProperties.GetName(control), value => AutomationProperties.SetName(control, value));
        Update(AutomationProperties.GetHelpText(control), value => AutomationProperties.SetHelpText(control, value));
        Update(ToolTip.GetTip(control) as string, value => ToolTip.SetTip(control, value));
        if (control is Button { Flyout: MenuFlyout flyout })
            ApplyMenu(flyout.Items.OfType<MenuItem>());
        if (control.ContextMenu is { } context)
            ApplyMenu(context.Items.OfType<MenuItem>());
        if (control is Popup { Child: Control child })
            Apply(child);
    }

    private static void ApplyMenu(IEnumerable<MenuItem> items)
    {
        foreach (var item in items)
        {
            ApplyControl(item);
            ApplyMenu(item.Items.OfType<MenuItem>());
        }
    }

    private static void Update(string? label, Action<string> setter)
    {
        if (label is null)
            return;
        var lookup = Korean ? Translations : English;
        if (lookup.TryGetValue(label, out var translation))
            setter(translation);
        // "Label (detail)": a release tag or a shortcut follows the translatable part.
        else if (label.LastIndexOf(" (", StringComparison.Ordinal) is > 0 and var detail &&
                 lookup.TryGetValue(label[..detail], out var prefix))
            setter(prefix + label[detail..]);
    }
}
