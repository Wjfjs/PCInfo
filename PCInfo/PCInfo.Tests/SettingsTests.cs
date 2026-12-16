using System.Text.Json.Nodes;
using PCInfo.Core;
using PCInfo.Core.Settings;

namespace PCInfo.Tests
{
    public class SettingsTests
    {
        private static OverlaySettings ReadSingleOverlay(string overlayJson) =>
            Assert.Single(SettingsSerializer.Deserialize(
                $$"""{ "schemaVersion": 2, "overlays": [ {{overlayJson}} ] }""")
                .Settings.Overlays);

        private static void AssertSame(
            OverlaySettings expected, OverlaySettings actual)
        {
            Assert.Equal(expected.Metrics, actual.Metrics);
            Assert.Equal(expected.Devices.Selected, actual.Devices.Selected);
            Assert.Equal(
                expected.Devices with { Selected = actual.Devices.Selected },
                actual.Devices);
            Assert.Equal(
                expected with { Metrics = actual.Metrics, Devices = actual.Devices },
                actual);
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
                Metrics = ["cpu.load", "devices"],
                Devices = new DeviceSelection
                {
                    OnlySelected = true,
                    Selected = ["bt:A1B2C3D4E5F6"],
                    HideDisconnected = true
                }
            };

            var result = SettingsSerializer.Deserialize(
                SettingsSerializer.Serialize(
                    new AppSettings
                    {
                        Overlays = [overlay],
                        KnownDevices = [new KnownDevice("bt:1", "마우스", "내 마우스")],
                        TrayNoticeShown = true,
                        CheckUpdates = true
                    }));

            Assert.Equal(SettingsLoadStatus.Ok, result.Status);
            AssertSame(overlay, Assert.Single(result.Settings.Overlays));
            Assert.Equal(
                new KnownDevice("bt:1", "마우스", "내 마우스"),
                Assert.Single(result.Settings.KnownDevices));
            Assert.True(result.Settings.TrayNoticeShown);
            Assert.True(result.Settings.CheckUpdates);
        }

        [Fact]
        public void InvalidDeviceValues_AreSkipped()
        {
            AppSettings settings = SettingsSerializer.Deserialize(
                """
                {
                  "schemaVersion": 2,
                  "overlays": [ { "devices": { "mode": 5, "selected": "x" } } ],
                  "knownDevices": [ 3, { "name": "ID 없음" }, { "id": "a" }, { "id": "a" } ]
                }
                """).Settings;

            AssertSame(new OverlaySettings(), settings.MainOverlay);
            Assert.Equal(
                new KnownDevice("a", "a"), Assert.Single(settings.KnownDevices));
        }

        [Fact]
        public void DetectedDevices_AreAddedOrRenamedKeepingAlias()
        {
            var settings = new AppSettings
            {
                KnownDevices = [new KnownDevice("bt:1", "이전 이름", "별명")]
            };
            WirelessDevice first = new("bt:1", "새 이름", ConnectionType.Bluetooth, 1, true);
            WirelessDevice second = first with { Id = "bt:2" };

            settings = settings.WithDetectedDevices([first, second]);

            Assert.Equal(
                [new KnownDevice("bt:1", "새 이름", "별명"), new KnownDevice("bt:2", "새 이름")],
                settings.KnownDevices);
            Assert.Same(settings, settings.WithDetectedDevices([second, first]));
        }

        [Theory]
        [InlineData("  내 마우스 ", "내 마우스")]
        [InlineData("   ", "마우스")]
        [InlineData(null, "마우스")]
        [InlineData("마우스", "마우스")]
        public void DeviceAlias_ChangesOnlyDisplayedName(string? alias, string shown)
        {
            WirelessDevice device = new("a", "마우스", ConnectionType.Dongle, 1, true);
            WirelessDevice other = device with { Id = "b" };
            AppSettings settings = new AppSettings()
                .WithDetectedDevices([device, other])
                .WithDeviceAlias("a", "이전 별명")
                .WithDeviceAlias("a", alias);

            Assert.Equal(
                [device with { Name = shown }, other],
                settings.ApplyAliases([device, other]));
            Assert.Equal("마우스", settings.KnownDevices[0].Name);
            Assert.Equal(shown == "마우스", settings.KnownDevices[0].Alias == null);
            Assert.Same(settings, settings.WithDetectedDevices([device]));
        }

