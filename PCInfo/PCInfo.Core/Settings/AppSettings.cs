namespace PCInfo.Core.Settings
{
    // 설정 파일(settings.json)의 내용.
    // 자동 실행 여부는 레지스트리가 유일한 기준이므로 여기에 두지 않는다.
    public sealed record AppSettings
    {
        // 저장 형식이 바뀔 때 올리고, SettingsMigrator에 변환을 추가한다
        public const int CurrentSchemaVersion = 2;

        // 항상 하나 이상 있다
        public IReadOnlyList<OverlaySettings> Overlays { get; init; } =
            [new OverlaySettings()];

        // 모든 오버레이를 한꺼번에 숨긴다. 각 오버레이의 Enabled는 그대로 둔다
        public bool ShowOverlays { get; init; } = true;

        // 전역 단축키로 편집 모드를 켜고 끈다. 다른 프로그램과 겹칠 수 있어 기본은 끔
        public bool EditHotkey { get; init; }

        public IReadOnlyList<KnownDevice> KnownDevices { get; init; } = [];

        // 창을 닫아도 트레이에서 계속 실행된다는 안내를 보여줬는지
        public bool TrayNoticeShown { get; init; }

        // 하루에 한 번 새 버전을 확인한다. 인터넷에 접속하므로 기본은 끔
        public bool CheckUpdates { get; init; }

        // 첫 번째 오버레이. 주 창의 무선 기기 선택도 이 설정을 따른다
        public OverlaySettings MainOverlay => Overlays[0];

        // 화면에 나와 있는 오버레이
        public IEnumerable<OverlaySettings> VisibleOverlays =>
            ShowOverlays ? Overlays.Where(o => o.Enabled) : [];

        // ID가 같은 오버레이를 바꾼다. 그사이 삭제되었으면 아무것도 하지 않는다
        public AppSettings WithOverlay(
            string id, Func<OverlaySettings, OverlaySettings> change) =>
            Overlays.Any(o => o.Id == id)
                ? this with
                {
                    Overlays = Overlays.Select(o => o.Id == id ? change(o) : o).ToList()
                }
                : this;

        // 기존 오버레이와 겹치지 않도록 반대쪽 모서리에 새로 만든다
        public AppSettings WithNewOverlay(string? monitor, out string id)
        {
            int number = 2;

            while (Overlays.Any(o => o.Id == $"overlay-{number}"))
                number++;

            id = $"overlay-{number}";

            return this with
            {
                Overlays =
                [
                    .. Overlays,
                    new OverlaySettings
                    {
                        Id = id, Monitor = monitor, Anchor = OverlayAnchor.TopLeft
                    }
                ]
            };
        }

        // 마지막 하나는 지우지 않는다
        public AppSettings WithoutOverlay(string id) =>
            Overlays.Count > 1 && Overlays.Any(o => o.Id == id)
                ? this with { Overlays = Overlays.Where(o => o.Id != id).ToList() }
                : this;

        // 오버레이에서 기기 하나를 숨긴다
        public AppSettings WithDeviceHidden(string overlayId, string deviceId) =>
            WithOverlay(overlayId, o => o with
            {
                Devices = o.Devices with
                {
                    // 모든 기기를 보여주던 중이면 나머지를 고른 상태로 바꾼다
                    OnlySelected = true,
                    Selected = (o.Devices.OnlySelected
                        ? o.Devices.Selected
                        : KnownDevices.Select(k => k.Id))
                        .Where(d => d != deviceId).ToList()
                }
            });

        // 기기의 표시 이름을 바꾼다. 비었거나 원래 이름과 같으면 정한 이름을 지운다
        public AppSettings WithDeviceAlias(string deviceId, string? alias)
        {
            alias = alias?.Trim();

            return this with
            {
                KnownDevices = KnownDevices.Select(k => k.Id != deviceId ? k : k with
                {
                    Alias = string.IsNullOrEmpty(alias) || alias == k.Name
                        ? null
                        : alias[..Math.Min(alias.Length, KnownDevice.MaxAliasLength)]
                }).ToList()
            };
        }

        // 화면에 표시할 때 사용자가 정한 이름으로 바꾼다.
        // 공급자가 찾은 이름은 KnownDevices에 기록되므로 원본 목록은 바꾸지 않는다.
        public IReadOnlyList<WirelessDevice> ApplyAliases(
            IReadOnlyList<WirelessDevice> devices) =>
            devices.Select(d =>
                KnownDevices.FirstOrDefault(k => k.Id == d.Id)?.Alias is { } alias
                    ? d with { Name = alias } : d).ToList();

        // 새로 감지된 기기를 기록한다. 바뀐 것이 없으면 같은 객체를 돌려준다
        public AppSettings WithDetectedDevices(IEnumerable<WirelessDevice> devices)
        {
            List<KnownDevice>? known = null;

            foreach (WirelessDevice device in devices)
            {
                IReadOnlyList<KnownDevice> list = known ?? KnownDevices;
                KnownDevice? existing = list.FirstOrDefault(k => k.Id == device.Id);

                if (existing?.Name == device.Name)
                    continue;

                known ??= KnownDevices.ToList();

                if (existing == null)
                    known.Add(new KnownDevice(device.Id, device.Name));
                else
                    known[known.IndexOf(existing)] = existing with { Name = device.Name };
            }

            return known == null ? this : this with { KnownDevices = known };
        }
    }

    // 오버레이를 붙일 모니터 모서리
    public enum OverlayAnchor
    {
        TopLeft,
        TopRight,
        BottomLeft,
        BottomRight
    }

    public sealed record OverlaySettings
    {
        public const double MinScale = 0.5;
        public const double MaxScale = 3.0;

        // 완전히 투명해져 오버레이를 잃어버리지 않도록 최솟값을 둔다
        public const double MinOpacity = 0.2;
        public const double MaxOpacity = 1.0;

        public string Id { get; init; } = "main";
        public bool Enabled { get; init; } = true;

        // 모니터 장치 이름 (예: \\.\DISPLAY2). null이면 기본 모니터
        public string? Monitor { get; init; }

        public OverlayAnchor Anchor { get; init; } = OverlayAnchor.TopRight;

        // 모서리에서 떨어진 거리 (모니터 크기에 대한 비율, 0~1)
        public double OffsetX { get; init; } = 0.02;
        public double OffsetY { get; init; } = 0.03;

        public double Scale { get; init; } = 1.0;
        public double Opacity { get; init; } = 0.85;
        public bool ClickThrough { get; init; } = true;

        public static readonly IReadOnlyList<string> DefaultMetrics =
            ["cpu.load", "ram.load", "gpu.load", "gpu.temp", "devices"];

        // 표시할 항목 ID (예: cpu.load). "devices"는 무선 기기 목록
        public IReadOnlyList<string> Metrics { get; init; } = DefaultMetrics;

        public DeviceSelection Devices { get; init; } = new();
    }
}
