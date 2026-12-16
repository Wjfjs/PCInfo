using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PCInfo.Core.Settings
{
    public enum SettingsLoadStatus
    {
        Ok,

        // 이전 형식이라 변환했다
        Migrated,

        // 읽을 수 없어 기본값을 썼다. 원본을 덮어쓰기 전에 보존해야 한다
        Corrupt,

        // 더 새로운 프로그램이 만든 파일. 저장하면 새 항목을 잃을 수 있으므로
        // 원본을 덮어쓰기 전에 보존해야 한다
        NewerVersion
    }

    public sealed record SettingsLoadResult(
        AppSettings Settings, SettingsLoadStatus Status);

    // 설정과 JSON 문자열을 서로 바꾼다. 파일 입출력은 하지 않는다.
    // 손상된 값 하나 때문에 나머지 설정을 잃지 않도록 항목별로 읽고,
    // 알 수 없는 값은 기본값으로, 범위를 벗어난 값은 한계값으로 바꾼다.
    public static class SettingsSerializer
    {
        internal const string VersionKey = "schemaVersion";

        private const string AllMode = "all";
        private const string SelectedMode = "selected";

        private static readonly JsonSerializerOptions WriteOptions = new()
        {
            WriteIndented = true,
            // 한글 기기 이름 등을 \uXXXX로 바꾸지 않는다 (HTML에 넣지 않는 파일)
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public static SettingsLoadResult Deserialize(string json)
        {
            JsonObject root;

            try
            {
                if (JsonNode.Parse(json) is not JsonObject parsed)
                    return Corrupt();

                root = parsed;

                if (ReadVersion(root) is not { } version || version < 1)
                    return Corrupt();

                SettingsLoadStatus status = version.CompareTo(
                    AppSettings.CurrentSchemaVersion) switch
                {
                    < 0 => SettingsLoadStatus.Migrated,
                    0 => SettingsLoadStatus.Ok,
                    _ => SettingsLoadStatus.NewerVersion
                };

                SettingsMigrator.Migrate(
                    root, version, AppSettings.CurrentSchemaVersion,
                    SettingsMigrator.Steps);

                return new SettingsLoadResult(ReadSettings(root), status);
            }
            catch (Exception ex) when (
                // JsonNode는 중복된 키를 접근할 때 ArgumentException으로 알린다
                ex is JsonException or ArgumentException)
            {
                return Corrupt();
            }
        }

        public static string Serialize(AppSettings settings)
        {
            var overlays = new JsonArray();

            foreach (OverlaySettings overlay in settings.Overlays)
            {
                var metrics = new JsonArray();

                foreach (string metric in overlay.Metrics)
                    metrics.Add((JsonNode)metric);

                var selected = new JsonArray();

                foreach (string id in overlay.Devices.Selected)
                    selected.Add((JsonNode)id);

                overlays.Add((JsonNode)new JsonObject
                {
                    ["id"] = overlay.Id,
                    ["enabled"] = overlay.Enabled,
                    ["monitor"] = overlay.Monitor,
                    ["anchor"] = overlay.Anchor.ToString(),
                    ["offset"] = new JsonObject
                    {
                        ["x"] = overlay.OffsetX,
                        ["y"] = overlay.OffsetY
                    },
                    ["scale"] = overlay.Scale,
                    ["opacity"] = overlay.Opacity,
                    ["clickThrough"] = overlay.ClickThrough,
                    ["metrics"] = metrics,
                    ["devices"] = new JsonObject
                    {
                        ["mode"] = overlay.Devices.OnlySelected
                            ? SelectedMode : AllMode,
                        ["selected"] = selected,
                        ["hideDisconnected"] = overlay.Devices.HideDisconnected
                    }
                });
            }

            var knownDevices = new JsonArray();

            foreach (KnownDevice device in settings.KnownDevices)
            {
                knownDevices.Add((JsonNode)new JsonObject
                {
                    ["id"] = device.Id,
                    ["name"] = device.Name,
                    ["alias"] = device.Alias
                });
            }

            return new JsonObject
            {
                [VersionKey] = AppSettings.CurrentSchemaVersion,
                ["showOverlays"] = settings.ShowOverlays,
                ["editHotkey"] = settings.EditHotkey,
                ["overlays"] = overlays,
                ["knownDevices"] = knownDevices,
                ["trayNoticeShown"] = settings.TrayNoticeShown,
                ["checkUpdates"] = settings.CheckUpdates
            }.ToJsonString(WriteOptions);
        }

        private static SettingsLoadResult Corrupt() =>
            new(new AppSettings(), SettingsLoadStatus.Corrupt);

        private static int? ReadVersion(JsonObject root) =>
            root[VersionKey] is JsonValue value &&
            value.TryGetValue(out int version) ? version : null;

        private static AppSettings ReadSettings(JsonObject root)
        {
            var defaults = new AppSettings();
            List<OverlaySettings> overlays = ReadObjects(root, "overlays")
                .Select(ReadOverlay).DistinctBy(o => o.Id).ToList();

            return new AppSettings
            {
                Overlays = overlays.Count > 0 ? overlays : defaults.Overlays,
                ShowOverlays = ReadBool(root, "showOverlays", defaults.ShowOverlays),
                EditHotkey = ReadBool(root, "editHotkey", defaults.EditHotkey),
                KnownDevices = ReadObjects(root, "knownDevices")
                    .Select(ReadKnownDevice)
                    .OfType<KnownDevice>()
                    .DistinctBy(d => d.Id)
                    .ToList(),
                TrayNoticeShown = ReadBool(root, "trayNoticeShown", false),
                CheckUpdates = ReadBool(root, "checkUpdates", false)
            };
        }

        private static IEnumerable<JsonObject> ReadObjects(JsonObject json, string key) =>
            json[key] is JsonArray array ? array.OfType<JsonObject>() : [];

        private static KnownDevice? ReadKnownDevice(JsonObject json) =>
            ReadString(json, "id") is { } id
                ? new KnownDevice(
                    id, ReadString(json, "name") ?? id, ReadString(json, "alias"))
                : null;

        private static DeviceSelection ReadDevices(JsonObject? json) => json == null
            ? new DeviceSelection()
            : new DeviceSelection
            {
                OnlySelected = string.Equals(
                    ReadString(json, "mode"), SelectedMode,
                    StringComparison.OrdinalIgnoreCase),
                Selected = ReadStrings(json, "selected"),
                HideDisconnected = ReadBool(json, "hideDisconnected", false)
            };

        private static OverlaySettings ReadOverlay(JsonObject json)
        {
            var defaults = new OverlaySettings();
            var offset = json["offset"] as JsonObject;

            return new OverlaySettings
            {
                Id = ReadString(json, "id") ?? defaults.Id,
                Enabled = ReadBool(json, "enabled", defaults.Enabled),
                Monitor = ReadString(json, "monitor"),
                Anchor = ReadAnchor(json, defaults.Anchor),
                OffsetX = ReadNumber(offset, "x", defaults.OffsetX, 0, 1),
                OffsetY = ReadNumber(offset, "y", defaults.OffsetY, 0, 1),
                Scale = ReadNumber(
                    json, "scale", defaults.Scale,
                    OverlaySettings.MinScale, OverlaySettings.MaxScale),
                Opacity = ReadNumber(
                    json, "opacity", defaults.Opacity,
                    OverlaySettings.MinOpacity, OverlaySettings.MaxOpacity),
                ClickThrough = ReadBool(json, "clickThrough", defaults.ClickThrough),
                Metrics = json["metrics"] is JsonArray
                    ? ReadStrings(json, "metrics") : defaults.Metrics,
                Devices = ReadDevices(json["devices"] as JsonObject)
            };
        }

        private static string? ReadString(JsonObject json, string key) =>
            json[key] is JsonValue value &&
            value.TryGetValue(out string? text) &&
            !string.IsNullOrWhiteSpace(text) ? text : null;

        private static bool ReadBool(JsonObject json, string key, bool fallback) =>
            json[key] is JsonValue value &&
            value.TryGetValue(out bool flag) ? flag : fallback;

        private static double ReadNumber(
            JsonObject? json, string key, double fallback, double min, double max) =>
            json?[key] is JsonValue value &&
            value.TryGetValue(out double number) && double.IsFinite(number)
                ? Math.Clamp(number, min, max)
                : fallback;

        // Enum.TryParse는 "7" 같은 숫자도 받아들이므로 이름만 비교한다
        private static OverlayAnchor ReadAnchor(
            JsonObject json, OverlayAnchor fallback)
        {
            string? name = ReadString(json, "anchor");

            foreach (OverlayAnchor anchor in Enum.GetValues<OverlayAnchor>())
            {
                if (string.Equals(
                        anchor.ToString(), name, StringComparison.OrdinalIgnoreCase))
                    return anchor;
            }

            return fallback;
        }

        private static List<string> ReadStrings(JsonObject json, string key)
        {
            var result = new List<string>();

            if (json[key] is not JsonArray array)
                return result;

            foreach (JsonValue value in array.OfType<JsonValue>())
            {
                if (value.TryGetValue(out string? text) &&
                    !string.IsNullOrWhiteSpace(text) && !result.Contains(text))
                    result.Add(text);
            }

            return result;
        }
    }
}
