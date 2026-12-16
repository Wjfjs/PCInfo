namespace PCInfo.Core.Settings
{
    // 설정 파일(settings.json)의 내용.
    // 자동 실행 여부는 레지스트리가 유일한 기준이므로 여기에 두지 않는다.
    public sealed record AppSettings
    {
        // 저장 형식이 바뀔 때 올리고, SettingsMigrator에 변환을 추가한다
        public const int CurrentSchemaVersion = 1;

        public IReadOnlyList<OverlaySettings> Overlays { get; init; } = [];
    }

    // 오버레이를 붙일 모니터 모서리
    public enum OverlayAnchor
    {
        TopLeft,
        TopRight,
        BottomLeft,
        BottomRight
    }

    public sealed record OverlaySettings
    {
        public const double MinScale = 0.5;
        public const double MaxScale = 3.0;

        // 완전히 투명해져 오버레이를 잃어버리지 않도록 최솟값을 둔다
        public const double MinOpacity = 0.2;
        public const double MaxOpacity = 1.0;

        public string Id { get; init; } = "main";
        public bool Enabled { get; init; } = true;

        // 모니터 장치 이름 (예: \\.\DISPLAY2). null이면 기본 모니터
        public string? Monitor { get; init; }

        public OverlayAnchor Anchor { get; init; } = OverlayAnchor.TopRight;

        // 모서리에서 떨어진 거리 (모니터 크기에 대한 비율, 0~1)
        public double OffsetX { get; init; } = 0.02;
        public double OffsetY { get; init; } = 0.03;

        public double Scale { get; init; } = 1.0;
        public double Opacity { get; init; } = 0.85;
        public bool ClickThrough { get; init; } = true;

        // 표시할 항목 ID (예: cpu.load)
        public IReadOnlyList<string> Metrics { get; init; } = [];
    }
}
