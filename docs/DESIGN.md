# PCInfo 설계 문서

PCInfo는 Windows PC의 사양, CPU·RAM 사용률, 무선 기기의 배터리를 한 화면에 보여주는 WinForms 프로그램이다. 이 문서는 코드를 처음 보거나 고치려는 개발자를 위해 구조와 주요 설계 결정의 이유를 설명한다.

## 1. 범위

| 표시 항목 | 내용 | 갱신 |
|---|---|---|
| CPU | 모델명, 전체 사용률 | 사용률 1초 |
| RAM | 전체 용량, 사용량, 사용률 | 사용률 1초 |
| 무선 기기 | 이름, 연결 방식, 상태, 배터리 잔량 | 상태 1초, Hypace 잔량 30초 |
| 시스템 | GPU 모델명, Windows 이름과 버전 | 시작할 때, 새로고침할 때 |
| 디스크 | 고정 드라이브별 전체 용량과 남은 용량 | 시작할 때, 새로고침할 때 |

GPU 사용률, 온도, 기록 저장, 알림은 지원하지 않는다.

**실행 환경:** Windows, .NET 10 (`net10.0-windows`). NuGet 패키지는 `System.Management`(WMI)와 `System.Diagnostics.PerformanceCounter` 두 개를 쓴다. 관리자 권한은 요구하지 않는다.

## 2. 구조

```mermaid
flowchart TD
    subgraph App["PCInfo.App"]
        Form1["Form1<br/>화면 구성, 타이머"]
        Ui["UiControls"]
    end
    subgraph Windows["PCInfo.Windows"]
        Monitor["WirelessDeviceMonitor<br/>기기 목록 합치기, 유선 Xbox 감지"]
        Bt["BluetoothBatteryReader"]
        Lofree["LofreeBatteryReader"]
        Protocol["LofreeProtocol<br/>보고서 만들기와 해석"]
        Usage["UsageReader"]
        Sys["SystemInfoReader"]
    end
    Wmi["WMI"]
    Perf["성능 카운터"]
    Cfg["cfgmgr32<br/>장치 목록과 속성"]
    Hid["HID 장치<br/>Hypace 동글 또는 케이블"]

    Form1 --> Ui
    Form1 --> Monitor
    Form1 --> Usage
    Form1 --> Sys
    Monitor --> Bt
    Monitor --> Lofree
    Lofree --> Protocol
    Usage --> Perf
    Sys --> Wmi
    Bt --> Cfg
    Lofree --> Cfg
    Lofree --> Hid
```

`PCInfo.Core`는 그림에서 뺐다. 나머지 프로젝트가 모두 참조하고, Core는 아무것도 참조하지 않는다.

| 프로젝트 | 파일 | 책임 |
|---|---|---|
| `PCInfo.Core` | `WirelessDevice.cs`, `SystemInfo.cs` | 화면과 조회 코드가 함께 쓰는 모델 |
| | `ByteFormat.cs` | 용량을 읽기 쉬운 단위로 변환 |
| | `Logging/` | 크기와 개수를 제한하는 파일 로그 |
| | `Settings/` | 설정 모델, JSON 변환, 이전 버전 변환. **아직 프로그램에서 쓰지 않는다** |
| `PCInfo.Windows` | `UsageReader.cs` | CPU 사용률과 사용 가능한 RAM (성능 카운터) |
| | `SystemInfoReader.cs` | PC 사양과 디스크 (WMI) |
| | `WirelessDeviceMonitor.cs` | 무선 기기 조회 결과 합치기와 정렬 |
| | `BluetoothBatteryReader.cs` | 블루투스 기기의 이름, 연결 여부, 배터리 |
| | `LofreeBatteryReader.cs` | Lofree Hypace와의 HID 통신, 절전 판단 |
| | `LofreeProtocol.cs` | Hypace 보고서를 만들고 해석. 장치와 통신하지 않는다 |
| `PCInfo.App` | `Program.cs` | 진입점, 로그 시작, 처리되지 않은 오류 기록 |
| | `Form1.cs` | 화면 배치, 타이머 |
| | `UiControls.cs` | 색상과 글꼴(`Theme`), 직접 그리는 컨트롤 |
| | `Form1.Designer.cs` | 템플릿이 만든 파일. `InitializeComponent`는 호출하지 않는다 |
| `PCInfo.Tests` | | Core와 Windows의 단위 테스트 |

