namespace PCInfo.Core
{
    // 무선 기기 한 대의 정보
    // (Level이 null이면 배터리 정보를 제공하지 않거나 아직 읽지 못한 기기)
    public sealed record WirelessDevice(
        string Name,
        ConnectionType Connection,
        int? Level,
        bool IsConnected,
        bool IsCharging = false,
        bool IsSleeping = false);

    // 기기가 PC와 연결되는 방식
    public enum ConnectionType
    {
        Wired,
        Dongle,
        Bluetooth
    }
}
