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

        private const int LowLevel = 20;

        // 잔량을 몇 칸짜리 눈금으로만 알려주는 기기의 칸 수. 퍼센트로 알려주면 null.
        // 이때 Level은 찬 칸을 퍼센트로 바꾼 값이다.
        public int? LevelSteps { get; init; }

        // 표시할 잔량. 눈금으로만 아는 값을 정확한 퍼센트처럼 보여주지 않는다
        public string? LevelText =>
            Level is not { } level ? null
            : LevelSteps is { } steps
                ? $"{Math.Round(level * steps / 100.0)}/{steps}칸"
                : $"{level}%";

        // 충전이 필요한 상태. 눈금이면 마지막 한 칸이 남았을 때
        public bool IsLow =>
            IsConnected && !IsCharging &&
            Level <= (LevelSteps is { } steps ? 100 / steps : LowLevel);
    }

    // 기기가 PC와 연결되는 방식
    public enum ConnectionType
    {
        Wired,
        Dongle,
        Bluetooth
    }
}
