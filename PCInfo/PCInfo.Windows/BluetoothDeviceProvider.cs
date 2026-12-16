using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using PCInfo.Core;
using PCInfo.Core.Metrics;

namespace PCInfo.Windows
{
    // Windows가 장치 속성에 저장해 둔 블루투스 기기의 배터리 잔량을 읽는다.
    // (설정 > 장치 화면에 표시되는 값과 같은 속성)
    public sealed partial class BluetoothDeviceProvider : IDeviceProvider
    {
        public string Id => "device.bluetooth";
        public TimeSpan DefaultInterval => TimeSpan.FromSeconds(1);

        // BTHENUM: 일반 블루투스, BTHLE/BTHLEDEVICE: 저전력 블루투스(BLE)
        private static readonly string[] Enumerators =
            { "BTHENUM", "BTHLE", "BTHLEDEVICE" };

        // DEVPKEY_NAME
        private static readonly DevPropKey NameKey =
            new(new Guid("B725F130-47EF-101A-A5F1-02608C9EEBAC"), 10);

        // DEVPKEY_Bluetooth_Battery (0~100)
        private static readonly DevPropKey BatteryKey =
            new(new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), 2);

        // DEVPKEY_Device_IsConnected
        private static readonly DevPropKey IsConnectedKey =
            new(new Guid("83DA6326-97A6-4088-9453-A1923F573B29"), 15);

        // 기기 본체 노드: BTHENUM\DEV_<주소>\..., BTHLE\DEV_<주소>\...
        [GeneratedRegex(@"^BTH(?:ENUM|LE)\\DEV_([0-9A-F]{12})\\", RegexOptions.IgnoreCase)]
        private static partial Regex DeviceNodeRegex();

        // 서비스 노드: ...&<주소>_C00000000 (일반), ..._<주소>\... (BLE)
        [GeneratedRegex(@"[&_]([0-9A-F]{12})(?:_C[0-9A-F]{8}$|\\)", RegexOptions.IgnoreCase)]
        private static partial Regex ServiceNodeRegex();

        private const string IdPrefix = "bt:";

        // 기기와 통신하지 않고 Windows가 저장한 값만 읽으므로, 고르지 않은 기기도
        // 돌려준다. 유선 Xbox와 정확히 합치려면 전체 목록이 필요하다.
        public IReadOnlyList<WirelessDevice> Read(IReadOnlySet<string>? allowedIds)
        {
            if (allowedIds != null && !allowedIds.Any(id => id.StartsWith(IdPrefix)))
                return [];

            var names = new Dictionary<string, string>();
            var connected = new HashSet<string>();
            var levels = new Dictionary<string, int>();

            foreach (string id in Enumerators.SelectMany(PnpDevices.GetPresentIds))
            {
                Match deviceMatch = DeviceNodeRegex().Match(id);
                Match match = deviceMatch.Success
                    ? deviceMatch
                    : ServiceNodeRegex().Match(id);

                if (!match.Success ||
                    CM_Locate_DevNodeW(out uint node, id, 0) != CrSuccess)
                    continue;

                string address = match.Groups[1].Value.ToUpperInvariant();

                // 헤드셋은 본체가 아닌 핸즈프리 서비스 노드에 배터리 값이 있다
                if (GetProperty(node, BatteryKey) is [<= 100 and var level])
                    levels[address] = level;

                if (!deviceMatch.Success)
                    continue;

                if (GetProperty(node, NameKey) is { } name)
                    names[address] = Encoding.Unicode.GetString(name).TrimEnd('\0');

                // DEVPROP_BOOLEAN: 참이면 0이 아닌 값
                if (GetProperty(node, IsConnectedKey) is [not 0])
                    connected.Add(address);
            }

            return names
                .Select(n => new WirelessDevice(
                    IdPrefix + n.Key,
                    n.Value,
                    ConnectionType.Bluetooth,
                    levels.TryGetValue(n.Key, out int level) ? level : null,
                    connected.Contains(n.Key)))
                // 연결도 안 되어 있고 배터리 값도 없는 기기는 표시할 내용이 없다
                .Where(d => d.IsConnected || d.Level != null)
                .ToList();
        }

        private static byte[]? GetProperty(uint node, DevPropKey key)
        {
            uint size = 0;

            if (CM_Get_DevNode_PropertyW(
                    node, key, out _, null, ref size, 0) != CrBufferSmall)
                return null;

            var buffer = new byte[size];

            return CM_Get_DevNode_PropertyW(
                node, key, out _, buffer, ref size, 0) == CrSuccess
                ? buffer
                : null;
        }

        private const int CrSuccess = 0;
        private const int CrBufferSmall = 26;

        [StructLayout(LayoutKind.Sequential)]
        private readonly record struct DevPropKey(Guid FormatId, uint PropertyId);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Locate_DevNodeW(
            out uint node, string deviceId, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_DevNode_PropertyW(
            uint node, in DevPropKey key, out uint type,
            [Out] byte[]? buffer, ref uint size, uint flags);
    }
}
