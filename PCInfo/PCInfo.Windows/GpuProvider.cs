using PCInfo.Core.Metrics;

namespace PCInfo.Windows
{
    // GPU 사용률과 전용 메모리. 제조사와 관계없이 Windows 성능 카운터로 읽는다.
    public sealed class GpuProvider : ISensorProvider
    {
        public const string Load = "gpu.load";
        public const string MemoryUsed = "gpu.memory.used";
        public const string MemoryTotal = "gpu.memory.total";

        private Session? session;

        public string Id => "gpu";
        public TimeSpan DefaultInterval => TimeSpan.FromSeconds(1);

        public IReadOnlyList<MetricDescriptor> Metrics { get; } =
        [
            new(Load, "GPU 사용률", MetricUnit.Percent, UsageSeverity.Of),
            new(MemoryUsed, "GPU 메모리 사용량", MetricUnit.Bytes),
            new(MemoryTotal, "GPU 메모리 전체 용량", MetricUnit.Bytes)
        ];

        public void Sample(MetricWriter writer)
        {
            try
            {
                session ??= new Session();
                session.Sample(writer);
            }
            catch
            {
                // 드라이버가 다시 시작되면 카드의 식별자가 바뀌므로 처음부터 다시 찾는다
                session?.Dispose();
                session = null;
                throw;
            }
        }

        private sealed class Session : IDisposable
        {
            private readonly GpuAdapter adapter;
            private readonly string instanceKey;
            private readonly GpuEngineLoad engines;
            private readonly PdhQuery query = new();
            private readonly nint engineCounter;
            private readonly nint memoryCounter;

            public Session()
            {
                try
                {
                    adapter = GpuAdapter.FindMain()
                        ?? throw new InvalidOperationException("GPU가 없습니다.");
                    instanceKey = adapter.InstanceKey;
                    engines = new GpuEngineLoad(instanceKey);
                    engineCounter = query.Add(@"\GPU Engine(*)\Utilization Percentage");
                    memoryCounter = query.Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
                }
                catch
                {
                    query.Dispose();
                    throw;
                }
            }

            public void Sample(MetricWriter writer)
            {
                if (!query.Collect())
                    return;

                engines.Reset();
                query.Read(engineCounter, engines.Add);

                double? used = null;
                query.Read(memoryCounter, (name, value) =>
                {
                    if (name.StartsWith(instanceKey, StringComparison.OrdinalIgnoreCase))
                        used = (used ?? 0) + value;
                });

                if (engines.Max is not { } load || used is not { } bytes)
                    throw new InvalidOperationException("GPU 카운터가 없습니다.");

                writer.Set(Load, load);
                writer.Set(MemoryUsed, bytes);
                writer.Set(MemoryTotal, adapter.DedicatedMemory);
            }

            public void Dispose() => query.Dispose();
        }
    }

    // 프로세스별, 엔진별(3D, 복사, 영상 등)로 나뉜 값을 사용률 하나로 만든다.
    // 작업 관리자처럼 엔진마다 프로세스 값을 더한 뒤 가장 큰 엔진을 고른다.
    internal sealed class GpuEngineLoad(string adapterKey)
    {
        private readonly Dictionary<string, double> loads =
            new(StringComparer.OrdinalIgnoreCase);

        public double? Max => loads.Count == 0
            ? null : Math.Clamp(loads.Values.Max(), 0, 100);

        public void Reset() => loads.Clear();

        // 예: pid_1234_luid_0x00000000_0x0000D3A5_phys_0_eng_0_engtype_3D
        public void Add(ReadOnlySpan<char> instance, double value)
        {
            int start = instance.IndexOf(adapterKey, StringComparison.OrdinalIgnoreCase);

            if (start < 0)
                return;

            var lookup = loads.GetAlternateLookup<ReadOnlySpan<char>>();
            ReadOnlySpan<char> engine = instance[start..];

            lookup.TryGetValue(engine, out double sum);
            lookup[engine] = sum + value;
        }
    }
}
