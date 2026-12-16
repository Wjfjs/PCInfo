using PCInfo.Core.Logging;

namespace PCInfo.Core.Settings
{
    // 현재 설정을 보관하고 파일에 저장한다.
    // 바꾸는 즉시 Changed로 알리고, 파일에는 잠시 멈춘 뒤에 한 번만 쓴다.
    public sealed class SettingsStore : IDisposable
    {
        private readonly string path;
        private readonly TimeSpan saveDelay;
        private readonly Timer saveTimer;

        // 파일 쓰기가 겹치지 않게 한다
        private readonly object saveGate = new();

        private volatile AppSettings current;
        private volatile bool dirty;

        // 파일이 있는데 읽지 못했으면, 멀쩡한 설정을 덮어쓰지 않도록 저장하지 않는다
        private readonly bool canSave = true;

        public SettingsStore(string path, TimeSpan? saveDelay = null)
        {
            this.path = path;
            this.saveDelay = saveDelay ?? TimeSpan.FromSeconds(0.5);
            saveTimer = new Timer(_ => Flush());

            try
            {
                current = Load();
            }
            catch (Exception ex) when (
                ex is IOException or UnauthorizedAccessException)
            {
                Log.Error("설정 파일을 읽지 못해 이번 실행에서는 저장하지 않습니다.", ex);
                current = new AppSettings();
                canSave = false;
            }
        }

        public AppSettings Current => current;

        // Update를 호출한 스레드에서 발생한다
        public event Action? Changed;

        // 화면 스레드에서만 호출한다
        public void Update(Func<AppSettings, AppSettings> change)
        {
            AppSettings next = change(current);

            if (ReferenceEquals(next, current))
                return;

            current = next;
            dirty = true;
            saveTimer.Change(saveDelay, Timeout.InfiniteTimeSpan);
            Changed?.Invoke();
        }

        // 아직 저장하지 않은 변경을 바로 저장한다
        public void Flush()
        {
            lock (saveGate)
            {
                if (!dirty || !canSave)
                    return;

                // 쓰는 동안 또 바뀌면 다시 true가 되어 다음 타이머에서 저장된다
                dirty = false;

                try
                {
                    Save(SettingsSerializer.Serialize(current));
                }
                catch (Exception ex) when (
                    ex is IOException or UnauthorizedAccessException)
                {
                    dirty = true;
                    Log.Error("설정을 저장하지 못했습니다.", ex);
                }
            }
        }

        public void Dispose()
        {
            saveTimer.Dispose();
            Flush();
        }

        private AppSettings Load()
        {
            if (!File.Exists(path))
                return new AppSettings();

            SettingsLoadResult result =
                SettingsSerializer.Deserialize(File.ReadAllText(path));

            // 다음에 저장하면 원본이 사라지므로 먼저 보존한다
            if (result.Status is SettingsLoadStatus.Corrupt
                or SettingsLoadStatus.NewerVersion)
            {
                File.Copy(path, path + ".bak", overwrite: true);
                Log.Warn($"설정 파일을 그대로 쓸 수 없어 {path}.bak으로 보존했습니다. " +
                    $"({result.Status})");
            }

            return result.Settings;
        }

        // 저장 도중 전원이 꺼져도 이전 파일이 남도록 임시 파일에 쓴 뒤 교체한다
        private void Save(string json)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            string temporary = path + ".tmp";

            using (var stream = new FileStream(
                temporary, FileMode.Create, FileAccess.Write))
            {
                using (var writer = new StreamWriter(stream, leaveOpen: true))
                    writer.Write(json);

                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, path, overwrite: true);
        }
    }
}
