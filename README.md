# PCInfo

CPU, RAM, GPU, 디스크 상태와 무선 기기의 배터리를 보여주는 Windows 프로그램입니다. 트레이에서 실행되며, 다른 창 위에 오버레이로 값을 띄울 수 있습니다.

## 설치

Windows 10 22H2 이상 또는 Windows 11 (64비트)이 필요합니다.

1. [Releases](https://github.com/Wjfjs/PCInfo/releases)에서 `Wjfjs.PCInfo-win-Setup.exe`를 내려받아 실행합니다.
2. 서명되지 않은 파일이라 "Windows의 PC 보호" 화면이 나올 수 있습니다. 이 저장소에서 받은 파일이 맞으면 **추가 정보 → 실행**을 누릅니다.

관리자 권한과 .NET 설치는 필요 없습니다. 업데이트는 설정 창의 "버전"에서 확인합니다.

제거는 Windows 설정의 앱 목록에서 합니다. 설정 파일은 `%APPDATA%\PCInfo`, 로그는 `%LOCALAPPDATA%\PCInfo`에 남으므로 필요 없으면 직접 지우세요.

## 개인정보

사용 정보를 수집하거나 보내지 않습니다. 업데이트를 확인할 때만 GitHub에 접속하며, 자동 확인은 기본으로 꺼져 있습니다.

## 개발

.NET 11 SDK로 빌드합니다 (대상은 .NET 10).

```powershell
dotnet test PCInfo/PCInfo.slnx
dotnet run --project PCInfo/PCInfo.App
```

구조는 [docs/DESIGN.md](docs/DESIGN.md), 계획은 [docs/DESIGN-v2.md](docs/DESIGN-v2.md), 변경 내용은 [CHANGELOG.md](CHANGELOG.md)에 있습니다.
