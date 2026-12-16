using System.Drawing;
using PCInfo.Core;
using PCInfo.Core.Metrics;
using PCInfo.Core.Overlay;
using PCInfo.Core.Settings;

namespace PCInfo.Tests
{
    public class OverlayTests
    {
        // 주 모니터의 오른쪽 위에 놓인 보조 모니터 (좌표가 음수일 수 있다)
        private static readonly Rectangle Area = new(1920, -360, 2560, 1400);
        private static readonly Size Size = new(200, 100);

        [Theory]
        [InlineData(OverlayAnchor.TopLeft, 2176, -220)]
        [InlineData(OverlayAnchor.TopRight, 4024, -220)]
        [InlineData(OverlayAnchor.BottomLeft, 2176, 800)]
        [InlineData(OverlayAnchor.BottomRight, 4024, 800)]
        public void Locate_MeasuresFromAnchor(OverlayAnchor anchor, int x, int y)
        {
            var settings = new OverlaySettings
            {
                Anchor = anchor, OffsetX = 0.1, OffsetY = 0.1
            };

            Assert.Equal(new Point(x, y), OverlayPlacement.Locate(Area, Size, settings));
        }

        [Fact]
        public void Locate_NeverLeavesTheArea()
        {
            foreach (OverlayAnchor anchor in Enum.GetValues<OverlayAnchor>())
            {
                var settings = new OverlaySettings
                {
                    Anchor = anchor, OffsetX = 1, OffsetY = 1
                };

                Assert.True(Area.Contains(new Rectangle(
                    OverlayPlacement.Locate(Area, Size, settings), Size)));

                // 화면보다 커도 왼쪽 위는 보여야 한다
                Assert.Equal(Area.Location, OverlayPlacement.Locate(
                    Area, new Size(9999, 9999), settings));
            }
        }

        [Theory]
        [InlineData(1930, -350, OverlayAnchor.TopLeft)]
        [InlineData(4200, -350, OverlayAnchor.TopRight)]
        [InlineData(1930, 900, OverlayAnchor.BottomLeft)]
        [InlineData(4200, 900, OverlayAnchor.BottomRight)]
        public void MoveTo_PicksNearestCornerAndKeepsPosition(
            int x, int y, OverlayAnchor anchor)
        {
            var location = new Point(x, y);
            OverlaySettings moved = OverlayPlacement.MoveTo(
                new OverlaySettings(), Area, Size, location);

            Assert.Equal(anchor, moved.Anchor);
            Assert.Equal(location, OverlayPlacement.Locate(Area, Size, moved));
        }

        [Fact]
        public void MoveTo_OutsideIsBroughtBack()
        {
            OverlaySettings moved = OverlayPlacement.MoveTo(
                new OverlaySettings(), Area, Size, new Point(-5000, 5000));

            Assert.Equal(OverlayAnchor.BottomLeft, moved.Anchor);
            Assert.Equal(0, moved.OffsetX);
            Assert.Equal(0, moved.OffsetY);
        }

        private static readonly Dictionary<string, MetricDescriptor> Metrics = new()
        {
            ["load"] = new("load", "사용률", MetricUnit.Percent,
                v => v >= 90 ? Severity.Critical : Severity.Normal),
            ["temp"] = new("temp", "온도", MetricUnit.Celsius),
            ["size"] = new("size", "용량", MetricUnit.Bytes)
        };

        private static IReadOnlyList<OverlayRow> Build(
            OverlaySettings settings, MetricSnapshot snapshot) =>
            OverlayContent.Build(settings, snapshot, Metrics);

        [Fact]
        public void Content_FormatsValuesInOrderAndSkipsUnknown()
        {
            var settings = new OverlaySettings { Metrics = ["size", "load", "없음", "temp"] };
            var snapshot = new MetricSnapshot(
                new Dictionary<string, double?>
                {
                    ["load"] = 95.4, ["temp"] = null, ["size"] = 1024 * 1024
                }, null);

            Assert.Equal(
                [
                    new OverlayRow("용량", "1.0 MB"),
                    new OverlayRow("사용률", "95%", 95, Severity.Critical),
                    new OverlayRow("온도", "—")
                ],
                Build(settings, snapshot));
        }

        [Fact]
        public void Content_ShowsSelectedDevices()
        {
            var settings = new OverlaySettings
            {
                Metrics = ["devices"],
                Devices = new DeviceSelection
                {
                    OnlySelected = true, Selected = ["low", "charging", "wired", "off"]
                }
            };
            WirelessDevice low = new("low", "A", ConnectionType.Dongle, 15, true);
            var snapshot = new MetricSnapshot(new Dictionary<string, double?>(),
                [
                    low,
                    low with { Id = "charging", IsCharging = true },
                    low with { Id = "wired", Connection = ConnectionType.Wired, Level = null },
                    low with { Id = "off", IsConnected = false },
                    low with { Id = "고르지 않음" }
                ]);

            Assert.Equal(
                [
                    new OverlayRow("A", "15%", 15, Severity.Critical, false, "low"),
                    new OverlayRow("A", "15% 충전 중", 15, DeviceId: "charging"),
                    new OverlayRow("A", "유선", DeviceId: "wired"),
                    new OverlayRow("A", "15%", 15, IsMuted: true, DeviceId: "off")
                ],
                Build(settings, snapshot));
        }
    }
}
