using PCInfo.Core.Settings;

namespace PCInfo.Tests
{
    public sealed class SettingsStoreTests : IDisposable
    {
        private readonly string folder = Path.Combine(
            Path.GetTempPath(), "PCInfo.Tests." + Guid.NewGuid());

        private string FilePath => Path.Combine(folder, "settings.json");

        public void Dispose()
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }

        // 저장이 저절로 일어나지 않게 하고 Flush와 Dispose로만 저장한다
        private SettingsStore Open() => new(FilePath, TimeSpan.FromHours(1));

        private void WriteFile(string text)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(FilePath, text);
        }

        private static AppSettings Change(AppSettings s) => s with { TrayNoticeShown = true };

        [Fact]
        public void MissingFile_UsesDefaultsAndCreatesNothing()
        {
            using (SettingsStore store = Open())
                Assert.False(store.Current.TrayNoticeShown);

            Assert.False(Directory.Exists(folder));
        }

        [Fact]
        public void Update_NotifiesAndIsSavedOnDispose()
        {
            int changes = 0;

            using (SettingsStore store = Open())
            {
                store.Changed += () => changes++;
                store.Update(Change);
                store.Update(s => s);
                Assert.False(File.Exists(FilePath));
            }

            Assert.Equal(1, changes);
            Assert.Equal([FilePath], Directory.GetFiles(folder));

            using SettingsStore reopened = Open();
            Assert.True(reopened.Current.TrayNoticeShown);
        }

        [Fact]
        public void Update_IsSavedAfterDelay()
        {
            using var store = new SettingsStore(FilePath, TimeSpan.FromMilliseconds(20));
            store.Update(Change);

            Assert.True(SpinWait.SpinUntil(
                () => File.Exists(FilePath), TimeSpan.FromSeconds(10)));
        }

        [Theory]
        [InlineData("{ 잘린 파일")]
        [InlineData("""{ "schemaVersion": 99 }""")]
        public void UnusableFile_IsPreservedBeforeOverwriting(string original)
        {
            WriteFile(original);

            using (SettingsStore store = Open())
                store.Update(Change);

            Assert.Equal(original, File.ReadAllText(FilePath + ".bak"));
            Assert.Contains("trayNoticeShown", File.ReadAllText(FilePath));
        }

        // 다른 프로그램이 잠시 잠근 것뿐인 설정을 기본값으로 덮어쓰면 안 된다
        [Fact]
        public void UnreadableFile_IsNeverOverwritten()
        {
            const string original = """{ "schemaVersion": 1 }""";
            WriteFile(original);

            SettingsStore store;

            using (File.Open(FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
                store = Open();

            store.Update(Change);
            store.Dispose();

            Assert.Equal(original, File.ReadAllText(FilePath));
        }
    }
}
