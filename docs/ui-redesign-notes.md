# Avalonia판 UI 개편 변경 요약 (참고용)

- 브랜치: `feat/avalonia-ux-redesign` (기준 `3e0d38e`, 원본 main)
- 대상: `src.Avalonia/`만 — WPF(`src/`)·WinUI(`src.WinUI/`)·링크된 공유 파일 변경 없음
- 규모: `src.Avalonia` 79개 파일(+11,856 / −1,386), 테스트 포함 130개 파일
- 지원 OS: Windows·macOS 동작 기준 설계. 검증은 Windows에서만 수행(macOS 실기기 미확인)
- 성격: 병합 요청이 아닌 **참고용 브랜치** — 필요한 부분만 골라 반영하는 것을 전제로 정리함

## 1. 한눈에 보는 변경

| 영역 | 이전 | 이후 |
|---|---|---|
| 캡처 직후 | 편집기 바로 열림 | 화면 우하단 퀵 카드(편집·저장·핀·닫기, 썸네일 끌어 놓기) — 설정으로 편집기 열기·복사만 선택 가능 |
| 편집기 배치 | 왼쪽 도구 레일 188px + 오른쪽 기록 242px | 상단 바 + 캔버스 위 플로팅 도구 막대·옵션 막대 + 하단 최근 캡처 줄(F로 접기) |
| 주석 | 그린 뒤 수정 불가, 실행 취소만 | 선택 도구(V)로 이동·삭제·색/두께 변경, 번호 마커(N) |
| 실행 취소 | 마지막 주석 제거 방식 | 추가·삭제·교체·자르기 단위 기록(겹침 순서 복원) |
| 클립보드 | 캡처 시 1회 복사 | 편집 후 300ms 뒤 자동 갱신 + 「클립보드 최신」 표시 |
| 저장 | 항상 저장 대화상자, 이름 `SnipIt.png` 고정 | Ctrl+S 즉시 저장(파일명 템플릿, `_2` 중복 처리), Ctrl+Shift+S 다른 이름 |
| 기록 | 평면 PNG 덮어쓰기, 개수 무제한 | 원본+주석 sidecar 보관 → 다시 열면 주석 수정 가능, 보존 한도(기본 100) |
| 영역 선택 | 드래그만 | 창 자동 감지·클릭 캡처, W×H 표시, 돋보기 좌표·HEX, 방향키 1/10px, Space·Enter 확정, 조정 후 확정 옵션 |
| 설정 | 500×570 고정 단일 목록 + [적용] | 8개 섹션·검색·즉시 저장·행 단위 오류, 단축키 키 녹음·충돌 검사 |
| 테마 | 라이트 고정·색 하드코딩 | 라이트·다크·시스템, 토큰(DynamicResource) |
| 신규 | — | 핀(항상 위 창), 지연 캡처(3·5·10초), GIF 미리보기·앞뒤 자르기, 공유용 꾸미기·3D 틸트(Ctrl+B), `?` 단축키 안내, 토스트 알림, 오류 로그, 언어 변경 시 자동 재시작 |

## 2. 반영할 때 볼 파일

### 디자인 기반 (먼저 가져가면 나머지가 따라옴)
- `Theme.axaml` — Light/Dark `ThemeDictionaries` 토큰 24종(`{이름}Brush`/`{이름}Color`)
- `Icons.axaml` — 20×20 라인 아이콘 StreamGeometry 30여 종
- `ThemeStyles.axaml` — 공용 스타일(themed 창, 토스트, 카드, 설정 행 등)
- `AppTheme.cs` — 테마 병합·적용, 코드 생성 컨트롤용 리소스 바인딩 헬퍼 / `UiParts.cs`

### 편집기 화면
- `EditorWindow.axaml` — 전체 레이아웃(상단 바·캔버스·옵션 막대 슬롯·필름스트립·홈·드롭 오버레이)
- `EditorWindow.Toolbar.cs` / `.Options.cs` / `ToolOptionRules.cs` / `AnnotationPalette.cs` — 도구 막대·옵션 막대·도구별 색·두께 기억
- `Filmstrip.axaml(.cs)` / `FilmstripSelection.cs` / `HomeView.axaml(.cs)` / `EditorWindow.Recents.cs` — 최근 캡처 줄·첫 화면
- `EditorWindow.AutoCopy.cs` / `AutoCopyScheduler.cs` — 클립보드 자동 갱신
- `EditorWindow.State.cs` / `WindowPlacement.cs` — 창 위치·크기 기억

