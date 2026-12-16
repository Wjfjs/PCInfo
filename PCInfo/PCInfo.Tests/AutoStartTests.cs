using Microsoft.Win32;
using PCInfo.Windows;

namespace PCInfo.Tests
{
    // 실제 자동 실행 목록 대신 임시 키에서 확인한다
    public sealed class AutoStartTests : IDisposable
    {
        private readonly string root = @"Software\PCInfo.Tests." + Guid.NewGuid();

        private string RunKey => root + @"\Run";

        private AutoStart Create(string path) => new(path, root);

        private string? Command
        {
            get
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue("PCInfo") as string;
            }
        }

        public void Dispose() =>
            Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false);

        [Fact]
        public void EnableAndDisable()
        {
            AutoStart autoStart = Create(@"C:\내 폴더\PCInfo.exe");
            Assert.Equal(AutoStartState.Off, autoStart.GetState());

            autoStart.SetEnabled(true);
            Assert.Equal(AutoStartState.On, autoStart.GetState());
            Assert.Equal("\"C:\\내 폴더\\PCInfo.exe\" --autostart", Command);

            autoStart.SetEnabled(false);
            autoStart.SetEnabled(false);
            Assert.Equal(AutoStartState.Off, autoStart.GetState());
        }

        [Theory]
        [InlineData(2, AutoStartState.On)]
        [InlineData(3, AutoStartState.DisabledByWindows)]
        public void ReadsWindowsStartupSetting(byte flag, AutoStartState expected)
        {
            AutoStart autoStart = Create("a.exe");
            autoStart.SetEnabled(true);

            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(
                root + @"\Explorer\StartupApproved\Run"))
                key.SetValue("PCInfo", new byte[] { flag, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });

            Assert.Equal(expected, autoStart.GetState());
        }

        [Fact]
        public void Unregister_OnlyRemovesOwnEntry()
        {
            AutoStart installed = Create(@"C:\app\PCInfo.exe");
            installed.Unregister();

            Create(@"C:\other\PCInfo.exe").SetEnabled(true);
            installed.Unregister();
            Assert.Contains(@"C:\other\PCInfo.exe", Command);

            Create(@"c:\APP\PCInfo.exe").SetEnabled(true);
            installed.Unregister();
            Assert.Null(Command);
        }

        [Fact]
        public void RepairPath_OnlyWhenRegisteredProgramIsGone()
        {
            AutoStart current = Create(@"C:\new\PCInfo.exe");

            current.RepairPath();
            Assert.Null(Command);

            Create(Environment.ProcessPath!).SetEnabled(true);
            string? existing = Command;
            current.RepairPath();
            Assert.Equal(existing, Command);

            Create(@"C:\없는 폴더\PCInfo.exe").SetEnabled(true);
            current.RepairPath();
            Assert.Contains(@"C:\new\PCInfo.exe", Command);
        }
    }
}
