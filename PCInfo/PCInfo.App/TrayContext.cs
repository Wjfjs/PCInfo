using Microsoft.Win32;
using PCInfo.Core;
using PCInfo.Core.Logging;
using PCInfo.Core.Metrics;
using PCInfo.Core.Overlay;
using PCInfo.Core.Settings;
using PCInfo.Windows;

namespace PCInfo.App
{
    // 트레이 아이콘, 오버레이, 창의 수명을 관리하고,
    // 지금 보이는 것에 맞춰 조회할 항목을 Scheduler에 알린다.
    internal sealed class TrayContext : ApplicationContext
    {
        private readonly MetricStore store;
        private readonly Scheduler scheduler;
        private readonly SettingsStore settings;
        private readonly AutoStart autoStart;
        private readonly IReadOnlyList<string> drives;
        private readonly SynchronizationContext ui;

        private readonly NotifyIcon trayIcon;
        private readonly ContextMenuStrip menu = new();
        private readonly OverlayManager overlays;

        // 로그인 직후에는 다른 프로그램도 한꺼번에 시작하므로 조회를 조금 미룬다
        private readonly System.Windows.Forms.Timer startTimer = new() { Interval = 10_000 };

        // 자동 확인을 켰을 때만 새 버전을 확인한다
        private readonly Updater updater = new();
        private readonly System.Windows.Forms.Timer updateTimer = new() { Interval = 60_000 };
        private static readonly int UpdateInterval = (int)TimeSpan.FromDays(1).TotalMilliseconds;
        private string? notifiedVersion;
        private bool isUpdateNotice;

        // 열려 있을 때만 존재한다
        private Form1? mainWindow;
        private SettingsForm? settingsWindow;

        // 설정에 기록한 마지막 기기 목록. 조회 스레드만 사용한다.
        private IReadOnlyList<WirelessDevice>? recordedDevices;

        // 아무도 화면을 보지 않는 상태
        private bool isSessionLocked;
        private bool isSuspended;

        public TrayContext(
            MetricStore store, Scheduler scheduler, SettingsStore settings,
            AutoStart autoStart, IReadOnlyList<string> drives,
            SingleInstance instance, bool autoStarted, bool firstRun)
        {
            this.store = store;
            this.scheduler = scheduler;
            this.settings = settings;
            this.autoStart = autoStart;
            this.drives = drives;

            // 창이 하나도 없어도 화면 스레드로 작업을 보낼 수 있게 한다
            ui = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(ui);

            ToolStripItem open = menu.Items.Add("창 열기", null, (s, e) => ShowMainWindow());
            open.Font = new Font(open.Font, FontStyle.Bold);
            menu.Items.Add("설정", null, (s, e) => ShowSettings());
            menu.Items.Add(new ToolStripSeparator());

            var showOverlays = new ToolStripMenuItem("오버레이 표시");
            showOverlays.Click += (s, e) => settings.Update(
                current => current with { ShowOverlays = !current.ShowOverlays });
            var editOverlays = new ToolStripMenuItem("오버레이 위치와 크기 편집");
            editOverlays.Click += (s, e) => overlays!.IsEditing = !overlays.IsEditing;
            menu.Items.Add(showOverlays);
            menu.Items.Add(editOverlays);
            menu.Items.Add(new ToolStripSeparator());
            menu.Opening += (s, e) =>
            {
                showOverlays.Checked = settings.Current.ShowOverlays;
                editOverlays.Checked = overlays!.IsEditing;
            };

            menu.Items.Add("종료", null, (s, e) => ExitThread());

            trayIcon = new NotifyIcon
            {
                Icon = AppIcon.Load(SystemInformation.SmallIconSize.Width),
                Text = "PCInfo",
                ContextMenuStrip = menu,
                Visible = true
            };
            trayIcon.DoubleClick += (s, e) => ShowMainWindow();
            trayIcon.BalloonTipClicked += (s, e) =>
            {
                if (isUpdateNotice)
                    ShowSettings();
            };

            overlays = new OverlayManager(
                store, settings, scheduler.Metrics, ui, ShowSettings);

            store.Changed += RecordDevices;
            settings.Changed += UpdateDisplayed;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.SessionEnding += OnSessionEnding;

            instance.Listen(ui, ShowMainWindow, ExitThread);
            UpdateDisplayed();

            startTimer.Tick += (s, e) => StartSampling();

            if (autoStarted)
                startTimer.Start();
            else
                ShowMainWindow();

            updateTimer.Tick += (s, e) => CheckUpdates();
            updateTimer.Start();

            // 창이 먼저 보인 뒤에 묻는다
            if (firstRun)
                ui.Post(_ => AskAutoStart(), null);
        }

