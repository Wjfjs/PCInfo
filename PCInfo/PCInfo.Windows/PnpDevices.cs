using System.Runtime.InteropServices;

namespace PCInfo.Windows
{
    // Windows의 장치 목록 조회
    internal static class PnpDevices
    {
        // 열거자(USB, BTHLE 등)에 속하고 지금 존재하는 장치의 ID 목록
        public static string[] GetPresentIds(string enumerator)
        {
            const uint flags = 0x1 | 0x100; // FILTER_ENUMERATOR | FILTER_PRESENT

            if (CM_Get_Device_ID_List_SizeW(out uint length, enumerator, flags) != 0)
                return [];

            var buffer = new char[length];

            if (CM_Get_Device_ID_ListW(enumerator, buffer, length, flags) != 0)
                return [];

            return new string(buffer).Split(
                '\0', StringSplitOptions.RemoveEmptyEntries);
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID_List_SizeW(
            out uint length, string filter, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID_ListW(
            string filter, [Out] char[] buffer, uint length, uint flags);
    }
}
