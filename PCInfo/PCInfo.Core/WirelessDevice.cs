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
        bool IsSleeping = false)
    {
        // 유선으로 연결한 기기가 블루투스로도 등록될 수 있을 때,
        // 그 블루투스 이름의 앞부분. DeviceMerger가 중복을 없애는 데 쓴다.
        public string? BluetoothNamePrefix { get; init; }
    }

    // 기기가 PC와 연결되는 방식
    public enum ConnectionType
    {
        Wired,
        Dongle,
        Bluetooth
    }
}
