using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PCInfo.Windows
{
    // HID 장치 찾기와 열기
    internal static class HidDevices
    {
        // 지금 연결된 모든 HID 인터페이스의 경로
        public static string[] GetPaths()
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

            return new string(buffer).Split(
                '\0', StringSplitOptions.RemoveEmptyEntries);
        }

        // 사용 페이지와 입출력 길이가 모두 맞는 인터페이스만 연다. 아니면 null
        public static FileStream? Open(string path, ushort usagePage, int reportLength)
        {
            SafeFileHandle handle = CreateFileW(
                path, GenericReadWrite, ShareReadWrite,
                IntPtr.Zero, OpenExisting, FlagOverlapped, IntPtr.Zero);

            if (handle.IsInvalid || !Matches(handle, usagePage, reportLength))
            {
                handle.Dispose();
                return null;
            }

            return new FileStream(handle, FileAccess.ReadWrite, 0, true);
        }

        private static bool Matches(
            SafeFileHandle handle, ushort usagePage, int reportLength)
        {
            if (!HidD_GetPreparsedData(handle, out IntPtr data))
                return false;

            try
            {
                // HIDP_CAPS: [1] UsagePage, [2] 입력 길이, [3] 출력 길이
                var caps = new ushort[32];

                return HidP_GetCaps(data, caps) == HidpStatusSuccess &&
                    caps[1] == usagePage &&
                    caps[2] == reportLength &&
                    caps[3] == reportLength;
            }
            finally
            {
                HidD_FreePreparsedData(data);
            }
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
