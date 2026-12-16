# PCInfo 설계 문서

PCInfo는 Windows PC의 사양, CPU·RAM·GPU 사용률, 디스크 상태, 무선 기기의 배터리를 보여주는 WinForms 프로그램이다. 트레이에 상주하며, 필요할 때 창을 연다. 이 문서는 코드를 처음 보거나 고치려는 개발자를 위해 구조와 주요 설계 결정의 이유를 설명한다.

## 1. 범위

| 표시 항목 | 내용 | 갱신 |
|---|---|---|
| CPU | 모델명, 전체 사용률 | 사용률 1초 |
| RAM | 전체 용량, 사용량, 사용률 | 사용률 1초 |
| 무선 기기 | 이름, 연결 방식, 상태, 배터리 잔량 | 상태 1초, Hypace 잔량 30초 |
| 시스템 | GPU 모델명, Windows 이름과 버전 | 시작할 때, 새로고침할 때 |
| GPU | 사용률, 전용 메모리, 온도 | 1초, 온도는 2초 |
| 디스크 활동률 | 가장 바쁜 디스크가 일한 시간의 비율 | 1초 |
| 디스크 용량 | 고정 드라이브별 전체 용량과 남은 용량 | 60초, 새로고침할 때 |

CPU 온도, 기록 저장, 알림은 지원하지 않는다.

**실행 환경:** Windows, .NET 10 (`net10.0-windows`). 실행에 필요한 NuGet 패키지는 `System.Management`(WMI) 하나다. 관리자 권한은 요구하지 않는다.

## 2. 구조

```mermaid
flowchart LR
    subgraph Windows["PCInfo.Windows"]
        Sensors["CpuProvider, MemoryProvider<br/>GpuProvider, GpuTemperatureProvider<br/>DiskSpaceProvider, DiskActivityProvider"]
        Devices["BluetoothDeviceProvider<br/>LofreeDeviceProvider<br/>XboxWiredDeviceProvider"]
        Sys["SystemInfoReader<br/>(WMI)"]
    end
    subgraph Core["PCInfo.Core"]
        Scheduler["Scheduler<br/>주기, 일시 정지, 실패 격리"]
        Store["MetricStore<br/>최신 값"]
    end
    subgraph App["PCInfo.App"]
        Tray["TrayContext<br/>트레이, 창의 수명"]
        Form1["Form1, SettingsForm"]
    end
    Settings["SettingsStore<br/>(PCInfo.Core)"]

    Scheduler -- "주기마다 호출" --> Sensors
    Scheduler -- "주기마다 호출" --> Devices
    Scheduler -- "결과 반영" --> Store
    Store -- "Changed" --> Form1
    Tray -- "표시할 항목, 일시 정지" --> Scheduler
    Tray -- "열고 닫음" --> Form1
    Form1 <-- "변경, Changed" --> Settings
    Settings -- "고른 기기" --> Tray
    Form1 -- "시작, 새로고침" --> Sys
```

값을 읽는 쪽(공급자)과 보여주는 쪽(화면)은 서로를 모르고 `MetricStore`로만 이어진다. 나머지 프로젝트가 모두 참조하고, Core는 아무것도 참조하지 않는다.

