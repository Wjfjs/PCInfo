using System.Diagnostics;

namespace PCInfo.Windows
{
    // CPU 사용률과 사용 가능한 RAM을 성능 카운터로 읽는다.
    public sealed class UsageReader : IDisposable
    {
        private readonly PerformanceCounter cpuCounter;
        private readonly PerformanceCounter availableMemoryCounter;

        // 성능 카운터를 쓸 수 없는 PC에서는 예외가 발생한다
        public UsageReader()
        {
            // 전체 CPU 사용률
            cpuCounter = new PerformanceCounter(
                "Processor", "% Processor Time", "_Total");

            try
            {
                // 사용 가능한 메모리
                availableMemoryCounter = new PerformanceCounter(
                    "Memory", "Available MBytes");

                // 첫 번째 측정값은 기준값이므로 버림
                cpuCounter.NextValue();
            }
            catch
            {
                cpuCounter.Dispose();
                availableMemoryCounter?.Dispose();
                throw;
            }
        }

        public double ReadCpuPercent() =>
            Math.Clamp(cpuCounter.NextValue(), 0, 100);

        public double ReadAvailableMemoryMB() =>
            availableMemoryCounter.NextValue();

        public void Dispose()
        {
            cpuCounter.Dispose();
            availableMemoryCounter.Dispose();
        }
    }
}