### 문서 모델·주석
- `EditorDocument.cs` — 편집 기록 일반화, `WriteableBitmap` 직접 렌더(열기·드래그 약 10배 빠름)
- `EditorSurface.cs` / `AnnotationGeometry.cs` / `Annotation.cs` — 선택·이동·히트 테스트·번호 마커

### 캡처 후 흐름
- `QuickCardWindow.cs` / `EditorWindow.AfterCapture.cs` / `AfterCaptureAction.cs` / `OverlayPlacement.cs`
- `PinWindow.cs` — 핀 / `DragExport.cs` — 끌어 놓기 / `FileNameTemplate.cs` — 즉시 저장
- `ToastHost.cs` / `NoticeWindow.cs` / `EditorWindow.Toasts.cs` / `ErrorText.cs` / `ErrorLog.cs`

### 설정·영역 선택·지연 캡처
- `SettingsWindow.cs` / `SettingsWindow.Rows.cs` / `SettingsRow.cs` / `ShortcutRecorder.cs` / `ShortcutCheatSheet.cs`
- `WindowsCaptureOverlay.cs` / `OverlaySelection.cs`(상태 기계) / `OverlayGeometry.cs`(순수 계산)
- `CountdownWindow.cs` / `EditorWindow.Capture.cs`

### 확장
- `CaptureHistory.cs` / `HistorySidecar.cs` — 기록 재편집(`.orig.png` + `.snip.json` v1), 보존 한도
- `GifRecordingWindow.cs` / `GifPreviewWindow.cs` / `GifClip.cs` / `GifFrameCache.cs`
- `Beautify*.cs` / `EditorWindow.Beautify.cs` — 공유용 꾸미기·3D 틸트
- 삭제: `CaptureHistoryPanel.axaml(.cs)`, `CaptureHistoryTile.axaml(.cs)` → 필름스트립으로 대체

## 3. 커밋 단위 (단계별로 골라 가져가기 쉬움)

| 커밋 | 내용 |
|---|---|
| `f5c0e1d` | 테마 토큰·아이콘·창 상태 기억·Avalonia 테스트 프로젝트 |
| `fcd9173` | 편집기 재배치(도구·옵션 막대·필름스트립·홈)·선택 도구·번호 마커·자동 클립보드 |
| `2f6b621` | 퀵 카드·핀·즉시 저장·토스트 |
| `ac4da23` | 설정 창 개편·단축키 녹음·`?` 안내·영역 선택 개선·지연 캡처 |
| `bb4ba30` | 기록 재편집·보존 한도·GIF 미리보기·공유용 꾸미기 |
| 6단계 | 언어 변경 시 [지금 다시 시작]으로 앱 자동 재시작(`AppRestart.cs`, `--restart-after <PID>`) |

## 4. 검증
- Avalonia 헤드리스 테스트 신설: `dotnet run --project tests/SnipIt.Avalonia.Tests -c Release` — 2,800여 건, 매 단계 3회 연속 통과
- 기존 `tests/SnipIt.WinUI.CoreTests`·`tests/SnipIt.Regression` 통과 유지, 빌드 경고 0
- CI: `.github/workflows/release.yml`에 Avalonia 빌드·테스트 단계 추가
- 단계마다 독립 코드 리뷰 + 테스트 검증 후 커밋

## 5. 확인하지 못한 것
- macOS 실기기 전체(퀵 카드 위치·끌어 놓기·핀 이동·⌘ 단축키·픽셀 형식)
- 다른 앱으로 실제 끌어 놓기, 다중 모니터·혼합 DPI 실기기
- 실제 화면 캡처·GIF 녹화·영역 선택 실동작(사용자 화면 노출 우려로 헤드리스·순수 함수 테스트로 대체)

## 6. 정책 결정 (검토 필요)
- 기존 사용자도 캡처 후 기본 동작을 퀵 카드로 이행(설정 `AfterCapture`로 변경 가능)
- 꾸미기 켜진 동안 자동 클립보드 갱신 중지(명시적 복사만 꾸민 결과)
- 지연 캡처 취소는 카운트다운 [취소] 버튼 — 전역 Esc 미등록(대상 앱 메뉴 방해)
- 전역 캡처 단축키 규칙 강화(문자·숫자는 Ctrl·Alt·Win 필수, 단독 키는 PrintScreen·F13~F24), 기존 저장 값은 유지+경고
- 없는 저장 폴더는 자동 생성, GIF 결과는 기록에 넣지 않음
- 버전 번호(`2.7.1`)는 올리지 않음