공통 빌드 설정은 `PCInfo/Directory.Build.props`에 있으며, 경고를 오류로 처리한다. 앞으로의 구조는 [DESIGN-v2.md](DESIGN-v2.md)에 있다.

```powershell
dotnet test PCInfo/PCInfo.slnx
dotnet run --project PCInfo/PCInfo.App
```

화면은 `WirelessDevice`만 알고, 기기를 어떤 방법으로 읽었는지는 모른다.

```csharp
record WirelessDevice(
    string Name, ConnectionType Connection, int? Level,
    bool IsConnected, bool IsCharging, bool IsSleeping);
```

`Level`이 `null`이면 잔량을 제공하지 않거나 아직 읽지 못한 것이다.

## 3. 실행 흐름

### 스레드

- **UI 스레드:** 화면 갱신과 성능 카운터 조회.
- **백그라운드(`Task.Run`):** WMI 조회와 무선 기기 조회. 응답이 늦어도 창이 멈추지 않는다.

창이 열리면 두 타이머를 시작하고 전체 정보를 한 번 조회한다. 새로고침 버튼도 같은 전체 조회를 실행한다.

### 무선 기기 갱신

```mermaid
sequenceDiagram
    participant T as 타이머 (1초)
    participant F as Form1
    participant M as WirelessDeviceMonitor

    T->>F: UpdateBatteryAsync
    alt 이전 조회가 진행 중
        F-->>T: 건너뜀
    else
        F->>M: Read (백그라운드)
        M-->>F: 기기 목록
        alt 이전 목록과 같음
            F-->>T: 화면을 그대로 둠
        else
            F->>F: DeviceRow를 새로 만듦
        end
    end
```

- `isUpdatingBattery`로 조회가 겹치지 않게 한다. `LofreeBatteryReader`는 정적 필드에 상태를 저장하고 잠금을 쓰지 않으므로, **이 보장이 없으면 안전하지 않다.**
- 레코드의 값 비교로 바뀐 것이 있을 때만 다시 그린다. 매초 조회해도 화면이 깜빡이지 않는다.

## 4. 무선 기기 감지

### 4.1 블루투스

Windows가 장치 속성에 저장해 둔 값을 `cfgmgr32`로 읽는다. 기기와 직접 통신하지 않는다.

| 속성 | 키 |
|---|---|
| 이름 | `{B725F130-47EF-101A-A5F1-02608C9EEBAC}, 10` |
| 배터리 (0~100) | `{104EA319-6EE2-4701-BD47-8DDBF425BBE5}, 2` |
| 연결 여부 | `{83DA6326-97A6-4088-9453-A1923F573B29}, 15` |

기기 하나가 본체 노드와 여러 서비스 노드로 나뉘고, 헤드셋처럼 서비스 노드에 배터리 값이 있는 경우도 있다. 그래서 장치 ID에 들어 있는 블루투스 주소로 노드를 묶는다.

연결이 끊긴 기기도 마지막 배터리 값이 있으면 회색으로 보여준다. 연결도 값도 없으면 목록에서 뺀다.

### 4.2 Lofree Hypace

2.4GHz 동글은 Windows에 배터리를 알려주지 않으므로 HID로 직접 묻는다. 명령 형식은 공식 웹 드라이버(www.lofree.tech)의 스크립트에서 확인했다. 공개 규격이 아니므로 펌웨어가 바뀌면 동작하지 않을 수 있다.

**장치 찾기:** `3554:FB14`(유선), `3554:FB16`(동글) 순서로 찾고, 사용 페이지가 `FF02`이며 입출력이 17바이트인 인터페이스를 쓴다.

**요청과 응답 (17바이트)**

