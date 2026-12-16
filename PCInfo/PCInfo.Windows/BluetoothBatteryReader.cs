using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using PCInfo.Core;

namespace PCInfo.Windows
{
    // Windows가 장치 속성에 저장해 둔 블루투스 기기의 배터리 잔량을 읽는다.
    // (설정 > 장치 화면에 표시되는 값과 같은 속성)
    internal static partial class BluetoothBatteryReader
    {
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

        public static List<WirelessDevice> Read()
        {
            var names = new Dictionary<string, string>();
            var connected = new HashSet<string>();
            var levels = new Dictionary<string, int>();

            foreach (string id in Enumerators.SelectMany(GetDeviceIds))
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
                    n.Value,
                    ConnectionType.Bluetooth,
                    levels.TryGetValue(n.Key, out int level) ? level : null,
                    connected.Contains(n.Key)))
                // 연결도 안 되어 있고 배터리 값도 없는 기기는 표시할 내용이 없다
                .Where(d => d.IsConnected || d.Level != null)
                .OrderByDescending(d => d.IsConnected)
                .ThenBy(d => d.Name)
                .ToList();
        }

        // 지금 존재하는 장치의 ID 목록
        internal static string[] GetDeviceIds(string enumerator)
        {
            const uint flags = 0x1 | 0x100; // FILTER_ENUMERATOR | FILTER_PRESENT

            if (CM_Get_Device_ID_List_SizeW(
                    out uint length, enumerator, flags) != CrSuccess)
                return [];

            var buffer = new char[length];

            if (CM_Get_Device_ID_ListW(
                    enumerator, buffer, length, flags) != CrSuccess)
                return [];

            return new string(buffer).Split(
                '\0', StringSplitOptions.RemoveEmptyEntries);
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
        private static extern int CM_Get_Device_ID_List_SizeW(
            out uint length, string filter, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID_ListW(
            string filter, [Out] char[] buffer, uint length, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Locate_DevNodeW(
            out uint node, string deviceId, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_DevNode_PropertyW(
            uint node, in DevPropKey key, out uint type,
            [Out] byte[]? buffer, ref uint size, uint flags);
    }
}
