using PCInfo.Core.Logging;

namespace PCInfo.App
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            Log.Initialize(new FileLog(Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData),
                "PCInfo", "logs")));

            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                Log.Error("처리되지 않은 오류", e.ExceptionObject as Exception);

            // 기본 오류 창은 그대로 보여주고, 원인을 로그에 남긴다
            Application.ThreadException += (s, e) =>
            {
                Log.Error("처리되지 않은 화면 오류", e.Exception);

                using var dialog = new ThreadExceptionDialog(e.Exception);

                if (dialog.ShowDialog() == DialogResult.Abort)
                    Application.Exit();
            };

            ApplicationConfiguration.Initialize();

            Log.Info("프로그램 시작");
            Application.Run(new Form1());
            Log.Info("프로그램 종료");
        }
    }
}