| 위치 | 요청 | 응답 |
|---|---|---|
| 0 | 보고서 ID `0x08` | `0x08` |
| 1 | 명령 | 같은 명령 |
| 2 | 0 | 0이면 성공 |
| 6 | 0 | 명령 3: 연결 여부(1이면 연결), 명령 4: 잔량(%) |
| 7 | 0 | 명령 4: 충전 여부(1이면 충전 중) |
| 8~9 | 0 | 명령 4: 전압(mV, 상위 바이트 먼저) |
| 16 | 체크섬 | 체크섬 |

- 체크섬은 전체 바이트 합의 하위 8비트가 `0x55`가 되게 하는 값이다. 응답의 체크섬은 검사하지 않는다.
- 응답은 300ms까지 기다리고 최대 3번 시도한다. 다른 명령의 응답은 건너뛴다.

> **안전 규칙:** 조회 명령인 3(연결 확인)과 4(배터리)만 보낸다. 같은 채널에 플래시 쓰기(7)와 설정 초기화(9) 명령도 있으므로, 명령을 추가할 때는 조회용인지 반드시 확인한다. `LofreeProtocol.BuildRequest`는 `LofreeCommand`에 없는 명령을 거부하며, 이 규칙은 테스트로 확인한다.

**잔량 계산:** 공식 드라이버와 같은 전압 표로 환산한다. 전압이 0이면 기기가 보고한 잔량을 쓴다. 전압은 계속 흔들리므로 3% 이상 차이가 나거나, 충전 상태 또는 연결 방식이 바뀔 때만 표시값을 바꾼다.

**절전 처리:** 마우스는 약 10초만 쓰지 않아도 절전에 들어가고, 동글은 절전과 전원 꺼짐을 똑같이 "연결 안 됨"으로 알린다.

```mermaid
stateDiagram-v2
    state "절전 또는 꺼짐 (회색)" as Off
    state "연결됨 (강조)" as On
    state "절전 중 (강조 유지)" as Sleep

    [*] --> Off: 응답 없음
    [*] --> On: 응답 있음
    Off --> On: 응답 있음
    On --> Sleep: 응답 없음
    Sleep --> On: 응답 있음
    Sleep --> Off: 마지막 응답 후 30분
```

### 4.3 유선 Xbox 컨트롤러

케이블로 꽂으면 블루투스와 별개인 USB 장치로 나타난다. USB 장치 목록에서 Xbox One·Series 컨트롤러의 PID를 찾고, 이름이 `Xbox`로 시작하면서 연결이 끊긴 블루투스 항목을 유선 항목으로 바꾼다. 그런 항목이 없으면 새로 추가한다.

이 방식으로는 잔량을 알 수 없어 "USB 전원"으로 표시한다. 유선 전용인 Xbox 360 컨트롤러(`028E`)는 제외한다.

### 4.4 정렬

연결된 기기(절전 중 포함)를 먼저, 그 안에서는 이름순으로 놓는다.

## 5. 화면

- 카드는 `TableLayoutPanel`로 배치해 창 너비에 맞춰 늘어나고, 창이 작으면 스크롤된다.
- 색상과 글꼴은 `Theme`에서만 정의한다.
- 폼은 DPI 배율을 따른다. 실행 중에 만드는 컨트롤에는 자동 배율이 적용되지 않으므로 `LogicalToDeviceUnits`로 크기를 직접 변환한다.
- 연결된 기기는 파란 배경, 굵은 이름, 초록 점으로 강조한다. 색만으로 구분하지 않도록 상태를 글자로도 표시한다.
- 빨간색은 사용률 90% 이상, 또는 충전 중이 아닌 연결된 기기의 잔량 20% 이하를 뜻한다.

## 6. 오류 처리

