using PCInfo.Core;
using PCInfo.Core.Logging;
using PCInfo.Core.Metrics;

namespace PCInfo.Windows
{
    // KeyLinker 계열 게임 패드를 2.4GHz 동글이나 케이블 연결에서 찾는다.
    // Windows에는 둘 다 같은 ID의 유선 Xbox 360 컨트롤러로 나타나므로 패드에 직접 묻는다.
    // 보고서의 형식은 KeyLinkerProtocol이 맡는다.
    public sealed class KeyLinkerGamepadProvider : IDeviceProvider
    {
        public string Id => "device.keylinker";
        public TimeSpan DefaultInterval => TimeSpan.FromSeconds(1);

        private const string DeviceId = "usb:413D:2131";

        // 패드가 꺼지면 동글도 함께 사라지므로, 이 인터페이스가 있으면 연결된 것이다
        private const string InterfaceId = "HID#VID_413D&PID_2131&MI_01#";
        private const ushort UsagePage = 0xFF10;

        // 여러 회사가 같은 VID와 PID를 쓰므로 패드가 알려준 모델로 이름을 정한다
        private const string DefaultName = "게임 패드";
        private static readonly Dictionary<string, string> Names = new()
        {
            ["ZXPC_APP:10062022"] = "TITAN GP7"
        };

        private static readonly TimeSpan StatusInterval = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(3);

        // 연결되어 있는 패드의 마지막 상태. 키는 장치 인스턴스
        private readonly Dictionary<string, Pad> pads = new();
        private byte sequence;

        public IReadOnlyList<WirelessDevice> Read(IReadOnlySet<string>? allowedIds)
        {
            List<(string Instance, string Path)> found = Find(HidDevices.GetPaths());
            var devices = new List<WirelessDevice>();

            // 다시 연결하면 유선과 동글이 바뀌었을 수 있으므로 새로 묻는다
            foreach (string gone in pads.Keys.Except(found.Select(f => f.Instance)).ToList())
                pads.Remove(gone);

            for (int i = 0; i < found.Count; i++)
            {
                (string instance, string path) = found[i];

                // 인스턴스는 꽂은 포트에 따라 바뀌므로 두 번째 패드부터만 붙인다
                string id = i == 0 ? DeviceId : $"{DeviceId}:{instance}";

                // 고르지 않았으면 장치를 열지도 않는다
                if (allowedIds?.Contains(id) == false)
                    continue;

                if (!pads.TryGetValue(instance, out Pad? pad))
                    pads[instance] = pad = new Pad();

                if (DateTime.UtcNow >= pad.NextRead)
                    Update(pad, path);

                devices.Add(new WirelessDevice(
                    id, pad.Name,
                    pad.IsWired ? ConnectionType.Wired : ConnectionType.Dongle,
                    pad.Steps * 100 / KeyLinkerProtocol.MaxSteps, true, pad.IsCharging)
                {
                    LevelSteps = KeyLinkerProtocol.MaxSteps
                });
            }

            return devices;
        }

        internal static List<(string Instance, string Path)> Find(
            IEnumerable<string> paths) =>
            paths
                .Select(path => (Path: path, Index: path.IndexOf(
                    InterfaceId, StringComparison.OrdinalIgnoreCase)))
                .Where(p => p.Index >= 0)
                .Select(p => (
                    Instance: p.Path[(p.Index + InterfaceId.Length)..]
                        .Split('#')[0].ToUpperInvariant(),
                    p.Path))
                .OrderBy(p => p.Instance, StringComparer.Ordinal)
                .ToList();

        private void Update(Pad pad, string path)
        {
            pad.NextRead = DateTime.UtcNow + RetryInterval;

            try
            {
                using FileStream? stream = HidDevices.Open(
                    path, UsagePage, KeyLinkerProtocol.ReportLength);

                if (stream == null)
                    return;

                if (!pad.HasModel && Query(
                    stream, KeyLinkerProtocol.BuildInfoRequest(),
                    report => KeyLinkerProtocol.ParseModel(report)) is { } model)
                {
                    pad.HasModel = true;
                    pad.Name = Names.GetValueOrDefault(model, DefaultName);
                    Log.Info($"게임 패드 모델: {model}");
                }

                byte current = ++sequence;

                if (Query(
                    stream, KeyLinkerProtocol.BuildStatusRequest(current),
                    report => KeyLinkerProtocol.ParseStatus(report, current)) is not { } status)
                    return;

                pad.Steps = status.Steps;
                pad.IsCharging = status.IsCharging;
                pad.IsWired = status.IsWired;
                pad.NextRead = DateTime.UtcNow + StatusInterval;
            }
            catch (Exception ex) when (
                ex is IOException or UnauthorizedAccessException)
            {
                // 조회 도중 동글이나 케이블이 뽑힌 경우
                Log.Warn("게임 패드를 조회하지 못했습니다.", ex);
            }
        }

        // 요청을 보내고 parse가 받아들이는 응답을 기다린다. 응답이 없으면 null
        private static T? Query<T>(
            FileStream stream, byte[] request, Func<byte[], T?> parse) where T : class
        {
            using var timeout = new CancellationTokenSource(300);

            try
            {
                stream.WriteAsync(request, timeout.Token)
                    .AsTask().GetAwaiter().GetResult();

                while (true)
                {
                    var report = new byte[KeyLinkerProtocol.ReportLength];
                    int read = stream.ReadAsync(report, timeout.Token)
                        .AsTask().GetAwaiter().GetResult();

                    if (read == report.Length && parse(report) is { } result)
                        return result;
                }
            }
            catch (OperationCanceledException)
            {
                return null;
            }
        }

        private sealed class Pad
        {
            public string Name { get; set; } = DefaultName;
            public bool HasModel { get; set; }
            public int? Steps { get; set; }
            public bool IsCharging { get; set; }
            public bool IsWired { get; set; }
            public DateTime NextRead { get; set; }
        }
    }
}
