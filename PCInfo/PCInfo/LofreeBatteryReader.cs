using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PCInfo
{
    // Lofree Hypace 마우스의 배터리를 2.4GHz 동글(또는 유선 연결)에서 읽는다.
    // 명령 형식은 공식 웹 드라이버(www.lofree.tech)와 같으며,
    // 설정을 바꾸지 않는 조회 명령만 사용한다.
    internal static class LofreeBatteryReader
    {
        private const string DeviceName = "Lofree Hypace";

        // 케이블을 꽂으면 마우스가 동글과 다른 PID로 나타나므로
        // PID로 유선과 무선을 구분한다. 둘 다 있으면 유선이 우선이다.
        private const string WiredId = "VID_3554&PID_FB14";
        private const string DongleId = "VID_3554&PID_FB16";

        private const byte ReportId = 8;
        private const int ReportLength = 17;

        // 조회 명령
        private const byte CommandDeviceOnline = 3;
        private const byte CommandBatteryLevel = 4;

        // 전압(mV)별 잔량 표. 한 칸이 5%이다. (공식 웹 드라이버와 같은 값)
        private static readonly int[] VoltageTable =
        {
            3050, 3420, 3480, 3540, 3600, 3660, 3720, 3760, 3800, 3840, 3880,
            3920, 3940, 3960, 3980, 4000, 4020, 4040, 4060, 4080, 4110
        };

        // 배터리 값은 천천히 변하므로 연결 확인보다 드물게 읽는다
        private static readonly TimeSpan LevelInterval = TimeSpan.FromSeconds(30);

        // 마우스는 10초쯤 쓰지 않으면 절전에 들어가고, 동글만으로는 절전과
        // 전원 꺼짐을 구분할 수 없다. 마지막 응답 후 이 시간까지는 절전으로 본다.
        private static readonly TimeSpan SleepLimit = TimeSpan.FromMinutes(30);

        // 마지막으로 읽은 상태. Read는 한 번에 하나씩만 호출된다.
        private static int? lastLevel;
        private static bool lastCharging;
        private static ConnectionType lastConnection;
        private static DateTime lastLevelTime = DateTime.MinValue;
        private static DateTime lastOnlineTime = DateTime.MinValue;

        public static List<WirelessDevice> Read()
        {
            ConnectionType? found = null;

            foreach (string path in GetDevicePaths())
            {
                bool wired = path.Contains(
                    WiredId, StringComparison.OrdinalIgnoreCase);

                try
                {
                    using SafeFileHandle handle = CreateFileW(
                        path, GenericReadWrite, ShareReadWrite,
                        IntPtr.Zero, OpenExisting, FlagOverlapped, IntPtr.Zero);

                    if (handle.IsInvalid || !IsCommandInterface(handle))
                        continue;

                    found ??= wired
                        ? ConnectionType.Wired
                        : ConnectionType.Dongle;

                    using var stream = new FileStream(
                        handle, FileAccess.ReadWrite, 0, true);

                    // 동글은 마우스가 꺼져 있어도 보이므로 연결 여부를 확인
                    if (!wired &&
                        (Query(stream, CommandDeviceOnline) is not { } online ||
                         online[6] != 1))
                        continue;

                    ConnectionType connection = wired
                        ? ConnectionType.Wired
                        : ConnectionType.Dongle;

                    UpdateLevel(stream, connection);
                    lastOnlineTime = DateTime.UtcNow;

                    return [new WirelessDevice(
                        DeviceName, connection, lastLevel, true, lastCharging)];
                }
                catch (Exception ex) when (
                    ex is IOException or UnauthorizedAccessException)
                {
                    // 조회 도중 동글이 뽑힌 경우 등: 다음 장치를 확인
                }
            }

            if (found is not { } type)
                return [];

            // 유선 장치가 있으면 값을 못 읽어도 연결된 상태이다
            if (type == ConnectionType.Wired)
                return [new WirelessDevice(DeviceName, type, lastLevel, true)];

            bool sleeping = DateTime.UtcNow - lastOnlineTime < SleepLimit;

            return [new WirelessDevice(
                DeviceName, type, lastLevel, sleeping, IsSleeping: sleeping)];
        }

        // 필요할 때만 배터리 잔량을 다시 읽는다
        private static void UpdateLevel(
            FileStream stream, ConnectionType connection)
        {
            bool sameConnection = connection == lastConnection;

            if (sameConnection && lastLevel != null &&
                DateTime.UtcNow - lastLevelTime < LevelInterval)
                return;

            if (Query(stream, CommandBatteryLevel) is not { } battery)
                return;

            bool charging = battery[7] == 1;
            int voltage = (battery[8] << 8) | battery[9];

            int level = voltage > 0
                ? VoltageToLevel(voltage, charging)
                : Math.Min((int)battery[6], 100);

            // 전압은 계속 조금씩 흔들리므로 작은 차이는 무시한다
            if (lastLevel is not { } previous ||
                !sameConnection || charging != lastCharging ||
                Math.Abs(level - previous) >= 3)
                lastLevel = level;

            lastCharging = charging;
            lastConnection = connection;
            lastLevelTime = DateTime.UtcNow;
        }

        // 조회 명령을 보내고 응답을 받는다. 응답이 없거나 실패하면 null
        internal static byte[]? Query(FileStream stream, byte command)
        {
            var request = new byte[ReportLength];
            request[0] = ReportId;
            request[1] = command;
            request[^1] = Checksum(request);

            for (int attempt = 0; attempt < 3; attempt++)
            {
                using var timeout = new CancellationTokenSource(300);

                try
                {
                    stream.WriteAsync(request, timeout.Token)
                        .AsTask().GetAwaiter().GetResult();

                    while (true)
                    {
                        var response = new byte[ReportLength];

                        int read = stream.ReadAsync(response, timeout.Token)
                            .AsTask().GetAwaiter().GetResult();

                        // 다른 명령의 응답이나 상태 변경 알림은 건너뛴다
                        if (read != ReportLength ||
                            response[0] != ReportId ||
                            response[1] != command)
                            continue;

                        // 0이 아니면 실패 응답
                        if (response[2] == 0)
                            return response;

                        break;
                    }
                }
                catch (OperationCanceledException)
                {
                    // 시간 초과: 다시 시도
                }
            }

            return null;
        }

        // 보고서 ID를 포함한 전체 바이트의 합이 0x55가 되도록 하는 값
        private static byte Checksum(byte[] report) =>
            (byte)(0x55 - report.Take(ReportLength - 1).Sum(b => b));

        private static int VoltageToLevel(int voltage, bool charging)
        {
            if (voltage >= VoltageTable[^1])
                return charging ? 99 : 100;

            int upper = Array.FindIndex(VoltageTable, v => voltage < v);

            if (upper == 0)
                return 1;

            int low = VoltageTable[upper - 1];
            int high = VoltageTable[upper];

            double level =
                5.0 * (upper - 1) + 5.0 * (voltage - low) / (high - low);

            return Math.Max(1, (int)Math.Round(level));
        }

        // 명령을 주고받는 인터페이스인지 확인 (사용 페이지 FF02, 17바이트)
        internal static bool IsCommandInterface(SafeFileHandle handle)
        {
            if (!HidD_GetPreparsedData(handle, out IntPtr data))
                return false;

            try
            {
                // HIDP_CAPS: [1] UsagePage, [2] 입력 길이, [3] 출력 길이
                var caps = new ushort[32];

                return HidP_GetCaps(data, caps) == HidpStatusSuccess &&
                    caps[1] == 0xFF02 &&
                    caps[2] == ReportLength &&
                    caps[3] == ReportLength;
            }
            finally
            {
                HidD_FreePreparsedData(data);
            }
        }

        internal static IEnumerable<string> GetDevicePaths()
        {
            // GUID_DEVINTERFACE_HID
            var hidGuid = new Guid("4D1E55B2-F16F-11CF-88CB-001111000030");

            if (CM_Get_Device_Interface_List_SizeW(
                    out uint length, hidGuid, null, 0) != 0)
                return [];

            var buffer = new char[length];

            if (CM_Get_Device_Interface_ListW(
                    hidGuid, null, buffer, length, 0) != 0)
                return [];

            string[] paths = new string(buffer).Split(
                '\0', StringSplitOptions.RemoveEmptyEntries);

            return new[] { WiredId, DongleId }.SelectMany(id => paths.Where(
                p => p.Contains(id, StringComparison.OrdinalIgnoreCase)));
        }

        internal const uint GenericReadWrite = 0xC0000000;
        internal const uint ShareReadWrite = 3;
        internal const uint OpenExisting = 3;
        internal const uint FlagOverlapped = 0x40000000;
        private const int HidpStatusSuccess = 0x00110000;

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_Interface_List_SizeW(
            out uint length, in Guid classGuid, string? deviceId, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_Interface_ListW(
            in Guid classGuid, string? deviceId,
            [Out] char[] buffer, uint length, uint flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern SafeFileHandle CreateFileW(
            string path, uint access, uint share, IntPtr security,
            uint disposition, uint flags, IntPtr template);

        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetPreparsedData(
            SafeFileHandle handle, out IntPtr data);

        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_FreePreparsedData(IntPtr data);

        [DllImport("hid.dll")]
        private static extern int HidP_GetCaps(
            IntPtr data, [Out] ushort[] caps);
    }
}
