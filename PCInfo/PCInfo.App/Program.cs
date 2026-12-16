using PCInfo.Core.Logging;
using PCInfo.Core.Metrics;
using PCInfo.Core.Settings;
using PCInfo.Windows;

namespace PCInfo.App
{
    internal static class Program
    {
        // 실행 중인 PCInfo를 끝낸다. 업데이트나 측정 스크립트에서 쓴다
        private const string ExitArgument = "--exit";

        [STAThread]
        static void Main(string[] args)
        {
            using var instance = new SingleInstance();

            if (args.Contains(ExitArgument))
            {
                if (!instance.IsFirst)
                    instance.RequestExit();

                return;
            }

            bool autoStarted = args.Contains(AutoStart.Argument);

            if (!instance.IsFirst)
            {
                if (!autoStarted)
                    instance.RequestShow();

                return;
            }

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

            Log.Info(autoStarted ? "프로그램 시작 (자동 실행)" : "프로그램 시작");

            var autoStart = new AutoStart(Environment.ProcessPath!);

            try
            {
                autoStart.RepairPath();
            }
            catch (Exception ex)
            {
                Log.Error("자동 실행 경로를 확인하지 못했습니다.", ex);
            }

            using var settings = new SettingsStore(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "PCInfo", "settings.json"));

            // 새 센서나 기기를 추가할 때는 여기에 등록한다
            var store = new MetricStore();
            var diskSpace = new DiskSpaceProvider();
            using (var scheduler = new Scheduler(
                store,
                [
                    new CpuProvider(), new MemoryProvider(),
                    new GpuProvider(), new GpuTemperatureProvider(),
                    diskSpace, new DiskActivityProvider()
                ],
                [
                    new BluetoothDeviceProvider(),
                    new LofreeDeviceProvider(),
                    new XboxWiredDeviceProvider(),
                    new KeyLinkerGamepadProvider()
                ]))
            {
                Application.Run(new TrayContext(
                    store, scheduler, settings, autoStart, diskSpace.Drives,
                    instance, autoStarted));
            }

            Log.Info("프로그램 종료");
        }
    }
}