| 프로젝트 | 파일 | 책임 |
|---|---|---|
| `PCInfo.Core` | `WirelessDevice.cs`, `SystemInfo.cs` | 화면과 조회 코드가 함께 쓰는 모델 |
| | `Metrics/` | 공급자 인터페이스, `Scheduler`, `MetricStore` |
| | `DeviceMerger.cs` | 공급자들이 찾은 기기의 중복 제거와 정렬 |
| | `ByteFormat.cs` | 용량을 읽기 쉬운 단위로 변환 |
| | `Logging/` | 크기와 개수를 제한하는 파일 로그 |
| | `Settings/` | 설정 모델, JSON 변환, 이전 버전 변환, 파일 저장(`SettingsStore`) |
| `PCInfo.Windows` | `CpuProvider.cs` | CPU 사용률 (`GetSystemTimes`) |
| | `MemoryProvider.cs` | RAM 사용량 (`GlobalMemoryStatusEx`) |
| | `GpuProvider.cs` | GPU 사용률과 전용 메모리 (성능 카운터) |
| | `GpuTemperatureProvider.cs` | GPU 온도 (`D3DKMT`) |
| | `GpuAdapter.cs` | 대표 그래픽 카드 찾기 (DXGI) |
| | `DiskSpaceProvider.cs` | 드라이브별 용량 |
| | `DiskActivityProvider.cs` | 디스크 활동률 (성능 카운터) |
| | `PdhQuery.cs` | 성능 카운터(PDH) 조회 |
| | `SystemInfoReader.cs` | PC 사양 (WMI) |
| | `PnpDevices.cs` | Windows 장치 목록 조회 |
| | `XboxWiredDeviceProvider.cs` | 케이블로 연결한 Xbox 컨트롤러 |
| | `BluetoothDeviceProvider.cs` | 블루투스 기기의 이름, 연결 여부, 배터리 |
| | `LofreeDeviceProvider.cs` | Lofree Hypace와의 HID 통신, 절전 판단 |
| | `LofreeProtocol.cs` | Hypace 보고서를 만들고 해석. 장치와 통신하지 않는다 |
| | `AutoStart.cs` | 로그인할 때 자동 실행 등록 |
| `PCInfo.App` | `Program.cs` | 진입점, **공급자 등록**, 로그 시작, 처리되지 않은 오류 기록 |
| | `SingleInstance.cs` | 중복 실행 방지, 실행 중인 프로그램에 요청 전달 |
| | `TrayContext.cs` | 트레이 메뉴, 창의 수명, 조회 범위와 일시 정지 판단 |
| | `Form1.cs` | 주 창. 화면 배치와 값 표시 |
| | `SettingsForm.cs` | 설정 창 |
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
    string Id, string Name, ConnectionType Connection, int? Level,
    bool IsConnected, bool IsCharging, bool IsSleeping);
```

`Level`이 `null`이면 잔량을 제공하지 않거나 아직 읽지 못한 것이다.

## 3. 실행 흐름

### 스레드

- **조회 스레드(`PCInfo.Scheduler`):** 모든 공급자를 하나씩 차례로 실행한다. 공급자는 동시에 호출되지 않으므로 상태를 필드에 저장해도 잠금이 필요 없다.
- **UI 스레드:** `MetricStore`의 값을 화면에 그리기만 한다.
- **백그라운드(`Task.Run`):** 시작할 때와 새로고침할 때의 WMI 조회.

### 조회와 표시

```mermaid
sequenceDiagram
    participant S as Scheduler
    participant P as 공급자들
    participant M as MetricStore
    participant F as Form1

    loop 때가 된 공급자마다
        S->>P: Sample / Read
        P-->>S: 값 또는 예외
    end
    S->>M: 결과를 한 번에 반영
    alt 바뀐 값이 있음
        M->>F: Changed (조회 스레드)
        F->>F: BeginInvoke로 한 번만 예약해 그림
    end
