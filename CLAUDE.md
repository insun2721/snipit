# CLAUDE.md

## 빌드와 검증

```sh
dotnet build SnipIt.sln -c Release
dotnet run --project tests/SnipIt.Regression -c Release
python scripts/build-snipit.py win-x64
```

- `src.Avalonia/`에는 Windows, macOS, Linux에서 사용하는 SnipIt 앱 소스와 리소스가 있습니다.
- `scripts/build-snipit.py`는 소스와 리소스를 기준으로 세 자리 빌드 버전을 관리합니다. 대상은 `win-x64`, `linux-x64`, `osx-x64`, `osx-arm64`입니다.
- `scripts/package-macos.py`는 게시 디렉터리를 `SnipIt.app` 아카이브로 포장합니다.
- 회귀 검사와 격리 프로필 사용 방법은 [테스트 안내](tests/README.md)에 있습니다.

## 릴리즈

정식 패키지는 `vX.Y.Z` 태그와 프로젝트 버전이 일치하는 깨끗한 체크아웃에서 `--release`를 사용해 빌드합니다. 태그 빌드의 `SnipIt-packages` 아티팩트에는 네 가지 배포 파일과 `SHA256SUMS.txt`가 들어갑니다. 자동 업데이트가 사용하므로 배포 파일명은 [README](README.md)의 다운로드 목록대로 유지합니다.

릴리즈 제목은 `SnipIt vX.Y.Z`로 작성하고, 실제 변경 내역과 검증 범위를 설명합니다. 릴리즈 노트에는 `🤖 Generated with Claude Code` 문구를 넣지 않습니다.
