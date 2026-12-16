using System.ComponentModel;
using System.Runtime.InteropServices;
using PCInfo.Core.Metrics;

namespace PCInfo.Windows
{
    // 물리 메모리 사용량
    public sealed class MemoryProvider : ISensorProvider
    {
        public const string Load = "ram.load";
        public const string Used = "ram.used";
        public const string Total = "ram.total";

        public string Id => "ram";
        public TimeSpan DefaultInterval => TimeSpan.FromSeconds(1);

        public IReadOnlyList<MetricDescriptor> Metrics { get; } =
        [
            new(Load, "RAM 사용률", MetricUnit.Percent, UsageSeverity.Of),
            new(Used, "RAM 사용량", MetricUnit.Bytes),
            new(Total, "RAM 전체 용량", MetricUnit.Bytes)
        ];

        public void Sample(MetricWriter writer)
        {
            var status = new MemoryStatus
            {
                Length = (uint)Marshal.SizeOf<MemoryStatus>()
            };

            if (!GlobalMemoryStatusEx(ref status))
                throw new Win32Exception();

            double used = status.TotalPhysical - status.AvailablePhysical;

            writer.Set(Load, used / status.TotalPhysical * 100);
            writer.Set(Used, used);
            writer.Set(Total, status.TotalPhysical);
        }

        // MEMORYSTATUSEX
        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus
        {
            public uint Length;
            public uint MemoryLoad;
            public ulong TotalPhysical;
            public ulong AvailablePhysical;
            public ulong TotalPageFile;
            public ulong AvailablePageFile;
            public ulong TotalVirtual;
            public ulong AvailableVirtual;
            public ulong AvailableExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    }
}
