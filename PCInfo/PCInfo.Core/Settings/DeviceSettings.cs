namespace PCInfo.Core.Settings
{
    // 표시할 무선 기기를 고르는 방법
    public sealed record DeviceSelection
    {
        // false면 감지된 모든 기기, true면 Selected에 있는 기기만
        public bool OnlySelected { get; init; }

        // 고른 기기의 WirelessDevice.Id
        public IReadOnlyList<string> Selected { get; init; } = [];

        // 연결이 끊긴 기기를 회색으로 남기지 않고 숨긴다
        public bool HideDisconnected { get; init; }

        // 조회할 기기. null이면 모두
        public IReadOnlyList<string>? AllowedIds => OnlySelected ? Selected : null;

        public bool Shows(WirelessDevice device) =>
            (!OnlySelected || Selected.Contains(device.Id)) &&
            (!HideDisconnected || device.IsConnected);
    }

    // 한 번이라도 감지된 기기. 지금 연결되어 있지 않아도 설정 창에서 고를 수 있다.
    // Name은 기기가 알려준 이름, Alias는 사용자가 정한 이름이다.
    public sealed record KnownDevice(string Id, string Name, string? Alias = null)
    {
        public const int MaxAliasLength = 40;

        public string DisplayName => Alias ?? Name;
    }
}
