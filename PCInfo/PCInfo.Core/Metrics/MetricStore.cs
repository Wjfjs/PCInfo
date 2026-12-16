namespace PCInfo.Core.Metrics
{
    // 한 시점의 모든 값. 만들어진 뒤에는 바뀌지 않아 어느 스레드에서나 읽을 수 있다.
    public sealed record MetricSnapshot(
        // 아직 읽지 않은 항목은 없고, 읽지 못한 항목은 null이다
        IReadOnlyDictionary<string, double?> Values,
        // 아직 읽지 않았으면 null
        IReadOnlyList<WirelessDevice>? Devices)
    {
        public static readonly MetricSnapshot Empty =
            new(new Dictionary<string, double?>(), null);
    }

    // 최신 값을 보관하고 바뀌면 알린다.
    public sealed class MetricStore
    {
        // 공급자별 기기 목록. Apply를 호출하는 스레드만 사용한다.
        private readonly SortedDictionary<string, IReadOnlyList<WirelessDevice>>
            devicesByProvider = new(StringComparer.Ordinal);

        private volatile MetricSnapshot current = MetricSnapshot.Empty;

        public MetricSnapshot Current => current;

        // 값이 하나라도 바뀌면 한 번 발생한다.
        // Scheduler의 스레드에서 호출되므로 화면은 자기 스레드로 옮겨 처리해야 한다.
        public event Action? Changed;

        internal void Apply(StoreUpdate update)
        {
            MetricSnapshot previous = current;

            var values = new Dictionary<string, double?>(previous.Values);

            foreach (string id in update.RemovedMetrics)
                values.Remove(id);

            foreach ((string id, double? value) in update.Metrics)
                values[id] = value;

            foreach ((string id, IReadOnlyList<WirelessDevice>? devices) in update.Devices)
            {
                if (devices == null)
                    devicesByProvider.Remove(id);
                else
                    devicesByProvider[id] = devices;
            }

            IReadOnlyList<WirelessDevice>? merged = previous.Devices;

            if (update.ClearDevices)
            {
                devicesByProvider.Clear();
                merged = null;
            }
            else if (update.Devices.Count > 0)
            {
                merged = DeviceMerger.Merge(
                    devicesByProvider.Values.SelectMany(d => d),
                    update.AllowedDeviceIds);

                // 같은 내용이면 이전 목록을 그대로 써서 화면이 쉽게 비교하게 한다
                if (previous.Devices != null && merged.SequenceEqual(previous.Devices))
                    merged = previous.Devices;
            }

            if (ReferenceEquals(merged, previous.Devices) &&
                SameValues(values, previous.Values))
                return;

            current = new MetricSnapshot(values, merged);
            Changed?.Invoke();
        }

        private static bool SameValues(
            Dictionary<string, double?> left,
            IReadOnlyDictionary<string, double?> right) =>
            left.Count == right.Count && left.All(pair =>
                right.TryGetValue(pair.Key, out double? value) &&
                Nullable.Equals(pair.Value, value));
    }

    // 한 번에 반영할 변경 묶음
    internal sealed class StoreUpdate
    {
        public HashSet<string> RemovedMetrics { get; } = new();
        public Dictionary<string, double?> Metrics { get; } = new();

        // 공급자 ID별 목록. null이면 그 공급자의 기기를 뺀다
        public Dictionary<string, IReadOnlyList<WirelessDevice>?> Devices { get; } = new();

        // 표시하기로 고른 기기. null이면 모두
        public IReadOnlySet<string>? AllowedDeviceIds { get; set; }

        // 기기를 더 이상 표시하지 않음
        public bool ClearDevices { get; set; }
    }
}
