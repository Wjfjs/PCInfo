using PCInfo.Core.Metrics;
using PCInfo.Windows;
using CpuTimes = PCInfo.Windows.CpuProvider.CpuTimes;

namespace PCInfo.Tests
{
    public class UsageProviderTests
    {
        // Kernel에는 Idle이 포함되어 있다
        [Theory]
        [InlineData(100, 100, 0, 0)]
        [InlineData(0, 40, 60, 100)]
        [InlineData(75, 80, 20, 25)]
        public void CpuLoad_IsShareOfNonIdleTime(
            ulong idle, ulong kernel, ulong user, double expected)
        {
            var from = new CpuTimes(1000, 2000, 3000);
            var to = new CpuTimes(1000 + idle, 2000 + kernel, 3000 + user);

            Assert.Equal(expected, CpuProvider.CalculateLoad(from, to));
        }

        [Fact]
        public void CpuLoad_WithoutElapsedTime_IsUnknown()
        {
            var times = new CpuTimes(1, 2, 3);

            Assert.Null(CpuProvider.CalculateLoad(times, times));
        }

        // 실제 Windows API 호출이 올바른 범위의 값을 주는지 확인
        [Fact]
        public void Memory_ReturnsConsistentValues()
        {
            var provider = new MemoryProvider();
            var writer = new MetricWriter(
                provider.Metrics.Select(m => m.Id).ToHashSet());

            provider.Sample(writer);

            double total = writer.Values[MemoryProvider.Total]!.Value;
            Assert.InRange(total, 1L << 30, 1L << 50);
            Assert.InRange(writer.Values[MemoryProvider.Used]!.Value, 1, total);
            Assert.InRange(writer.Values[MemoryProvider.Load]!.Value, 0, 100);
        }

        [Fact]
        public void Cpu_ReturnsPercentAfterMeasuring()
        {
            var provider = new CpuProvider();
            var writer = new MetricWriter(new HashSet<string> { CpuProvider.Load });

            Thread.Sleep(300);
            provider.Sample(writer);

            Assert.InRange(writer.Values[CpuProvider.Load]!.Value, 0, 100);
        }
    }
}
