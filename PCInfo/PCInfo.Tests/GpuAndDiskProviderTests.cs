using PCInfo.Core.Metrics;
using PCInfo.Windows;

namespace PCInfo.Tests
{
    public class GpuAndDiskProviderTests
    {
        private const string Luid = "luid_0x00000000_0x0000D3A5_";

        private static string Engine(int pid, string engine, string luid = Luid) =>
            $"pid_{pid}_{luid}phys_0_{engine}";

        private static MetricWriter WriterFor(ISensorProvider provider) =>
            new(provider.Metrics.Select(m => m.Id).ToHashSet());

        [Fact]
        public void InstanceKey_MatchesCounterInstanceName()
        {
            Assert.Equal(Luid, new GpuAdapter(0, 0, 0xD3A5).InstanceKey);
        }

        [Fact]
        public void GpuLoad_SumsProcessesPerEngineAndTakesBusiestEngine()
        {
            var load = new GpuEngineLoad(Luid);

            load.Add(Engine(1, "eng_0_engtype_3D"), 20);
            load.Add(Engine(2, "eng_0_engtype_3D"), 25);
            load.Add(Engine(1, "eng_5_engtype_VideoDecode"), 40);

            Assert.Equal(45, load.Max);
        }

        [Fact]
        public void GpuLoad_IgnoresOtherAdaptersAndIsCappedAt100()
        {
            var load = new GpuEngineLoad(Luid);

            load.Add(Engine(1, "eng_0_engtype_3D", "luid_0x00000000_0x00000001_"), 90);
            Assert.Null(load.Max);

            load.Add(Engine(1, "eng_0_engtype_3D", Luid.ToLowerInvariant()), 70);
            load.Add(Engine(2, "eng_0_engtype_3D"), 70);
            Assert.Equal(100, load.Max);

            load.Reset();
            Assert.Null(load.Max);
        }

        [Fact]
        public void DiskSpace_ReportsSystemDrive()
        {
            string drive = Environment.SystemDirectory[..1];
            var provider = new DiskSpaceProvider([drive]);
            MetricWriter writer = WriterFor(provider);

            provider.Sample(writer);

            double total = writer.Values[DiskSpaceProvider.Total(drive)]!.Value;
            Assert.InRange(writer.Values[DiskSpaceProvider.Free(drive)]!.Value, 0, total);
            Assert.InRange(writer.Values[DiskSpaceProvider.Load(drive)]!.Value, 0, 100);
        }

        // 빠진 드라이브 하나 때문에 다른 드라이브까지 안 보이면 안 된다
        [Fact]
        public void DiskSpace_MissingDriveDoesNotAffectOthers()
        {
            string drive = Environment.SystemDirectory[..1];
            string missing = Enumerable.Range('A', 26).Select(c => ((char)c).ToString())
                .Last(c => !Directory.Exists(c + @":\"));
            var provider = new DiskSpaceProvider([missing, drive]);
            MetricWriter writer = WriterFor(provider);

            provider.Sample(writer);

            Assert.Null(writer.Values[DiskSpaceProvider.Free(missing)]);
            Assert.NotNull(writer.Values[DiskSpaceProvider.Free(drive)]);
        }

        // 설정 창(M3)은 이 목록으로 항목을 자동으로 만든다
        [Fact]
        public void Scheduler_ListsEveryMetricWithNameAndUniqueId()
        {
            using var scheduler = new Scheduler(
                new MetricStore(),
                [
                    new CpuProvider(), new MemoryProvider(), new GpuProvider(),
                    new GpuTemperatureProvider(), new DiskSpaceProvider(["C", "D"]),
                    new DiskActivityProvider()
                ],
                []);

            string[] ids = scheduler.Metrics.Select(m => m.Id).ToArray();

            Assert.Contains("gpu.load", ids);
            Assert.Contains("gpu.temp", ids);
            Assert.Contains("disk.D.free", ids);
            Assert.Contains("disk.active", ids);
            Assert.All(scheduler.Metrics, m => Assert.NotEmpty(m.DisplayName));
        }
    }
}
