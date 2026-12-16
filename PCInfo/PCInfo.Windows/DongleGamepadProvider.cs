using System.Text.RegularExpressions;
using PCInfo.Core;
using PCInfo.Core.Metrics;

namespace PCInfo.Windows
{
    // 전용 2.4GHz 동글로 연결한 게임 패드를 찾는다.
    // 이 동글들은 Windows에 유선 Xbox 360 컨트롤러로 나타나므로 VID와 PID로 구분한다.
    // 배터리를 읽는 방법은 공개되어 있지 않고, XInput은 항상 "유선"이라고만 답한다.
    public sealed partial class DongleGamepadProvider : IDeviceProvider
    {
        // 패드가 꺼지면 USB 목록에서 사라지는 것을 확인한 동글만 넣는다.
        // 꺼져도 남아 있는 동글을 넣으면 항상 "연결됨"으로 나온다.
        private static readonly Dictionary<string, string> Names = new()
        {
            // USB 이름이 "Controller"뿐이라 모델을 알 수 없다
            ["413D:2131"] = "게임 패드"
        };

        // 기능별 하위 장치(&MI_00, &IG_00)는 제외한다
        [GeneratedRegex(
            @"^USB\\VID_([0-9A-F]{4})&PID_([0-9A-F]{4})\\(.+)$",
            RegexOptions.IgnoreCase)]
        private static partial Regex DeviceRegex();

        public string Id => "device.gamepad";
        public TimeSpan DefaultInterval => TimeSpan.FromSeconds(1);

        // USB 목록만 보고 기기와 통신하지 않는다
        public IReadOnlyList<WirelessDevice> Read(IReadOnlySet<string>? allowedIds) =>
            Parse(PnpDevices.GetPresentIds("USB"))
                .Where(d => allowedIds?.Contains(d.Id) ?? true)
                .ToList();

        internal static IReadOnlyList<WirelessDevice> Parse(
            IEnumerable<string> usbIds) =>
            usbIds
                .Select(id => DeviceRegex().Match(id))
                .Where(m => m.Success)
                .Select(m => (
                    Model: $"{m.Groups[1]}:{m.Groups[2]}".ToUpperInvariant(),
                    Instance: m.Groups[3].Value.ToUpperInvariant()))
                .Where(d => Names.ContainsKey(d.Model))
                .GroupBy(d => d.Model)
                .SelectMany(group => group
                    .OrderBy(d => d.Instance, StringComparer.Ordinal)
                    .Select((d, i) => new WirelessDevice(
                        // 인스턴스는 꽂은 포트에 따라 바뀌므로 두 번째 동글부터만 붙인다
                        $"usb:{d.Model}" + (i == 0 ? "" : $":{d.Instance}"),
                        Names[d.Model], ConnectionType.Dongle, null, true)))
                .ToList();
    }
}
