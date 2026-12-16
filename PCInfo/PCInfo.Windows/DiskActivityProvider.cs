using PCInfo.Core.Metrics;

namespace PCInfo.Windows
{
    // 디스크가 일한 시간의 비율. 디스크가 여러 개면 가장 바쁜 것을 쓴다.
    public sealed class DiskActivityProvider : ISensorProvider
    {
        public const string Active = "disk.active";

        private PdhQuery? query;
        private nint idleCounter;

        public string Id => "disk.activity";
        public TimeSpan DefaultInterval => TimeSpan.FromSeconds(1);

        public IReadOnlyList<MetricDescriptor> Metrics { get; } =
        [
            new(Active, "디스크 활동률", MetricUnit.Percent, UsageSeverity.Of)
        ];

        public void Sample(MetricWriter writer)
        {
            try
            {
                if (query == null)
                {
                    query = new PdhQuery();
                    // "% Disk Time"은 100%를 넘을 수 있어 쉰 시간으로 계산한다
                    idleCounter = query.Add(@"\PhysicalDisk(*)\% Idle Time");
                }

                if (!query.Collect())
                    return;

                double? lowestIdle = null;

                query.Read(idleCounter, (name, idle) =>
                {
                    if (!name.SequenceEqual("_Total"))
                        lowestIdle = Math.Min(lowestIdle ?? double.MaxValue, idle);
                });

                if (lowestIdle is { } value)
                    writer.Set(Active, Math.Clamp(100 - value, 0, 100));
                else
                    writer.SetUnavailable(Active);
            }
            catch
            {
                query?.Dispose();
                query = null;
                throw;
            }
        }
    }
}
