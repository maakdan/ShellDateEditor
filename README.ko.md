[English](README.md)

# Shell Date Editor v1.0.0

Windows 10 탐색기에서 파일 및 폴더의 만든 날짜와 수정된 날짜를 변경하는 도구입니다.

## 설치 및 제거

Release ZIP을 풀고 일반 사용자 권한으로 `Install.cmd`를 실행하세요. 제거는 `Uninstall.cmd`를 실행하세요. .NET Framework의 C# 컴파일러로 로컬 빌드하고 자체 테스트를 실행합니다. Visual Studio나 GitHub Actions가 필요하지 않습니다.

## 기능

- 단일 및 다중 선택 지원.
- 연도 기본값은 마지막으로 적용한 연도이며 최초 실행 시 올해입니다.
- Enter, Tab, 방향키로 이동하고 일 입력란에서 Enter를 누르면 적용합니다.
- 날짜만 변경하면 각 항목의 원래 시각을 유지합니다.
- 폴더 자체만 변경하며 하위 항목은 변경하지 않습니다.
- 선택한 타임스탬프만 변경합니다.