        // 설치한 뒤 처음 실행했을 때 한 번 묻는다
        private void AskAutoStart()
        {
            try
            {
                if (autoStart.GetState() != AutoStartState.Off)
                    return;

                if (MessageBox.Show(
                    mainWindow,
                    "Windows를 시작할 때 PCInfo를 자동으로 실행할까요?\n" +
                    "나중에 설정에서 바꿀 수 있습니다.",
                    "PCInfo", MessageBoxButtons.YesNo, MessageBoxIcon.Question)
                    == DialogResult.Yes)
                    autoStart.SetEnabled(true);
            }
            catch (Exception ex) when (AutoStart.IsRegistryError(ex))
            {
                // 설정 창에서 다시 켤 수 있고, 그때 실패하면 이유를 알려준다
                Log.Error("자동 실행을 등록하지 못했습니다.", ex);
            }
        }

        private async void CheckUpdates()
        {
            updateTimer.Interval = UpdateInterval;

            if (!settings.Current.CheckUpdates)
                return;

            await updater.CheckAsync();

            if (updater.State != UpdateState.Available ||
                updater.NewVersion == notifiedVersion || settingsWindow != null ||
                !trayIcon.Visible)
                return;

            notifiedVersion = updater.NewVersion;
            isUpdateNotice = true;
            trayIcon.ShowBalloonTip(
                5000, "PCInfo의 새 버전이 있습니다",
                $"{updater.NewVersion} 버전을 설치하려면 여기를 클릭하세요.",
                ToolTipIcon.Info);
        }

        // 내려받은 뒤 끝내면 설치 프로그램이 파일을 바꾸고 다시 실행한다
        private async void InstallUpdate()
        {
            if (await updater.DownloadAsync())
                ExitThread();
        }

        private void StartSampling()
        {
            startTimer.Stop();
            scheduler.Start();
        }

        protected override void ExitThreadCore()
        {
            // SystemEvents는 정적 이벤트이므로 반드시 해제해야 한다
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.SessionEnding -= OnSessionEnding;
            store.Changed -= RecordDevices;
            settings.Changed -= UpdateDisplayed;

            settingsWindow?.Dispose();
            mainWindow?.Dispose();
            overlays.Dispose();
            startTimer.Dispose();
            updateTimer.Dispose();

            // 숨기지 않고 끝내면 마우스를 올릴 때까지 아이콘이 남는다
            trayIcon.Visible = false;
            trayIcon.Icon?.Dispose();
            trayIcon.Dispose();
            menu.Dispose();

            base.ExitThreadCore();
        }

        private void ShowMainWindow()
        {
            if (mainWindow == null)
            {
                mainWindow = new Form1(store, scheduler, settings, drives, ShowSettings);
                mainWindow.Resize += (s, e) => UpdateDisplayed();
                mainWindow.FormClosed += OnMainWindowClosed;
            }

            BringUp(mainWindow);
            UpdateDisplayed();
            StartSampling();
        }

