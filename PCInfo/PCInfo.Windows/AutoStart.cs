using System.Security;
using Microsoft.Win32;

namespace PCInfo.Windows
{
    public enum AutoStartState
    {
        Off,
        On,

        // 등록되어 있지만 사용자가 Windows의 시작 앱 설정에서 껐다
        DisabledByWindows
    }

    // 로그인할 때 자동으로 실행할지 정한다.
    // 현재 사용자의 레지스트리만 사용하므로 관리자 권한이 필요 없다.
    public sealed class AutoStart
    {
        public const string Argument = "--autostart";

        private const string ValueName = "PCInfo";

        private readonly string executablePath;
        private readonly string runKey;
        private readonly string approvedKey;

        public AutoStart(string executablePath) : this(
            executablePath, @"Software\Microsoft\Windows\CurrentVersion")
        {
        }

        internal AutoStart(string executablePath, string baseKey)
        {
            this.executablePath = executablePath;
            runKey = baseKey + @"\Run";
            approvedKey = baseKey + @"\Explorer\StartupApproved\Run";
        }

        public AutoStartState GetState()
        {
            if (GetCommand() == null)
                return AutoStartState.Off;

            using RegistryKey? approved = Registry.CurrentUser.OpenSubKey(approvedKey);

            // 첫 바이트가 홀수면 Windows 설정이나 작업 관리자에서 끈 상태다
            return approved?.GetValue(ValueName) is byte[] { Length: > 0 } data &&
                (data[0] & 1) != 0
                    ? AutoStartState.DisabledByWindows
                    : AutoStartState.On;
        }

        // Windows 설정에서 끈 것은 사용자의 선택이므로 여기서 되돌리지 않는다
        public void SetEnabled(bool enabled)
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(runKey);

            if (enabled)
                key.SetValue(ValueName, $"\"{executablePath}\" {Argument}");
            else
                key.DeleteValue(ValueName, throwOnMissingValue: false);
        }

        // 등록을 읽거나 바꿀 때 정책이나 권한 때문에 생길 수 있는 오류
        public static bool IsRegistryError(Exception ex) =>
            ex is UnauthorizedAccessException or SecurityException or IOException;

        // 등록된 프로그램이 옮겨져 사라졌으면 지금 경로로 고친다.
        // 다른 곳에 설치된 것이 남아 있으면 건드리지 않는다.
        public void RepairPath()
        {
            if (GetCommand() is { } command &&
                GetExecutable(command) is { } registered &&
                !File.Exists(registered))
                SetEnabled(true);
        }

        // 프로그램을 제거할 때 등록도 지운다.
        // 다른 곳에 있는 PCInfo가 등록한 것은 건드리지 않는다.
        public void Unregister()
        {
            if (GetCommand() is { } command &&
                string.Equals(GetExecutable(command), executablePath,
                    StringComparison.OrdinalIgnoreCase))
                SetEnabled(false);
        }

        private string? GetCommand()
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(runKey);
            return key?.GetValue(ValueName) as string;
        }

        // 이 프로그램이 등록한 형식("경로" --autostart)에서 경로만 꺼낸다
        private static string? GetExecutable(string command) =>
            command.Split('"') is [_, var path, ..] ? path : null;
    }
}