| 상황 | 동작 |
|---|---|
| 성능 카운터 초기화 실패 | 메시지 상자를 띄우고 "측정 오류" 표시. 나머지 기능은 계속 동작 |
| WMI 조회 실패 | 시스템 카드에 오류 표시 |
| Hypace 조회 중 동글이 뽑힘 | 로그에 남기고 다음 장치 확인. 다음 주기에 다시 조회 |
| 그 밖의 무선 기기 조회 실패 | 무선 기기 카드에 오류 표시. 다음 주기에 다시 조회 |
| 블루투스 속성 하나를 읽지 못함 | 값이 없는 것으로 처리 |
| 처리되지 않은 예외 | 로그에 남기고 기본 오류 창 표시 |

위의 오류는 블루투스 속성 실패를 빼고 모두 `%LOCALAPPDATA%\PCInfo\logs\pcinfo.log`에 기록한다. 파일은 약 512KB마다 교체하고 최대 3개를 보관한다. 매초 조회가 계속 실패해도 같은 내용은 연달아 기록하지 않는다.

## 7. 주요 설계 결정

| 결정 | 이유 | 대가 |
|---|---|---|
| 블루투스 배터리를 `cfgmgr32`로 조회 | 추가 패키지가 필요 없고 약 15ms 이내로 끝난다. PowerShell `Get-PnpDeviceProperty`는 전체 조회에 2분 넘게 걸렸다 | P/Invoke 선언을 직접 관리해야 한다 |
| 장치 변경 알림 대신 1초 주기 조회 | 조회가 가볍고, 동글 뒤의 마우스 절전은 USB 장치 변경으로 나타나지 않는다 | CPU 코어 하나의 약 3%를 쓴다 |
| Hypace 잔량은 30초마다 조회 | 천천히 변하는 값이라 마우스와의 통신을 줄인다 | 충전 상태가 최대 30초 늦게 반영될 수 있다 |
| 절전을 30분까지 연결 상태로 취급 | 몇 초마다 강조와 순서가 바뀌는 것을 막는다 | 전원을 꺼도 최대 30분은 "절전 중"으로 보인다 |
| 정보를 텍스트 상자 대신 카드로 표시 | 창이 열릴 때 글자가 전부 선택되던 문제를 없애고 읽기 쉽게 한다 | 글자를 드래그해 복사할 수 없다 |

시간과 CPU 수치는 개발 PC(i7-10700, Windows 10) 한 대에서 측정한 값이다.

## 8. 알려진 한계

- 2.4GHz 동글은 Lofree Hypace만 지원한다. 다른 제조사는 명령 형식이 달라 따로 구현해야 한다.
- 유선 감지는 Hypace와 Xbox One·Series 컨트롤러만 지원한다.
- Xbox 컨트롤러가 여러 대면, 유선으로 꽂은 것과 다른 컨트롤러의 블루투스 항목이 유선으로 바뀔 수 있다.
- 블루투스 잔량은 Windows가 저장한 값이라, 연결 직후에는 정확하지 않을 수 있다.
- `DeviceRow`에 접근성 이름을 지정했지만, UI 자동화로 조회하면 이름이 비어 있다. 화면 읽기 프로그램에서 읽히지 않을 수 있다.
- 자동 테스트는 Hypace 보고서 해석, 기기 목록 합치기, 설정 변환, 로그, 용량 표시만 다룬다. 화면과 실제 장치 통신은 직접 실행해 확인해야 한다. 배터리 부족과 충전 중 화면은 가상 데이터로만 확인했다.

## 9. 새 기기 추가하기

1. `PCInfo.Windows`의 `<제조사>BatteryReader.cs`에 `List<WirelessDevice>`를 반환하는 정적 `Read()`를 만든다. 기기가 없으면 빈 목록을 반환하고, 연결 해제로 생기는 예외는 안에서 처리한다.
2. `WirelessDeviceMonitor.Read()`에서 결과를 합친다.
3. 같은 기기가 블루투스로도 잡힌다면 중복 처리를 추가한다.
4. 새 연결 방식이면 `ConnectionType`과 `DeviceRow`의 표시 문구, 색상을 추가한다.

모든 조회는 한 번에 차례로 실행되므로, 응답이 느린 기기는 전체 갱신을 늦춘다. 짧은 시간 제한을 두고, 자주 바뀌지 않는 값은 조회 간격을 늘린다.
