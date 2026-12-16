namespace PCInfo.Core.Metrics
{
    // 숫자 값을 만드는 쪽 (CPU, RAM 등).
    // Scheduler가 한 스레드에서 차례로 호출하므로 잠금이 필요 없고,
    // 대신 오래 걸리면 다른 항목도 늦어진다.
    public interface ISensorProvider
    {
        string Id { get; }
        IReadOnlyList<MetricDescriptor> Metrics { get; }
        TimeSpan DefaultInterval { get; }

        // 예외가 나면 이 공급자의 값만 "사용할 수 없음"이 되고 간격이 늘어난다
        void Sample(MetricWriter writer);
    }

    // 무선 기기를 찾는 쪽. 호출 방식은 ISensorProvider와 같다.
    public interface IDeviceProvider
    {
        string Id { get; }
        TimeSpan DefaultInterval { get; }

        // 기기가 없으면 빈 목록.
        // allowedIds는 표시하기로 고른 기기이며, null이면 모든 기기이다.
        // 여기에 없는 기기와는 통신하면 안 된다. 통신하지 않고 알 수 있는 기기는
        // 돌려줘도 되며, 중복을 합친 뒤에 걸러진다.
        IReadOnlyList<WirelessDevice> Read(IReadOnlySet<string>? allowedIds);
    }

    // 공급자가 읽은 값을 모은다. 쓰지 않은 항목은 이전 값이 유지된다.
    public sealed class MetricWriter
    {
        private readonly IReadOnlySet<string> allowed;
        private readonly Dictionary<string, double?> values = new();

        internal MetricWriter(IReadOnlySet<string> allowed) =>
            this.allowed = allowed;

        internal IReadOnlyDictionary<string, double?> Values => values;

        public void Set(string id, double value) => Write(id, value);

        // 값을 읽을 수 없음을 알린다
        public void SetUnavailable(string id) => Write(id, null);

        private void Write(string id, double? value)
        {
            if (!allowed.Contains(id))
                throw new ArgumentException(
                    $"공급자가 선언하지 않은 항목입니다: {id}", nameof(id));

            values[id] = value;
        }
    }
}
