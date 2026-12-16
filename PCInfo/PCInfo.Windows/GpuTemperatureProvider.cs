using System.Runtime.InteropServices;
using PCInfo.Core.Metrics;

namespace PCInfo.Windows
{
    // GPU 온도. 작업 관리자와 같은 Windows 그래픽 커널 정보를 읽는다.
    // 드라이버가 온도를 알려주지 않으면(내장 그래픽 등) 값이 없다.
    public sealed class GpuTemperatureProvider : ISensorProvider
    {
        public const string Temperature = "gpu.temp";

        private const int AdapterPerfData = 62; // KMTQAITYPE_ADAPTERPERFDATA

        private GpuAdapter? adapter;

        public string Id => "gpu.temperature";
        public TimeSpan DefaultInterval => TimeSpan.FromSeconds(2);

        public IReadOnlyList<MetricDescriptor> Metrics { get; } =
        [
            new(Temperature, "GPU 온도", MetricUnit.Celsius, celsius => celsius switch
            {
                >= 90 => Severity.Critical,
                >= 83 => Severity.Warning,
                _ => Severity.Normal
            })
        ];

        public void Sample(MetricWriter writer)
        {
            adapter ??= GpuAdapter.FindMain();

            if (adapter == null)
            {
                writer.SetUnavailable(Temperature);
                return;
            }

            var open = new OpenAdapter
            {
                LuidLow = adapter.LuidLow,
                LuidHigh = adapter.LuidHigh
            };

            int status = D3DKMTOpenAdapterFromLuid(ref open);

            if (status < 0)
            {
                // 드라이버가 다시 시작되면 식별자가 바뀌므로 다음에 다시 찾는다
                adapter = null;
                throw new InvalidOperationException($"GPU 열기 오류 0x{status:X8}");
            }

            try
            {
                if (Query(open.Adapter) is { } celsius)
                    writer.Set(Temperature, celsius);
                else
                    writer.SetUnavailable(Temperature);
            }
            finally
            {
                var close = new CloseAdapter { Adapter = open.Adapter };
                _ = D3DKMTCloseAdapter(ref close);
            }
        }

        private static unsafe double? Query(uint handle)
        {
            PerfData data = default;

            var query = new QueryAdapterInfo
            {
                Adapter = handle,
                Type = AdapterPerfData,
                Data = &data,
                Size = (uint)sizeof(PerfData)
            };

            // 이 정보를 지원하지 않는 드라이버는 오류나 0을 돌려준다
            return D3DKMTQueryAdapterInfo(ref query) >= 0 && data.Temperature > 0
                ? data.Temperature / 10.0
                : null;
        }

        // D3DKMT_OPENADAPTERFROMLUID
        [StructLayout(LayoutKind.Sequential)]
        private struct OpenAdapter
        {
            public uint LuidLow;
            public int LuidHigh;
            public uint Adapter;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CloseAdapter
        {
            public uint Adapter;
        }

        // D3DKMT_QUERYADAPTERINFO
        [StructLayout(LayoutKind.Sequential)]
        private unsafe struct QueryAdapterInfo
        {
            public uint Adapter;
            public int Type;
            public void* Data;
            public uint Size;
        }

        // D3DKMT_ADAPTER_PERFDATA
        [StructLayout(LayoutKind.Sequential)]
        private struct PerfData
        {
            public uint PhysicalAdapterIndex;
            public ulong MemoryFrequency;
            public ulong MaxMemoryFrequency;
            public ulong MaxMemoryFrequencyOC;
            public ulong MemoryBandwidth;
            public ulong PcieBandwidth;
            public uint FanRpm;
            public uint Power;
            public uint Temperature; // 0.1°C 단위
            public byte PowerStateOverride;
        }

        [DllImport("gdi32.dll")]
        private static extern int D3DKMTOpenAdapterFromLuid(ref OpenAdapter open);

        [DllImport("gdi32.dll")]
        private static extern int D3DKMTCloseAdapter(ref CloseAdapter close);

        [DllImport("gdi32.dll")]
        private static extern int D3DKMTQueryAdapterInfo(ref QueryAdapterInfo query);
    }
}
