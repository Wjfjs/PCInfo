using System.Text.RegularExpressions;

namespace PCInfo
{
    // 무선 기기 한 대의 정보
    // (Level이 null이면 배터리 정보를 제공하지 않거나 아직 읽지 못한 기기)
    internal sealed record WirelessDevice(
        string Name,
        ConnectionType Connection,
        int? Level,
        bool IsConnected,
        bool IsCharging = false,
        bool IsSleeping = false);

    // 기기가 PC와 연결되는 방식
    internal enum ConnectionType
    {
        Wired,
        Dongle,
        Bluetooth
    }

    // 연결 방식별로 읽은 결과를 하나의 목록으로 합친다.
    internal static partial class WirelessDeviceMonitor
    {
        private const string XboxName = "Xbox Wireless Controller";

        // 케이블로 연결한 Xbox One / Series 컨트롤러.
        // 유선 전용인 Xbox 360 컨트롤러(028E)는 제외한다.
        [GeneratedRegex(
            @"^USB\\VID_045E&PID_(02D1|02DD|02E3|02EA|0B00|0B0A|0B12)\\",
            RegexOptions.IgnoreCase)]
        private static partial Regex WiredXboxRegex();

        public static List<WirelessDevice> Read()
        {
            List<WirelessDevice> devices = LofreeBatteryReader.Read();
            devices.AddRange(BluetoothBatteryReader.Read());

            int wiredXboxCount = BluetoothBatteryReader.GetDeviceIds("USB")
                .Count(id => WiredXboxRegex().IsMatch(id));

            for (int i = 0; i < wiredXboxCount; i++)
            {
                // 케이블을 꽂으면 블루투스 연결은 끊기므로, 끊긴 블루투스
                // 항목을 유선 항목으로 바꿔 같은 기기가 두 번 나오지 않게 한다
                int index = devices.FindIndex(d =>
                    !d.IsConnected &&
                    d.Connection == ConnectionType.Bluetooth &&
                    d.Name.StartsWith("Xbox", StringComparison.OrdinalIgnoreCase));

                // 유선일 때는 Windows가 배터리 잔량을 제공하지 않는다
                var wired = new WirelessDevice(
                    index >= 0 ? devices[index].Name : XboxName,
                    ConnectionType.Wired, null, true);

                if (index >= 0)
                    devices[index] = wired;
                else
                    devices.Add(wired);
            }

            return devices
                .OrderByDescending(d => d.IsConnected)
                .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}