```

- **표시하는 항목만 조회한다.** `TrayContext`가 열려 있는 창에 맞춰 `SetDisplayed`로 알려준 항목의 공급자만 실행한다. 창이 없으면 아무것도 조회하지 않는다.
- **함께 깨어난다.** 실행 시각을 주기의 배수에 맞춰, 주기가 같은 공급자는 한 번에 실행된다.
- **보는 사람이 없으면 멈춘다.** 최소화, 화면 잠금, 절전 중에는 조회 스레드가 완전히 대기하고, 돌아오면 바로 한 번 읽는다.
- 기기 목록의 내용이 같으면 이전 목록 객체를 그대로 쓴다. 화면은 객체가 바뀌었을 때만 줄을 다시 만들어 깜빡이지 않는다.

### 시작과 종료

| 실행 방법 | 동작 |
|---|---|
| 직접 실행 | 트레이 아이콘과 주 창 |
| `--autostart` | 트레이 아이콘만 |
| 이미 실행 중일 때 다시 실행 | 실행 중인 프로그램의 주 창을 열고 끝남 |
| `--exit` | 실행 중인 프로그램을 끝냄 |

창을 닫아도 트레이에서 계속 실행된다. 처음 한 번은 알림으로 알려준다. 중복 실행은 로그인 세션별 이름 있는 `Mutex`로 막고, 요청은 이름 있는 이벤트로 전달한다.

### 설정

- `%APPDATA%\PCInfo\settings.json`에 저장한다. 바꾸면 바로 적용되고, 0.5초 동안 더 바뀌지 않으면 파일에 쓴다.
- 임시 파일에 쓴 뒤 교체하므로 저장 도중 꺼져도 이전 파일이 남는다.
- 손상되었거나 더 새로운 버전이 만든 파일은 `settings.json.bak`으로 보존한다. 파일이 잠겨 읽지 못했으면 그 실행에서는 저장하지 않는다.
- 표시할 기기는 첫 번째 오버레이 설정(`overlays[0].devices`)에 저장하고, 오버레이를 만들기 전까지 주 창이 이 설정을 따른다.
- 자동 실행 여부는 설정 파일에 두지 않고 `HKCU\...\Run` 레지스트리에서 읽는다. Windows 시작 앱 설정에서 끈 것은 되돌리지 않고 설정 창에 알리기만 한다.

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

중복 제거는 `DeviceMerger`가 하며, 대상 이름은 공급자가 `BluetoothNamePrefix`로 알려준다.

이 방식으로는 잔량을 알 수 없어 "USB 전원"으로 표시한다. 유선 전용인 Xbox 360 컨트롤러(`028E`)는 제외한다.

### 4.4 기기 ID와 선택

| 기기 | ID |
|---|---|
| 블루투스 | `bt:<블루투스 주소>` |
| Hypace | `usb:3554:FB16`. 케이블로 꽂으면 PID가 바뀌지만 같은 마우스이므로 동글의 ID로 통일한다 |
| 유선 Xbox | 블루투스 항목과 합쳐지면 그 ID, 아니면 `usb:045E:<PID>:<장치 인스턴스>` |

`Scheduler.SetAllowedDevices`로 표시할 기기를 고른다. 설정 창이 열려 있는 동안에는 고르지 않은 기기도 보여줘야 하므로 모든 기기를 조회하고, 주 창이 따로 거른다.

- 고르지 않은 기기와는 통신하지 않는다. Hypace를 고르지 않으면 HID 장치를 열지도 않는다.
- 통신 없이 알 수 있는 기기(블루투스, 유선 Xbox)는 공급자가 걸러내지 않고 `DeviceMerger`가 합친 뒤에 거른다. 먼저 거르면 블루투스로 고른 컨트롤러를 케이블로 꽂았을 때 사라지거나 다른 컨트롤러로 나타날 수 있다.

### 4.5 정렬

연결된 기기(절전 중 포함)를 먼저, 그 안에서는 이름순으로 놓는다.

## 5. GPU와 디스크

- **대표 GPU:** 전용 메모리가 가장 큰 그래픽 카드 하나만 표시한다. 내장 그래픽이 함께 있는 PC에서 외장 그래픽을 고르기 위해서다. 카드는 LUID로 구분하며, 드라이버가 다시 시작되면 LUID가 바뀌므로 조회에 실패하면 다시 찾는다.
- **GPU 사용률:** 성능 카운터는 프로세스별, 엔진별(3D, 복사, 영상 등)로 값을 준다. 작업 관리자처럼 엔진마다 프로세스 값을 더하고 가장 큰 엔진을 고른다. `nvidia-smi`와는 계산 방식이 달라 값이 조금 다르다.
- **GPU 온도:** 작업 관리자와 같은 Windows 그래픽 커널 정보를 읽는다. 드라이버가 온도를 주지 않으면 표시하지 않는다.
- **디스크 활동률:** 100%에서 `% Idle Time`을 뺀 값이다. `% Disk Time`은 100%를 넘을 수 있어 쓰지 않는다.
- 성능 카운터 경로는 `PdhAddEnglishCounter`로 등록해 Windows 언어와 관계없이 동작한다. 5초 넘게 쉬었다면 그동안의 평균은 버리고 다음 조회부터 표시한다.

## 6. 화면

- 카드는 `TableLayoutPanel`로 배치해 창 너비에 맞춰 늘어나고, 창이 작으면 스크롤된다.
- 색상과 글꼴은 `Theme`에서만 정의한다.
- 폼은 DPI 배율을 따른다. 실행 중에 만드는 컨트롤에는 자동 배율이 적용되지 않으므로 `LogicalToDeviceUnits`로 크기를 직접 변환한다.
- 연결된 기기는 파란 배경, 굵은 이름, 초록 점으로 강조한다. 색만으로 구분하지 않도록 상태를 글자로도 표시한다.
- 빨간색은 사용률 90% 이상, 또는 충전 중이 아닌 연결된 기기의 잔량 20% 이하를 뜻한다.

## 7. 오류 처리

| 상황 | 동작 |
|---|---|
| 공급자 하나가 실패 | 사용률은 "—"로 표시하고, 기기는 목록에서 뺀다. 다른 공급자는 계속 동작한다. 연속 실패하면 조회 간격을 두 배씩 최대 5분까지 늘린다 |
| WMI 조회 실패 | 시스템 카드에 오류 표시 |
| Hypace 조회 중 동글이 뽑힘 | 로그에 남기고 다음 장치 확인. 다음 주기에 다시 조회 |
| 블루투스 속성 하나를 읽지 못함 | 값이 없는 것으로 처리 |
| 설정을 저장하지 못함 | 로그에 남기고 다음에 바뀔 때 다시 저장 |
| 자동 실행을 바꾸지 못함 | 메시지 상자로 알리고 실제 상태를 다시 표시 |
| 처리되지 않은 예외 | 로그에 남기고 기본 오류 창 표시 |

위의 오류는 블루투스 속성 실패를 빼고 모두 `%LOCALAPPDATA%\PCInfo\logs\pcinfo.log`에 기록한다. 파일은 약 512KB마다 교체하고 최대 3개를 보관한다. 공급자가 계속 실패하면 첫 번째만 기록하고, 같은 내용은 연달아 기록하지 않는다.

## 8. 주요 설계 결정

| 결정 | 이유 | 대가 |
|---|---|---|
| 블루투스 배터리를 `cfgmgr32`로 조회 | 추가 패키지가 필요 없고 약 15ms 이내로 끝난다. PowerShell `Get-PnpDeviceProperty`는 전체 조회에 2분 넘게 걸렸다 | P/Invoke 선언을 직접 관리해야 한다 |
| 장치 변경 알림 대신 1초 주기 조회 | 조회가 가볍고, 동글 뒤의 마우스 절전은 USB 장치 변경으로 나타나지 않는다 | 창이 보이는 동안 CPU를 조금 계속 쓴다 ([측정값](PERFORMANCE.md)) |
| 모든 공급자를 스레드 하나에서 실행 | 깨어나는 횟수가 줄고 공급자에 잠금이 필요 없다 | 느린 공급자가 다른 값의 갱신을 늦춘다 |
| CPU를 `GetSystemTimes`로 계산 | 성능 카운터 초기화가 필요 없어 빨리 시작한다 | 작업 관리자와 계산 방식이 달라 값이 조금 다를 수 있다 |
| GPU 온도를 NVML 대신 `D3DKMT`로 조회 | NVML은 온도 하나를 위해 메모리를 약 20MB 더 쓴다. `D3DKMT`는 추가 메모리가 거의 없고 특정 제조사에 묶이지 않으며, 부하를 바꿔 가며 비교했을 때 `nvidia-smi`와 값이 맞았다 | 드라이버가 값을 제공해야 한다. NVIDIA에서만 확인했다 |
| Hypace 잔량은 30초마다 조회 | 천천히 변하는 값이라 마우스와의 통신을 줄인다 | 충전 상태가 최대 30초 늦게 반영될 수 있다 |
| 절전을 30분까지 연결 상태로 취급 | 몇 초마다 강조와 순서가 바뀌는 것을 막는다 | 전원을 꺼도 최대 30분은 "절전 중"으로 보인다 |
| 정보를 텍스트 상자 대신 카드로 표시 | 창이 열릴 때 글자가 전부 선택되던 문제를 없애고 읽기 쉽게 한다 | 글자를 드래그해 복사할 수 없다 |

시간과 CPU 수치는 개발 PC(i7-10700, Windows 10) 한 대에서 측정한 값이다.

## 9. 알려진 한계

- 작업 관리자의 "작업 끝내기"로는 창만 닫히고 트레이에 남을 수 있다. 트레이 메뉴의 "종료"를 사용한다.
- GPU는 한 개만 표시한다.
- AMD와 Intel GPU에서는 확인하지 못했다.
- 드라이브 목록은 시작할 때 정해진다. 실행 중에 연결한 외장 디스크는 프로그램을 다시 시작해야 나온다.
- 2.4GHz 동글은 Lofree Hypace만 지원한다. 다른 제조사는 명령 형식이 달라 따로 구현해야 한다.
- 유선 감지는 Hypace와 Xbox One·Series 컨트롤러만 지원한다.
- Xbox 컨트롤러가 여러 대면, 유선으로 꽂은 것과 다른 컨트롤러의 블루투스 항목이 유선으로 바뀔 수 있다.
- 블루투스 잔량은 Windows가 저장한 값이라, 연결 직후에는 정확하지 않을 수 있다.
- `DeviceRow`에 접근성 이름을 지정했지만, UI 자동화로 조회하면 이름이 비어 있다. 화면 읽기 프로그램에서 읽히지 않을 수 있다.
- 자동 테스트는 조회 일정, CPU·RAM·GPU 계산, 드라이브 용량, Hypace 보고서 해석, 기기 목록 합치기, 설정 변환과 저장, 자동 실행 등록, 로그, 용량 표시만 다룬다. 화면, 실제 장치 통신, 화면 잠금과 절전 때의 일시 정지는 직접 실행해 확인해야 한다. 배터리 부족과 충전 중 화면은 가상 데이터로만 확인했다.

## 10. 새 항목 추가하기

**무선 기기**

1. `PCInfo.Windows`에 `IDeviceProvider`를 구현한다. 기기가 없으면 빈 목록을 반환하고, 연결 해제로 생기는 예외는 안에서 처리한다.
2. `Program.cs`의 기기 공급자 목록에 등록한다.
3. 이름이나 연결 상태가 바뀌어도 같은 `Id`를 정하고, `Read`에 넘어온 허용 목록에 없으면 통신하지 않는다.
4. 유선으로 꽂은 기기가 블루투스로도 잡힌다면 `BluetoothNamePrefix`를 지정한다.
5. 새 연결 방식이면 `ConnectionType`과 `DeviceRow`의 표시 문구, 색상을 추가한다.

**숫자 값(센서)**

1. `PCInfo.Windows`에 `ISensorProvider`를 구현하고, 제공할 항목을 `Metrics`에 선언한다.
2. `Program.cs`의 센서 공급자 목록에 등록한다.
3. `Form1.GetMetrics`에 항목 ID를 추가하고 `Render`에서 표시한다.

공급자는 차례로 실행되므로 짧은 시간 제한을 두고, 자주 바뀌지 않는 값은 `DefaultInterval`을 늘린다.
