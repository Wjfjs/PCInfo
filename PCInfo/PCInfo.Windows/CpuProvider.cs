using System.ComponentModel;
using System.Runtime.InteropServices;
using PCInfo.Core.Metrics;

namespace PCInfo.Windows
{
    // 전체 CPU 사용률. 이전 조회 이후 CPU가 쉰 시간의 비율로 계산한다.
    public sealed class CpuProvider : ISensorProvider
    {
        public const string Load = "cpu.load";

        // 절전 등으로 오래 쉬었으면 그동안의 평균은 의미가 없으므로 새로 시작한다
        private const long MaxGapMs = 5000;

        private CpuTimes previous;
        private long previousTick;

        public CpuProvider()
        {
            previous = ReadTimes();
            previousTick = Environment.TickCount64;
        }

        public string Id => "cpu";
        public TimeSpan DefaultInterval => TimeSpan.FromSeconds(1);

        public IReadOnlyList<MetricDescriptor> Metrics { get; } =
        [
            new(Load, "CPU 사용률", MetricUnit.Percent, UsageSeverity.Of)
        ];

        public void Sample(MetricWriter writer)
        {
            CpuTimes current = ReadTimes();
            long tick = Environment.TickCount64;
            long gap = tick - previousTick;

            // 너무 짧은 구간은 측정 단위(약 16ms)보다 작아 부정확하다.
            // 기준값을 그대로 두고 다음 조회에서 계산한다.
            if (gap < 200)
                return;

            if (gap <= MaxGapMs &&
                CalculateLoad(previous, current) is { } load)
                writer.Set(Load, load);

            previous = current;
            previousTick = tick;
        }

        // 100ns 단위. Kernel에는 Idle이 포함되어 있다.
        internal readonly record struct CpuTimes(ulong Idle, ulong Kernel, ulong User);

        internal static double? CalculateLoad(CpuTimes from, CpuTimes to)
        {
            double total =
                ((double)to.Kernel - from.Kernel) + ((double)to.User - from.User);
            double idle = (double)to.Idle - from.Idle;

            return total > 0
                ? Math.Clamp((total - idle) / total * 100, 0, 100)
                : null;
        }

        private static CpuTimes ReadTimes()
        {
            if (!GetSystemTimes(out ulong idle, out ulong kernel, out ulong user))
                throw new Win32Exception();

            return new CpuTimes(idle, kernel, user);
        }

        // FILETIME은 32비트 두 개지만 리틀 엔디언에서 64비트 값과 배치가 같다
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetSystemTimes(
            out ulong idle, out ulong kernel, out ulong user);
    }

    internal static class UsageSeverity
    {
        public static Severity Of(double percent) => percent switch
        {
            >= 90 => Severity.Critical,
            >= 75 => Severity.Warning,
            _ => Severity.Normal
        };
    }
}
