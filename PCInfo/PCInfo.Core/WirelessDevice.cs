namespace PCInfo.Core
{
    // 무선 기기 한 대의 정보.
    // Id는 이름이나 연결 상태가 바뀌어도 같은 값이며, 표시할 기기를 고를 때 쓴다.
    // (블루투스 "bt:<주소>", USB "usb:<VID>:<PID>[:<장치 인스턴스>]")
    // (Level이 null이면 배터리 정보를 제공하지 않거나 아직 읽지 못한 기기)
    public sealed record WirelessDevice(
        string Id,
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

        // 이 값 이하이면 충전이 필요한 것으로 본다.
        // 잔량을 거칠게 알려주는 기기는 가장 낮은 단계의 값으로 바꾼다.
        public int LowLevel { get; init; } = 20;

        // 표시할 잔량. 배터리는 어느 화면에서나 퍼센트로 표시한다
        public string? LevelText => Level is { } level ? $"{level}%" : null;

        public bool IsLow => IsConnected && !IsCharging && Level <= LowLevel;
    }

    // 기기가 PC와 연결되는 방식
    public enum ConnectionType
    {
        Wired,
        Dongle,
        Bluetooth
    }
}
