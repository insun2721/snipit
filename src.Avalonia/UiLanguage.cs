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
        ["Drag to select · Esc opens editor"] = "드래그해 영역 선택 · Esc는 편집창 열기",
        ["Drag to select · Esc cancels"] = "드래그해 영역 선택 · Esc는 취소",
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
        ["SnipIt settings"] = "SnipIt 설정", ["Copy captures without opening the editor"] = "편집창을 열지 않고 캡처 복사",
        ["Save from the silent notification directly to the folder"] = "사일런트 알림에서 저장 시 지정 폴더에 바로 저장",
        ["Keep capture history"] = "캡처 기록 저장", ["Include the pointer (Windows)"] = "포인터 포함 (Windows)",
        ["Copy every new capture"] = "새 캡처를 클립보드에 복사", ["Play a capture sound (Windows)"] = "캡처 소리 재생 (Windows)",
        ["Start in tray"] = "트레이에서 시작", ["Run at Windows sign-in"] = "Windows 로그인 시 실행",
        ["Fit new images to the window"] = "새 이미지를 창에 맞추기",
        ["Check for Avalonia updates (Windows)"] = "Avalonia 업데이트 확인 (Windows)",
        ["Download updates automatically (Windows)"] = "업데이트 자동 다운로드 (Windows)",
        ["Save folder"] = "저장 폴더", ["Default output format"] = "기본 저장 형식", ["Browse…"] = "찾아보기…",
        ["Selection shade (%) · Windows"] = "영역 선택 화면 어둡기 (%) · Windows",
        ["Magnifier position · Windows"] = "돋보기 위치 · Windows",
        ["GIF frames per second · Windows"] = "GIF 초당 프레임 · Windows",
        ["GIF time limit (seconds) · Windows"] = "GIF 최대 녹화 시간 (초) · Windows",
        ["Combine duplicate GIF frames"] = "동일한 GIF 프레임 합치기",
        ["Global capture shortcuts"] = "전역 캡처 단축키",
        ["Editor shortcuts · use a letter or leave blank"] = "편집 단축키 · 영문 한 글자 또는 비워 두기",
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
        ["F is reserved for showing or hiding recent captures."] = "F 키는 최근 캡처 접기·펴기에 사용됩니다."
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
