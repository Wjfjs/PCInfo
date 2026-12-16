using PCInfo.Core.Logging;
using PCInfo.Core.Metrics;
using PCInfo.Windows;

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
                    new XboxWiredDeviceProvider()
                ]))
            {
                Application.Run(new Form1(store, scheduler, diskSpace.Drives));
            }

            Log.Info("프로그램 종료");
        }
    }
}
