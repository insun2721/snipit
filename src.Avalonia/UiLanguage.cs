using Avalonia.Automation;
using Avalonia.Controls;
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
        ["Open SnipIt"] = "SnipIt 열기", ["Paste image"] = "클립보드 이미지 붙여넣기",
        ["Open last silent capture"] = "최근 사일런트 캡처 열기", ["Silent capture"] = "사일런트 캡처",
        ["Settings"] = "설정", ["Exit SnipIt"] = "SnipIt 종료", ["Capture history"] = "캡처 기록",
        ["Recognize text (OCR)"] = "텍스트 인식 (OCR)", ["Fit image to window"] = "창에 맞추기",
        ["Actual size (100%)"] = "실제 크기 (100%)", ["Check for updates"] = "업데이트 확인",
        ["Drag an edge or corner, or draw a new area."] = "가장자리·모서리를 드래그하거나 새 영역을 지정하세요.",
        ["Drag diagonally to draw a rectangle."] = "대각선 방향으로 드래그해 사각형을 그리세요.",
        ["Drag from the tail to the arrow tip."] = "화살표의 시작점에서 끝점까지 드래그하세요.",
        ["Drag on the image to draw."] = "이미지 위를 드래그해 그리세요.",
        ["Drag between two points."] = "두 점 사이를 드래그하세요.",
        ["Drag to draw an ellipse."] = "드래그해 타원을 그리세요.",
        ["Click the image to type. Enter applies, Esc cancels."] = "이미지를 클릭해 입력하세요. Enter로 적용, Esc로 취소.",
        ["Drag to highlight. Hold Shift for a horizontal stroke."] = "드래그해 강조하세요. Shift를 누르면 수평으로 그립니다.",
        ["Drag a rectangle to pixelate it."] = "모자이크를 적용할 부분을 드래그하세요.",
        ["Drag a rectangle to blur it."] = "흐리게 할 부분을 드래그하세요.",
        ["Drag or click a window · Space selects · Arrows move · C copies color · Esc opens editor"] =
            "창을 클릭하거나 드래그 · Space로 선택 · 방향키로 이동 · C로 색 복사 · Esc는 편집창 열기",
        ["Drag or click a window · Space selects · Arrows move · C copies color · Esc cancels"] =
            "창을 클릭하거나 드래그 · Space로 선택 · 방향키로 이동 · C로 색 복사 · Esc는 취소",
        ["Drag a handle to adjust · Enter or double-click confirms · Esc opens editor"] =
            "핸들을 끌어 조정 · Enter 또는 더블클릭으로 확정 · Esc는 편집창 열기",
        ["Drag a handle to adjust · Enter or double-click confirms · Esc cancels"] =
            "핸들을 끌어 조정 · Enter 또는 더블클릭으로 확정 · Esc는 취소",
        ["Copied {0}"] = "{0} 복사됨", ["Could not copy the color."] = "색을 복사하지 못했습니다.",
        ["Delayed capture"] = "지연 캡처", ["Delayed capture: {0}"] = "지연 캡처: {0}",
        ["Capture in {0} seconds"] = "{0}초 후 캡처", ["{0} seconds"] = "{0}초",
        ["Capturing soon"] = "곧 캡처합니다", ["Press Cancel, or click this window and then Esc"] = "[취소]를 누르거나 창을 클릭한 뒤 Esc",
        ["Right-click or hold for a delayed capture"] = "오른쪽 클릭이나 길게 눌러 지연 캡처",
        ["Cancel: the countdown's button, or Esc after clicking it"] = "취소: 카운트다운의 [취소] 버튼, 또는 창을 클릭한 뒤 Esc",
        ["Copied to clipboard."] = "클립보드에 복사했습니다.",
        ["Capture copied to clipboard."] = "캡처를 클립보드에 복사했습니다.",
        ["Capture copied to clipboard"] = "캡처를 클립보드에 복사했습니다",
        ["No image on the clipboard."] = "클립보드에 이미지가 없습니다.",
        ["Allow SnipIt under System Settings → Privacy & Security → Screen & System Audio Recording, then quit and reopen SnipIt."] =
            "시스템 설정 → 개인정보 보호 및 보안 → 화면 및 시스템 오디오 녹음에서 SnipIt을 허용한 뒤, SnipIt을 종료하고 다시 열어 주세요.",
        ["Capture cancelled."] = "캡처를 취소했습니다.", ["Crop applied."] = "자르기를 적용했습니다.",
        ["Edit undone."] = "편집을 실행 취소했습니다.", ["Edit reapplied."] = "편집을 다시 적용했습니다.",
        ["Enter text"] = "텍스트 입력", ["Select"] = "선택", ["Step"] = "번호",
        ["Click the image to place a numbered marker."] = "이미지를 클릭해 번호 마커를 놓으세요.",
        ["Could not open this image."] = "이미지를 열 수 없습니다.",
        ["System font"] = "시스템 글꼴", ["Font"] = "글꼴", ["Bold"] = "굵게", ["Italic"] = "기울임", ["Size (px)"] = "크기 (px)",
        ["Recognized text"] = "인식한 텍스트", ["Copy text"] = "텍스트 복사", ["Copied"] = "복사 완료",
        ["Open"] = "열기", ["Delete"] = "삭제", ["Delete selected"] = "선택 항목 삭제", ["Delete all"] = "전체 삭제",
        ["Hide capture history"] = "캡처 기록 접기",
        ["Select capture"] = "캡처 선택", ["Delete this capture"] = "이 캡처 삭제",
        ["Select all"] = "전체 선택", ["Deselect all"] = "전체 해제",
        ["Scrolling capture"] = "스크롤 캡처", ["Auto scroll"] = "자동 스크롤",
        ["Pause"] = "일시 정지", ["Finish"] = "완료", ["Scroll down in the area"] = "선택 영역에서 아래로 스크롤",
        ["Scrolling stopped"] = "스크롤이 멈췄습니다", ["Scroll down more slowly"] = "조금 더 천천히 스크롤하세요",
        ["Image size limit reached"] = "이미지 크기 한도에 도달했습니다",
        ["Currently open"] = "현재 열려 있음", ["Delete from history"] = "기록에서 삭제",
        ["Zoom out"] = "축소", ["Zoom in"] = "확대", ["Current zoom"] = "현재 배율", ["Fit"] = "맞춤",
        ["Confirm delete all"] = "전체 삭제 확인", ["No saved captures."] = "저장된 캡처가 없습니다.",
        ["SnipIt settings"] = "SnipIt 설정",
        ["Keep capture history"] = "캡처 기록 저장", ["Include the pointer"] = "포인터 포함",
        ["Copy every new capture"] = "새 캡처를 클립보드에 복사", ["Play a capture sound"] = "캡처 소리 재생",
        ["Start in tray"] = "트레이에서 시작", ["Run at Windows sign-in"] = "Windows 로그인 시 실행",
        ["Fit new images to the window"] = "새 이미지를 창에 맞추기",
        ["Check for updates automatically"] = "업데이트 자동 확인",
        ["Download updates automatically"] = "업데이트 자동 다운로드",
        ["Save folder"] = "저장 폴더", ["Default output format"] = "기본 저장 형식", ["Browse…"] = "찾아보기…",
        ["Default save folder"] = "기본 저장 폴더", ["Choose where to save captures"] = "캡처를 저장할 폴더 선택",
        ["Selection shade (%)"] = "영역 선택 화면 어둡기 (%)",
        ["Adjust the area before confirming"] = "조정 후 확정",
        ["Press Enter or double-click to capture after adjusting the selection."] = "선택 영역을 조정한 뒤 Enter 또는 더블클릭으로 캡처합니다.",
        ["Magnifier position"] = "돋보기 위치",
        ["Automatic"] = "자동", ["Top left"] = "왼쪽 위", ["Top"] = "위", ["Top right"] = "오른쪽 위", ["Right"] = "오른쪽",
        ["Bottom right"] = "오른쪽 아래", ["Bottom"] = "아래", ["Bottom left"] = "왼쪽 아래", ["Left"] = "왼쪽",
        ["GIF frames per second"] = "GIF 초당 프레임",
        ["GIF time limit (seconds)"] = "GIF 최대 녹화 시간 (초)",
        ["Combine duplicate GIF frames"] = "동일한 GIF 프레임 합치기",
        ["Global capture shortcuts"] = "전역 캡처 단축키", ["Editor shortcuts"] = "편집 단축키",
        ["General"] = "일반", ["Shortcuts"] = "단축키", ["History"] = "기록", ["Updates"] = "업데이트", ["About"] = "정보",
        ["Search settings"] = "설정 검색", ["No settings match “{0}”."] = "“{0}”와 일치하는 설정이 없습니다.",
        ["On"] = "켜짐", ["Off"] = "꺼짐", ["none"] = "없음", ["Not set"] = "없음", ["Press a key…"] = "키를 누르세요…",
        ["Restart SnipIt to change the language."] = "언어를 바꾸려면 SnipIt을 다시 시작하세요.",
        ["The quick card follows this; copy only always copies."] = "퀵 카드는 이 설정을 따르고, 복사만 하기는 항상 복사합니다.",
        ["Copies the result a moment after you stop editing."] = "편집을 멈추고 잠시 뒤 결과를 복사합니다.",
        ["Captures are kept in the recent captures strip and the history folder."] = "캡처는 최근 캡처 목록과 기록 폴더에 보관됩니다.",
        ["Check now"] = "지금 확인", ["Looks for a newer SnipIt Avalonia release now."] = "지금 새 SnipIt Avalonia 버전이 있는지 확인합니다.",
        ["Shortcut list"] = "단축키 목록", ["Show list"] = "목록 보기",
        ["Press ? in the editor to see every shortcut at any time."] = "편집기에서 ?를 누르면 언제든 모든 단축키를 볼 수 있습니다.",
        ["Press the new shortcut. Esc cancels, Backspace clears."] = "새 단축키를 누르세요. Esc는 취소, Backspace는 지우기입니다.",
        ["Use a single letter from A to Z, without Ctrl, Alt or Shift."] = "Ctrl·Alt·Shift 없이 A–Z 영문 한 글자를 입력하세요.",
        ["Use a single letter from A to Z, without ⌘, ⌥, ⌃ or ⇧."] = "⌘·⌥·⌃·⇧ 없이 A–Z 영문 한 글자를 입력하세요.",
        ["That key cannot be used as a global shortcut. Use a letter, number, F key or PrintScreen."] =
            "이 키는 전역 단축키로 쓸 수 없습니다. 영문자, 숫자, F 키 또는 PrintScreen을 사용하세요.",
        ["Letters, numbers and F1–F12 need Ctrl, Alt or Win; Shift alone is not enough. Only PrintScreen and F13–F24 work without one."] =
            "영문자·숫자·F1–F12는 Ctrl, Alt, Win 중 하나가 필요합니다(Shift만으로는 안 됩니다). 수식 키 없이는 PrintScreen과 F13–F24만 쓸 수 있습니다.",
        ["Letters, numbers and F1–F12 need ⌘, ⌥ or ⌃; Shift alone is not enough. Only PrintScreen and F13–F24 work without one."] =
            "영문자·숫자·F1–F12는 ⌘, ⌥, ⌃ 중 하나가 필요합니다(Shift만으로는 안 됩니다). 수식 키 없이는 PrintScreen과 F13–F24만 쓸 수 있습니다.",
        ["{0} is used inside the editor (copy, paste, save, undo…). Choose another combination."] =
            "{0}은(는) 편집기 안에서 쓰는 키입니다(복사·붙여넣기·저장·실행 취소 등). 다른 조합을 고르세요.",
        ["This shortcut works without Ctrl, Alt or Win, so it can get in the way in other apps. Consider adding one."] =
            "이 단축키는 Ctrl, Alt, Win 없이 동작해 다른 앱 사용에 방해가 될 수 있습니다. 하나를 더하는 것을 권장합니다.",
        ["This shortcut takes over a key the editor uses (copy, paste, save, undo…). Consider choosing another one."] =
            "이 단축키는 편집기가 쓰는 키(복사·붙여넣기·저장·실행 취소 등)를 가로챕니다. 다른 키를 권장합니다.",
        ["Some editor shortcut keys from an earlier setting overlapped and were changed."] = "이전 설정에서 겹친 편집 단축키 일부를 바꿨습니다.",
        ["Show details"] = "자세히 보기",
        ["Enter the full path of a folder."] = "폴더의 전체 경로를 입력하세요.",
        ["This path contains characters that cannot be used in a folder name."] = "폴더 이름에 쓸 수 없는 문자가 경로에 있습니다.",
        ["The drive of this path does not exist."] = "이 경로의 드라이브가 없습니다.",
        ["This path is a file, not a folder."] = "이 경로는 폴더가 아니라 파일입니다.",
        ["This folder does not exist yet. It is created when a capture is saved."] = "아직 없는 폴더입니다. 캡처를 저장할 때 만듭니다.",
        ["{0} is already used by {1}. Choose another key."] = "{0} 키는 이미 {1}에 사용 중입니다. 다른 키를 고르세요.",
        ["Another app already uses this shortcut, so it does not work yet. Choose a different one."] =
            "다른 앱이 이미 이 단축키를 사용 중이라 아직 동작하지 않습니다. 다른 키를 고르세요.",
        ["Overlapping keys from an earlier setting were cleaned up: {0}"] = "이전 설정에서 겹치는 키를 정리했습니다: {0}",
        ["Could not save the settings. Your changes stay active until SnipIt closes."] =
            "설정을 저장하지 못했습니다. 변경 내용은 SnipIt을 닫을 때까지 적용됩니다.",
        ["Version"] = "버전", ["Open log folder"] = "로그 폴더 열기", ["Error log"] = "오류 기록",
        ["Details of errors are written here to help find problems."] = "문제를 찾는 데 쓰도록 오류 내용을 이곳에 기록합니다.",
        ["Privacy"] = "개인정보",
        ["Error records may include file paths such as your save folder. They stay on this computer and are never sent anywhere."] =
            "오류 기록에는 저장 폴더 같은 파일 경로가 들어갈 수 있으며, 이 컴퓨터에만 남고 외부로 전송되지 않습니다.",
        ["Keyboard shortcuts"] = "단축키 안내", ["Keyboard shortcuts (?)"] = "단축키 안내 (?)", ["Tools"] = "도구",
        ["Save and open"] = "저장과 열기", ["Deselect or cancel"] = "선택 해제·취소",
        ["Show or hide recent captures"] = "최근 캡처 접기·펴기", ["Select several captures"] = "캡처 여러 개 선택",
        ["Select all captures"] = "캡처 전체 선택", ["Show the shortcut list"] = "단축키 안내 열기",
        ["Esc or a click closes this list."] = "Esc 또는 클릭하면 닫힙니다.",
        ["Interface language (restart required)"] = "앱 언어 (재시작 필요)",
        ["Theme"] = "테마", ["System default"] = "시스템 설정 따름", ["Light"] = "라이트", ["Dark"] = "다크",
        ["Pen"] = "펜", ["Number"] = "번호", ["Untitled"] = "제목 없음",
        ["Area"] = "영역", ["Screen"] = "전체", ["Window"] = "창", ["Scroll"] = "스크롤", ["GIF"] = "GIF",
        ["Share"] = "공유", ["Save as…"] = "다른 이름으로 저장…", ["Open save folder"] = "저장 폴더 열기",
        ["Update"] = "업데이트", ["Update ready"] = "업데이트 준비됨", ["Update downloaded"] = "업데이트 다운로드됨",
        ["Update available"] = "업데이트 있음",
        ["Clipboard up to date"] = "클립보드 최신", ["Copying…"] = "복사 중…",
        ["Recent captures"] = "최근 캡처", ["Hide recent captures"] = "최근 캡처 접기", ["Show recent captures"] = "최근 캡처 펴기",
        ["Show in folder"] = "폴더에서 보기",
        ["{0}+click or Shift+click to select several"] = "{0} 또는 Shift를 누르고 클릭해 여러 개 선택",
        ["Delete {0} captures?"] = "캡처 {0}개를 삭제할까요?",
        ["Pick a capture mode, or open an image to edit."] = "캡처 방식을 고르거나 편집할 이미지를 여세요.",
        ["Paste with {0} · drop an image file to open"] = "{0}로 붙여넣기 · 이미지 파일을 끌어 놓아 열기",
        ["Drop an image to open"] = "이미지를 놓아 열기", ["Drop a PNG, JPG, BMP or GIF image."] = "PNG, JPG, BMP, GIF 이미지를 놓아 주세요.",
        ["The save folder does not exist yet."] = "저장 폴더가 아직 없습니다.",
        ["Could not open the save folder."] = "저장 폴더를 열 수 없습니다.",
        ["Custom color"] = "사용자 지정 색", ["HEX color"] = "HEX 색상",
        ["Enter a HEX color such as #RRGGBB."] = "#RRGGBB 형식의 HEX 색상을 입력하세요.",
        ["Red"] = "빨강", ["Blue"] = "파랑", ["Green"] = "초록", ["Amber"] = "노랑", ["Black"] = "검정", ["White"] = "흰색",
        ["Mosaic and blur have no color or width. Drag to move, Delete to remove."] = "모자이크·블러는 색과 굵기가 없습니다. 드래그해 이동, Delete로 삭제하세요.",
        ["Drag to move. Delete removes it, Esc deselects."] = "드래그해 이동하세요. Delete로 삭제, Esc로 선택 해제.",
        ["Update the clipboard after each edit"] = "편집할 때마다 클립보드 갱신",
        ["F is reserved for showing or hiding recent captures."] = "F 키는 최근 캡처 접기·펴기에 사용됩니다.",
        ["After capture"] = "캡처 후 동작", ["Show a quick card"] = "퀵 카드 표시", ["Open the editor"] = "편집기 열기",
        ["Copy only"] = "복사만 하기",
        ["File name pattern ({date format} parts)"] = "파일 이름 형식 ({날짜 형식} 사용 가능)",
        ["Example: {0}"] = "예: {0}",
        ["This pattern cannot be used in file names. The previous pattern stays in use."] =
            "이 형식은 파일 이름에 쓸 수 없습니다. 이전 형식을 계속 사용합니다.",
        ["Pin"] = "핀", ["Pin to screen"] = "화면에 고정", ["Close"] = "닫기", ["Opacity"] = "투명도",
        ["Open in editor"] = "편집기에서 열기", ["Pinned capture"] = "고정된 캡처",
        ["Wheel to zoom, drag to move, double-click to close"] = "휠로 확대·축소, 드래그로 이동, 더블클릭으로 닫기",
        ["Copied to clipboard"] = "클립보드에 복사됨", ["Captured"] = "캡처됨",
        ["Capture quick card"] = "캡처 퀵 카드", ["Drag the image into another app"] = "이미지를 다른 앱으로 끌어다 놓으세요",
        ["Could not start dragging the image."] = "이미지를 끌어 오지 못했습니다.",
        ["Saved: {0}"] = "저장됨: {0}", ["Open folder"] = "폴더 열기", ["Try again"] = "다시 시도",
        ["SnipIt has no permission to save in {0}."] = "{0}에 저장할 권한이 없습니다.",
        ["The save folder is not available: {0}"] = "저장 폴더를 사용할 수 없습니다: {0}",
        ["The disk is full. Free some space and try again."] = "디스크 공간이 부족합니다. 공간을 확보한 뒤 다시 시도하세요.",
        ["Could not save the file in {0}."] = "{0}에 파일을 저장하지 못했습니다.",
        ["Could not convert the image to the chosen format."] = "이미지를 선택한 형식으로 변환하지 못했습니다.",
        ["Could not save the image."] = "이미지를 저장하지 못했습니다.",
        ["The clipboard is not available right now."] = "지금은 클립보드를 사용할 수 없습니다.",
        ["SnipIt does not have permission to do that."] = "SnipIt에 필요한 권한이 없습니다.",
        ["A file operation failed. Check the file and its folder, then try again."] = "파일 작업에 실패했습니다. 파일과 폴더를 확인한 뒤 다시 시도하세요.",
        ["Could not reach the server. Check your connection and try again."] = "서버에 연결할 수 없습니다. 네트워크를 확인한 뒤 다시 시도하세요.",
        ["Something went wrong. Please try again."] = "문제가 발생했습니다. 다시 시도해 주세요.",
        ["Could not delete the capture file."] = "캡처 파일을 삭제하지 못했습니다.",
        ["Could not show the capture in its folder."] = "캡처가 있는 폴더를 열지 못했습니다.",
        ["That capture file no longer exists."] = "캡처 파일이 더 이상 없습니다.",
        ["SnipIt is busy. Try again in a moment."] = "SnipIt이 작업 중입니다. 잠시 후 다시 시도하세요.",
        ["File name pattern"] = "파일 이름 형식",
        ["Could not recognize text."] = "텍스트를 인식하지 못했습니다.",
        ["macOS screenshot capture failed."] = "macOS 화면 캡처에 실패했습니다.",
        ["Could not render the preview."] = "미리보기를 그리지 못했습니다.",
        ["Unexpected bitmap pixel format."] = "지원하지 않는 이미지 형식입니다.",
        ["The build version is unavailable."] = "빌드 버전을 확인할 수 없습니다.",
        ["The app executable was not found."] = "앱 실행 파일을 찾을 수 없습니다.",
        ["Capture window unavailable."] = "캡처 창을 사용할 수 없습니다.",
        ["The shortcut portal did not create a session."] = "단축키 포털이 세션을 만들지 못했습니다.",
        ["The desktop portal returned an unexpected request path."] = "데스크톱 포털이 예상하지 못한 응답을 보냈습니다.",
        ["The desktop portal could not complete the request."] = "데스크톱 포털이 요청을 처리하지 못했습니다.",
        ["Screen capture is available on Windows, macOS and Linux."] = "화면 캡처는 Windows, macOS, Linux에서 사용할 수 있습니다.",
        ["Could not add the capture to the history."] = "캡처를 기록에 추가하지 못했습니다.",
        ["Could not update the capture in the history."] = "기록의 캡처를 갱신하지 못했습니다.",
        ["Could not save the settings."] = "설정을 저장하지 못했습니다.",
        ["Could not change the Windows sign-in setting."] = "Windows 로그인 시 실행 설정을 바꾸지 못했습니다.",
        ["Could not read the capture history."] = "캡처 기록을 읽지 못했습니다.",
        ["Could not open the folder."] = "폴더를 열지 못했습니다.",
        ["Recognizing text…"] = "텍스트 인식 중…", ["No text recognized."] = "인식된 텍스트가 없습니다.",
        ["Checking for SnipIt Avalonia updates…"] = "SnipIt Avalonia 업데이트를 확인하는 중…",
        ["No newer Avalonia release is available."] = "새 Avalonia 버전이 없습니다.",
        ["Silent capture enabled."] = "사일런트 캡처를 켰습니다.", ["Silent capture disabled."] = "사일런트 캡처를 껐습니다.",
        ["Drop a PNG, JPG, BMP or GIF image."] = "PNG, JPG, BMP, GIF 이미지를 놓아 주세요.",
        ["Could not crop the image."] = "이미지를 자르지 못했습니다.",
        ["OCR requires Tesseract on this system."] = "이 시스템에서 텍스트 인식에는 Tesseract가 필요합니다.",
        ["Could not start OCR."] = "텍스트 인식을 시작하지 못했습니다.",
        ["No active window is available to capture."] = "캡처할 활성 창이 없습니다.",
        ["The selection is outside the captured desktop."] = "선택 영역이 캡처한 화면 밖에 있습니다.",
        ["Windows could not capture the desktop."] = "Windows가 화면을 캡처하지 못했습니다.",
        ["Could not extract the capture area."] = "캡처 영역을 잘라내지 못했습니다.",
        ["Could not read the desktop capture."] = "화면 캡처를 읽지 못했습니다.",
        ["Select a scrolling area at least 32 × 48 pixels."] = "스크롤 영역은 32 × 48 픽셀 이상이어야 합니다.",
        ["Could not read the edited image."] = "편집한 이미지를 읽지 못했습니다.",
        ["Could not read the scrolling capture."] = "스크롤 캡처를 읽지 못했습니다.",
        ["The screenshot portal did not provide a local image."] = "스크린샷 포털이 이미지를 제공하지 않았습니다.",
        ["Could not start macOS screenshot capture."] = "macOS 화면 캡처를 시작하지 못했습니다."
    };

    internal static string Get(string text) => Korean && Translations.TryGetValue(text, out var translation) ? translation : text;

    internal static void Apply(Control root)
    {
        if (!Korean)
            return;
        foreach (var control in root.GetLogicalDescendants().OfType<Control>())
        {
            switch (control)
            {
                case TextBlock { Text: { } value } text: text.Text = Get(value); break;
                case ContentControl { Content: string value } content: content.Content = Get(value); break;
                case MenuItem { Header: string value } menu: menu.Header = Get(value); break;
            }
            if (AutomationProperties.GetName(control) is { } name)
                AutomationProperties.SetName(control, Get(name));
            if (control is Button { Flyout: MenuFlyout flyout })
                foreach (var item in flyout.Items.OfType<MenuItem>())
                    if (item.Header is string header) item.Header = Get(header);
        }
    }
}
