namespace PCInfo.Core.Metrics
{
    public enum MetricUnit
    {
        Percent,
        Celsius,
        Bytes
    }

    public enum Severity
    {
        Normal,
        Warning,
        Critical
    }

    // 화면에 쓸 수 있는 항목 한 종류
    public sealed record MetricDescriptor(
        string Id,
        string DisplayName,
        MetricUnit Unit,
        Func<double, Severity>? Severity = null);
}
