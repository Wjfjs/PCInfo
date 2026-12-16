using System.Text.Json.Nodes;

namespace PCInfo.Core.Settings
{
    // 이전 버전의 설정 JSON을 한 단계씩 최신 형식으로 바꾼다.
    internal static class SettingsMigrator
    {
        // 키 버전의 JSON을 다음 버전으로 바꾸는 함수.
        // 예: [1] = root => root["newName"] = root["oldName"]?.DeepClone()
        public static readonly IReadOnlyDictionary<int, Action<JsonObject>> Steps =
            new Dictionary<int, Action<JsonObject>>();

        public static void Migrate(
            JsonObject root, int from, int to,
            IReadOnlyDictionary<int, Action<JsonObject>> steps)
        {
            for (int version = from; version < to; version++)
            {
                if (!steps.TryGetValue(version, out Action<JsonObject>? step))
                    throw new InvalidOperationException(
                        $"설정 버전 {version}의 변환이 등록되지 않았습니다.");

                step(root);
                root[SettingsSerializer.VersionKey] = version + 1;
            }
        }
    }
}
