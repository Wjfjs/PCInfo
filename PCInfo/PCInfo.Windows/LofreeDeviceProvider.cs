using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using PCInfo.Core;
using PCInfo.Core.Logging;
using PCInfo.Core.Metrics;

namespace PCInfo.Windows
{
    // Lofree Hypace 마우스의 배터리를 2.4GHz 동글(또는 유선 연결)에서 읽는다.
    // 보고서의 형식은 LofreeProtocol이 맡는다.
    public sealed class LofreeDeviceProvider : IDeviceProvider
    {
        public string Id => "device.lofree";
        public TimeSpan DefaultInterval => TimeSpan.FromSeconds(1);

        private const string DeviceName = "Lofree Hypace";

        // 케이블을 꽂으면 PID가 바뀌지만 같은 마우스이므로 동글의 ID로 통일한다
        internal const string DeviceId = "usb:3554:FB16";

        // 케이블을 꽂으면 마우스가 동글과 다른 PID로 나타나므로
        // PID로 유선과 무선을 구분한다. 둘 다 있으면 유선이 우선이다.
        private const string WiredId = "VID_3554&PID_FB14";
        private const string DongleId = "VID_3554&PID_FB16";

        // 배터리 값은 천천히 변하므로 연결 확인보다 드물게 읽는다
        private static readonly TimeSpan LevelInterval = TimeSpan.FromSeconds(30);

        // 마우스는 10초쯤 쓰지 않으면 절전에 들어가고, 동글만으로는 절전과
        // 전원 꺼짐을 구분할 수 없다. 마지막 응답 후 이 시간까지는 절전으로 본다.
        private static readonly TimeSpan SleepLimit = TimeSpan.FromMinutes(30);

        // 마지막으로 읽은 상태
        private int? lastLevel;
        private bool lastCharging;
        private ConnectionType lastConnection;
        private DateTime lastLevelTime = DateTime.MinValue;
        private DateTime lastOnlineTime = DateTime.MinValue;

        public IReadOnlyList<WirelessDevice> Read(IReadOnlySet<string>? allowedIds)
        {
            // 고르지 않았으면 장치를 열지도 않는다
            if (allowedIds?.Contains(DeviceId) == false)
                return [];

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
                        (Query(stream, LofreeCommand.DeviceOnline) is not { } online ||
                         !LofreeProtocol.ParseOnline(online)))
                        continue;

                    ConnectionType connection = wired
                        ? ConnectionType.Wired
                        : ConnectionType.Dongle;

                    UpdateLevel(stream, connection);
                    lastOnlineTime = DateTime.UtcNow;

                    return [new WirelessDevice(
                        DeviceId, DeviceName, connection, lastLevel, true, lastCharging)];
                }
                catch (Exception ex) when (
                    ex is IOException or UnauthorizedAccessException)
                {
                    // 조회 도중 동글이 뽑힌 경우 등: 다음 장치를 확인
                    Log.Warn("Lofree 기기를 조회하지 못했습니다.", ex);
                }
            }

            if (found is not { } type)
                return [];

            // 유선 장치가 있으면 값을 못 읽어도 연결된 상태이다
            if (type == ConnectionType.Wired)
                return [new WirelessDevice(DeviceId, DeviceName, type, lastLevel, true)];

            bool sleeping = DateTime.UtcNow - lastOnlineTime < SleepLimit;

            return [new WirelessDevice(
                DeviceId, DeviceName, type, lastLevel, sleeping, IsSleeping: sleeping)];
        }

        // 필요할 때만 배터리 잔량을 다시 읽는다
        private void UpdateLevel(
            FileStream stream, ConnectionType connection)
        {
            bool sameConnection = connection == lastConnection;

            if (sameConnection && lastLevel != null &&
                DateTime.UtcNow - lastLevelTime < LevelInterval)
                return;

            if (Query(stream, LofreeCommand.BatteryLevel) is not { } response)
                return;

            (int level, bool charging) = LofreeProtocol.ParseBattery(response);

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
        private static byte[]? Query(
            FileStream stream, LofreeCommand command)
        {
            byte[] request = LofreeProtocol.BuildRequest(command);

            for (int attempt = 0; attempt < 3; attempt++)
            {
                using var timeout = new CancellationTokenSource(300);

                try
                {
                    stream.WriteAsync(request, timeout.Token)
                        .AsTask().GetAwaiter().GetResult();

                    while (true)
                    {
                        var response = new byte[LofreeProtocol.ReportLength];

                        int read = stream.ReadAsync(response, timeout.Token)
                            .AsTask().GetAwaiter().GetResult();

                        // 다른 명령의 응답이나 상태 변경 알림은 건너뛴다
                        if (!LofreeProtocol.IsResponseTo(
                                response.AsSpan(0, read), command))
                            continue;

                        if (LofreeProtocol.IsSuccess(response))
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

        // 명령을 주고받는 인터페이스인지 확인 (사용 페이지 FF02, 17바이트)
        private static bool IsCommandInterface(SafeFileHandle handle)
        {
            if (!HidD_GetPreparsedData(handle, out IntPtr data))
                return false;

            try
            {
                // HIDP_CAPS: [1] UsagePage, [2] 입력 길이, [3] 출력 길이
                var caps = new ushort[32];

                return HidP_GetCaps(data, caps) == HidpStatusSuccess &&
                    caps[1] == 0xFF02 &&
                    caps[2] == LofreeProtocol.ReportLength &&
                    caps[3] == LofreeProtocol.ReportLength;
            }
            finally
            {
                HidD_FreePreparsedData(data);
            }
        }

        private static IEnumerable<string> GetDevicePaths()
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

        private const uint GenericReadWrite = 0xC0000000;
        private const uint ShareReadWrite = 3;
        private const uint OpenExisting = 3;
        private const uint FlagOverlapped = 0x40000000;
        private const int HidpStatusSuccess = 0x00110000;

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_Interface_List_SizeW(
            out uint length, in Guid classGuid, string? deviceId, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_Interface_ListW(
            in Guid classGuid, string? deviceId,
            [Out] char[] buffer, uint length, uint flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(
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
