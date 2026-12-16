using PCInfo.Core.Metrics;

namespace PCInfo.Windows
{
    // 고정 드라이브의 용량. 드라이브 목록은 시작할 때 정해진다.
    public sealed class DiskSpaceProvider : ISensorProvider
    {
        public DiskSpaceProvider() : this(
            DriveInfo.GetDrives()
                .Where(d => d.DriveType == DriveType.Fixed)
                .Select(d => d.Name[..1]))
        {
        }

        internal DiskSpaceProvider(IEnumerable<string> letters)
        {
            Drives = letters.ToList();
            Metrics = Drives.SelectMany(d => new MetricDescriptor[]
            {
                new(Load(d), $"{d}: 사용률", MetricUnit.Percent, UsageSeverity.Of),
                new(Free(d), $"{d}: 남은 용량", MetricUnit.Bytes),
                new(Total(d), $"{d}: 전체 용량", MetricUnit.Bytes)
            }).ToList();
        }

        public static string Load(string drive) => $"disk.{drive}.load";
        public static string Free(string drive) => $"disk.{drive}.free";
        public static string Total(string drive) => $"disk.{drive}.total";

        // 드라이브 문자 목록 ("C", "D" ...)
        public IReadOnlyList<string> Drives { get; }

        public string Id => "disk.space";
        public TimeSpan DefaultInterval => TimeSpan.FromSeconds(60);
        public IReadOnlyList<MetricDescriptor> Metrics { get; }

        public void Sample(MetricWriter writer)
        {
            foreach (string drive in Drives)
            {
                try
                {
                    var info = new DriveInfo(drive);
                    double total = info.TotalSize;
                    double free = info.TotalFreeSpace;

                    writer.Set(Load(drive), total > 0 ? (total - free) / total * 100 : 0);
                    writer.Set(Free(drive), free);
                    writer.Set(Total(drive), total);
                }
                catch (Exception ex) when (
                    ex is IOException or UnauthorizedAccessException)
                {
                    // 분리되었거나 BitLocker로 잠긴 드라이브
                    writer.SetUnavailable(Load(drive));
                    writer.SetUnavailable(Free(drive));
                    writer.SetUnavailable(Total(drive));
                }
            }
        }
    }
}