        [Fact]
        public void DeviceAlias_IsShortened()
        {
            AppSettings settings = new AppSettings { KnownDevices = [new("a", "A")] }
                .WithDeviceAlias("a", new string('가', 100));

            Assert.Equal(
                KnownDevice.MaxAliasLength, settings.KnownDevices[0].Alias!.Length);
        }

        [Theory]
        [InlineData(false, false, true, true)]
        [InlineData(true, false, true, false)]
        [InlineData(false, true, false, true)]
        public void DeviceSelection_Shows(
            bool onlySelected, bool hideDisconnected, bool offline, bool other)
        {
            var selection = new DeviceSelection
            {
                OnlySelected = onlySelected,
                Selected = ["a"],
                HideDisconnected = hideDisconnected
            };
            WirelessDevice device = new("a", "A", ConnectionType.Bluetooth, 1, true);

            Assert.True(selection.Shows(device));
            Assert.Equal(offline, selection.Shows(device with { IsConnected = false }));
            Assert.Equal(other, selection.Shows(device with { Id = "b" }));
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
        [InlineData("""{ "schemaVersion": 2, "schemaVersion": 2 }""")]
        public void UnreadableFile_ReturnsDefaultsAsCorrupt(string json)
        {
            var result = SettingsSerializer.Deserialize(json);

            Assert.Equal(SettingsLoadStatus.Corrupt, result.Status);
            AssertSame(new OverlaySettings(), Assert.Single(result.Settings.Overlays));
        }

        [Fact]
        public void NewerVersion_IsReportedAndReadAsFarAsPossible()
        {
            var result = SettingsSerializer.Deserialize(
                """{ "schemaVersion": 99, "overlays": [ { "id": "a" } ], "new": 1 }""");

            Assert.Equal(SettingsLoadStatus.NewerVersion, result.Status);
            Assert.Equal("a", Assert.Single(result.Settings.Overlays).Id);
        }

        [Theory]
        [InlineData("[]", 5)]
        [InlineData("""["cpu.load"]""", 1)]
        public void Version1_GetsDefaultMetricsOnlyWhenEmpty(string metrics, int count)
        {
            var result = SettingsSerializer.Deserialize(
                $$"""
                {
                  "schemaVersion": 1,
                  "overlays": [ {
                    "metrics": {{metrics}}, "devices": { "hideDisconnected": true }
                  } ]
                }
                """);

            Assert.Equal(SettingsLoadStatus.Migrated, result.Status);
            Assert.Equal(count, result.Settings.MainOverlay.Metrics.Count);
            Assert.True(result.Settings.MainOverlay.Devices.HideDisconnected);
        }

        // 사용자가 모두 끈 것은 유지해야 한다
        [Fact]
        public void EmptyMetrics_AreKept()
        {
            Assert.Empty(ReadSingleOverlay("""{ "metrics": [] }""").Metrics);
        }

        [Fact]
        public void Overlays_CanBeAddedChangedAndRemoved()
        {
            AppSettings settings = new AppSettings()
                .WithNewOverlay("M2", out string second)
                .WithNewOverlay(null, out string third);

            Assert.NotEqual(second, third);
            settings = settings.WithOverlay(second, o => o with { Enabled = false });
            Assert.Equal(["main", third], settings.VisibleOverlays.Select(o => o.Id));
            Assert.Empty((settings with { ShowOverlays = false }).VisibleOverlays);

            settings = settings.WithoutOverlay("main").WithoutOverlay(second);
            Assert.Same(settings, settings.WithoutOverlay(third));
            Assert.Same(settings, settings.WithOverlay("main", o => o with { Scale = 2 }));
        }

        [Fact]
        public void HidingDevice_KeepsOtherKnownDevices()
        {
            var settings = new AppSettings
            {
                KnownDevices = [new("a", "A"), new("b", "B"), new("c", "C")]
            };

            settings = settings.WithDeviceHidden("main", "b").WithDeviceHidden("main", "c");

            Assert.True(settings.MainOverlay.Devices.OnlySelected);
            Assert.Equal(["a"], settings.MainOverlay.Devices.Selected);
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
