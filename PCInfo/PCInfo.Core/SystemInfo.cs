namespace PCInfo.Core
{
    // 고정 드라이브 하나의 용량 (바이트)
    public sealed record DiskInfo(string Drive, ulong Size, ulong Free);

    // 실행 중에 거의 바뀌지 않는 PC 사양
    public sealed record SystemInfo(
        string Cpu,
        ulong RamBytes,
        IReadOnlyList<string> Gpus,
        string OsName,
        string OsVersion,
        IReadOnlyList<DiskInfo> Disks);
}
