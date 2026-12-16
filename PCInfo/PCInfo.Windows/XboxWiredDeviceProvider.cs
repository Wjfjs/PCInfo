using System.Text.RegularExpressions;
using PCInfo.Core;
using PCInfo.Core.Metrics;

namespace PCInfo.Windows
{
    // 케이블로 연결한 Xbox One / Series 컨트롤러를 찾는다.
    // 유선일 때는 Windows가 배터리 잔량을 제공하지 않는다.
    public sealed partial class XboxWiredDeviceProvider : IDeviceProvider
    {
        // 유선 전용인 Xbox 360 컨트롤러(028E)는 제외한다
        [GeneratedRegex(
            @"^USB\\VID_045E&PID_(02D1|02DD|02E3|02EA|0B00|0B0A|0B12)\\(.+)$",
            RegexOptions.IgnoreCase)]
        private static partial Regex ControllerRegex();

        public string Id => "device.xbox";
        public TimeSpan DefaultInterval => TimeSpan.FromSeconds(1);

        // USB 목록만 보고 기기와 통신하지 않는다. 블루투스 항목과 합쳐지면
        // ID가 바뀌므로 여기서 거르지 않는다.
        public IReadOnlyList<WirelessDevice> Read(IReadOnlySet<string>? allowedIds) =>
            Parse(PnpDevices.GetPresentIds("USB"));

        internal static IReadOnlyList<WirelessDevice> Parse(
            IEnumerable<string> usbIds) =>
            usbIds
                .Select(id => ControllerRegex().Match(id))
                .Where(m => m.Success)
                .Select(m => new WirelessDevice(
                    "usb:" + $"045E:{m.Groups[1]}:{m.Groups[2]}".ToUpperInvariant(),
                    "Xbox Wireless Controller", ConnectionType.Wired, null, true)
                {
                    BluetoothNamePrefix = "Xbox"
                })
                .ToList();
    }
}
