using System.Text.Json.Nodes;
using PCInfo.Core.Settings;

namespace PCInfo.Tests
{
    public class SettingsTests
    {
        private static OverlaySettings ReadSingleOverlay(string overlayJson) =>
            Assert.Single(SettingsSerializer.Deserialize(
                $$"""{ "schemaVersion": 1, "overlays": [ {{overlayJson}} ] }""")
                .Settings.Overlays);

        private static void AssertSame(
            OverlaySettings expected, OverlaySettings actual)
        {
            Assert.Equal(expected.Metrics, actual.Metrics);
            Assert.Equal(expected with { Metrics = actual.Metrics }, actual);
        }

        [Fact]
        public void RoundTrip_KeepsAllValues()
        {
            var overlay = new OverlaySettings
            {
                Id = "보조",
                Enabled = false,
                Monitor = @"\\.\DISPLAY2",
                Anchor = OverlayAnchor.BottomLeft,
                OffsetX = 0.1,
                OffsetY = 0.2,
                Scale = 1.5,
                Opacity = 0.5,
                ClickThrough = false,
                Metrics = ["cpu.load", "device.*.battery"]
            };

            var result = SettingsSerializer.Deserialize(
                SettingsSerializer.Serialize(
                    new AppSettings { Overlays = [overlay] }));

            Assert.Equal(SettingsLoadStatus.Ok, result.Status);
            AssertSame(overlay, Assert.Single(result.Settings.Overlays));
        }

        [Fact]
        public void MissingValues_UseDefaults()
        {
            AssertSame(new OverlaySettings(), ReadSingleOverlay("{}"));
        }

        [Fact]
        public void InvalidValues_UseDefaultsWithoutLosingOthers()
        {
            AssertSame(
                new OverlaySettings { Id = "keep", Metrics = ["cpu.load"] },
                ReadSingleOverlay(
                    """
                    {
                      "id": "keep", "enabled": "yes", "monitor": 3,
                      "anchor": "Center", "offset": 5, "scale": "big",
                      "opacity": null, "clickThrough": 1,
                      "metrics": ["cpu.load", 7, "", "cpu.load"]
                    }
                    """));
        }

        [Theory]
        [InlineData(-1, 0, 0.5, 0.2)]
        [InlineData(99, 1, 3.0, 1.0)]
        public void OutOfRangeValues_AreClamped(
            double input, double offset, double scale, double opacity)
        {
            OverlaySettings overlay = ReadSingleOverlay(
                $$"""
                {
                  "offset": { "x": {{input}}, "y": {{input}} },
                  "scale": {{input}}, "opacity": {{input}}
                }
                """);

            Assert.Equal(offset, overlay.OffsetX);
            Assert.Equal(offset, overlay.OffsetY);
            Assert.Equal(scale, overlay.Scale);
            Assert.Equal(opacity, overlay.Opacity);
        }

        [Theory]
        [InlineData("")]
        [InlineData("{ 잘린 파일")]
        [InlineData("[]")]
        [InlineData("null")]
        [InlineData("{}")]
        [InlineData("""{ "schemaVersion": "1" }""")]
        [InlineData("""{ "schemaVersion": 0 }""")]
        [InlineData("""{ "schemaVersion": 1, "schemaVersion": 1 }""")]
        public void UnreadableFile_ReturnsDefaultsAsCorrupt(string json)
        {
            var result = SettingsSerializer.Deserialize(json);

            Assert.Equal(SettingsLoadStatus.Corrupt, result.Status);
            Assert.Empty(result.Settings.Overlays);
        }

        [Fact]
        public void NewerVersion_IsReportedAndReadAsFarAsPossible()
        {
            var result = SettingsSerializer.Deserialize(
                """{ "schemaVersion": 99, "overlays": [ { "id": "a" } ], "new": 1 }""");

            Assert.Equal(SettingsLoadStatus.NewerVersion, result.Status);
            Assert.Equal("a", Assert.Single(result.Settings.Overlays).Id);
        }

        // 버전을 올릴 때 변환 함수를 빠뜨리지 않았는지 확인
        [Fact]
        public void EveryOlderVersion_HasMigrationStep()
        {
            Assert.Equal(
                Enumerable.Range(1, AppSettings.CurrentSchemaVersion - 1),
                SettingsMigrator.Steps.Keys.Order());
        }

        [Fact]
        public void Migrate_RunsStepsInOrder()
        {
            var root = new JsonObject { ["schemaVersion"] = 1, ["old"] = "값" };

            SettingsMigrator.Migrate(root, 1, 3,
                new Dictionary<int, Action<JsonObject>>
                {
                    [2] = r => r["newest"] = r["newer"]?.DeepClone(),
                    [1] = r => r["newer"] = r["old"]?.DeepClone()
                });

            Assert.Equal("값", (string?)root["newest"]);
            Assert.Equal(3, (int?)root["schemaVersion"]);
        }

        [Fact]
        public void Migrate_FailsWhenStepIsMissing()
        {
            Assert.Throws<InvalidOperationException>(() =>
                SettingsMigrator.Migrate(
                    [], 1, 2, new Dictionary<int, Action<JsonObject>>()));
        }
    }
}
