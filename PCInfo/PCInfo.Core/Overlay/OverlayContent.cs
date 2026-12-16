using PCInfo.Core.Metrics;
using PCInfo.Core.Settings;

namespace PCInfo.Core.Overlay
{
    // 오버레이의 한 줄. 값이 같으면 다시 그리지 않도록 값으로 비교한다.
    public sealed record OverlayRow(
        string Label,
        string Value,
        double? Percent = null,
        Severity Severity = Severity.Normal,
        // 연결이 끊긴 기기처럼 흐리게 표시할 줄
        bool IsMuted = false,
        // 무선 기기의 줄이면 그 기기의 ID
        string? DeviceId = null);

    // 설정과 최신 값으로 오버레이에 표시할 내용을 만든다
    public static class OverlayContent
    {
        // 무선 기기 목록을 뜻하는 항목 ID
        public const string Devices = "devices";

        private const string NoValue = "—";
        private const int LowBattery = 20;

        public static IReadOnlyList<OverlayRow> Build(
            OverlaySettings settings, MetricSnapshot snapshot,
            IReadOnlyDictionary<string, MetricDescriptor> metrics)
        {
            var rows = new List<OverlayRow>();

            foreach (string id in settings.Metrics)
            {
                if (id == Devices)
                    rows.AddRange((snapshot.Devices ?? [])
                        .Where(settings.Devices.Shows)
                        .Select(CreateDeviceRow));

                // 빠진 드라이브처럼 지금 없는 항목은 건너뛴다
                else if (metrics.TryGetValue(id, out MetricDescriptor? metric))
                    rows.Add(CreateMetricRow(
                        metric, snapshot.Values.GetValueOrDefault(id)));
            }

            return rows;
        }

        private static OverlayRow CreateMetricRow(MetricDescriptor metric, double? value) =>
            value is not { } number
                ? new OverlayRow(metric.DisplayName, NoValue)
                : new OverlayRow(
                    metric.DisplayName,
                    metric.Unit switch
                    {
                        MetricUnit.Percent => $"{number:F0}%",
                        MetricUnit.Celsius => $"{number:F0}°C",
                        _ => ByteFormat.Format((ulong)Math.Max(0, number))
                    },
                    // 표시되는 숫자가 같으면 막대도 같게 해 불필요하게 그리지 않는다
                    metric.Unit == MetricUnit.Percent ? Math.Round(number) : null,
                    metric.Severity?.Invoke(number) ?? Severity.Normal);

        private static OverlayRow CreateDeviceRow(WirelessDevice device)
        {
            string value = device.Level is { } level
                ? device.IsCharging ? $"{level}% 충전 중" : $"{level}%"
                : !device.IsConnected ? "연결 안 됨"
                : device.Connection == ConnectionType.Wired ? "유선"
                : "연결됨";

            bool low = device.IsConnected && !device.IsCharging &&
                device.Level <= LowBattery;

            return new OverlayRow(
                device.Name, value, device.Level,
                low ? Severity.Critical : Severity.Normal,
                IsMuted: !device.IsConnected, DeviceId: device.Id);
        }
    }
}