        private void OnMainWindowClosed(object? sender, FormClosedEventArgs e)
        {
            mainWindow = null;
            UpdateDisplayed();

            if (e.CloseReason != CloseReason.UserClosing ||
                settings.Current.TrayNoticeShown)
                return;

            // 창을 닫으면 끝나던 프로그램이므로 처음 한 번은 알려준다
            isUpdateNotice = false;
            trayIcon.ShowBalloonTip(
                5000, "PCInfo가 계속 실행 중입니다",
                "트레이 아이콘을 두 번 클릭하면 창이 열립니다. " +
                "끝내려면 아이콘을 오른쪽 클릭해 '종료'를 선택하세요.",
                ToolTipIcon.Info);
            settings.Update(s => s with { TrayNoticeShown = true });
        }

        private void ShowSettings()
        {
            if (settingsWindow == null)
            {
                settingsWindow = new SettingsForm(
                    store, settings, autoStart, scheduler.Metrics, overlays,
                    updater, InstallUpdate);
                settingsWindow.FormClosed += (s, e) =>
                {
                    settingsWindow = null;
                    UpdateDisplayed();
                };
            }

            BringUp(settingsWindow);
            UpdateDisplayed();
            StartSampling();
        }

        private static void BringUp(Form window)
        {
            window.Show();

            if (window.WindowState == FormWindowState.Minimized)
                window.WindowState = FormWindowState.Normal;

            window.Activate();
        }

        // 보이는 것에 필요한 항목만 조회한다. 보이는 것이 없으면 조회하지 않는다.
        private void UpdateDisplayed()
        {
            bool settingsOpen = settingsWindow != null;
            bool mainVisible = mainWindow != null &&
                mainWindow.WindowState != FormWindowState.Minimized;
            List<OverlaySettings> visible = settings.Current.VisibleOverlays.ToList();
            bool anyVisible = mainVisible || settingsOpen || visible.Any(o => o.Metrics.Count > 0);

            // 최소화한 주 창만 있으면 값을 지우지 않고 조회만 멈춘다
            bool includeMain = mainVisible || (mainWindow != null && !anyVisible);

            List<DeviceSelection> selections = visible
                .Where(o => o.Metrics.Contains(OverlayContent.Devices))
                .Select(o => o.Devices).ToList();

            if (includeMain)
                selections.Add(settings.Current.MainOverlay.Devices);

            // 설정 창에서는 아직 고르지 않은 기기도 보여야 한다
            scheduler.SetAllowedDevices(
                settingsOpen || selections.Any(s => !s.OnlySelected)
                    ? null
                    : selections.SelectMany(s => s.Selected));
            scheduler.SetDisplayed(
                visible.SelectMany(o => o.Metrics)
                    .Concat(includeMain ? Form1.GetMetrics(drives) : []),
                showDevices: settingsOpen || selections.Count > 0);
            scheduler.SetPaused(isSessionLocked || isSuspended || !anyVisible);
        }

        // 조회 스레드에서 호출된다
        private void RecordDevices()
        {
            IReadOnlyList<WirelessDevice>? devices = store.Current.Devices;

            if (devices == null || ReferenceEquals(devices, recordedDevices))
                return;

            recordedDevices = devices;
            ui.Post(_ => settings.Update(s => s.WithDetectedDevices(devices)), null);
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock)
                isSessionLocked = true;
            else if (e.Reason == SessionSwitchReason.SessionUnlock)
                isSessionLocked = false;

            UpdateDisplayed();
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Suspend)
                isSuspended = true;
            else if (e.Mode == PowerModes.Resume)
                isSuspended = false;

            UpdateDisplayed();
        }

        private void OnSessionEnding(object sender, SessionEndingEventArgs e) =>
            settings.Flush();
    }

    internal static class AppIcon
    {
        // 실행 파일에 포함된 아이콘
        public static Icon Load(int size) =>
            Icon.ExtractIcon(Environment.ProcessPath!, 0, size) ??
            (Icon)SystemIcons.Application.Clone();
    }
}
