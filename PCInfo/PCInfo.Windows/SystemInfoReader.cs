using System.Management;
using PCInfo.Core;

namespace PCInfo.Windows
{
    // PC 사양을 WMI로 읽는다. 느리므로 백그라운드에서 호출한다.
    public static class SystemInfoReader
    {
        private const string Unknown = "정보 없음";

        public static SystemInfo Read()
        {
            ulong.TryParse(
                GetValue("Win32_ComputerSystem", "TotalPhysicalMemory"),
                out ulong ramBytes);

            return new SystemInfo(
                GetValue("Win32_Processor", "Name"),
                ramBytes,
                GetValues("Win32_VideoController", "Name"),
                GetValue("Win32_OperatingSystem", "Caption"),
                GetValue("Win32_OperatingSystem", "Version"),
                ReadDisks());
        }

        private static List<DiskInfo> ReadDisks()
        {
            var disks = new List<DiskInfo>();

            using var searcher = new ManagementObjectSearcher(
                "SELECT DeviceID, Size, FreeSpace " +
                "FROM Win32_LogicalDisk WHERE DriveType=3");
            using var results = searcher.Get();

            foreach (ManagementObject disk in results)
            {
                using (disk)
                {
                    disks.Add(new DiskInfo(
                        Convert.ToString(disk["DeviceID"]) ?? "",
                        Convert.ToUInt64(disk["Size"]),
                        Convert.ToUInt64(disk["FreeSpace"])));
                }
            }

            return disks;
        }

        private static string GetValue(string className, string propertyName) =>
            GetValues(className, propertyName).FirstOrDefault(Unknown);

        private static List<string> GetValues(
            string className, string propertyName)
        {
            var values = new List<string>();

            using var searcher = new ManagementObjectSearcher(
                $"SELECT {propertyName} FROM {className}");
            using var results = searcher.Get();

            foreach (ManagementObject item in results)
            {
                using (item)
                {
                    string value = Convert.ToString(item[propertyName]) ?? "";

                    if (!string.IsNullOrWhiteSpace(value))
                        values.Add(value.Trim());
                }
            }

            return values;
        }
    }
}
