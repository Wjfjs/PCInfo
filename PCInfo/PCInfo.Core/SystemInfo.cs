namespace PCInfo.Core
{
    // 실행 중에 거의 바뀌지 않는 PC 사양
    public sealed record SystemInfo(
        string Cpu,
        IReadOnlyList<string> Gpus,
        string OsName,
        string OsVersion);
}
