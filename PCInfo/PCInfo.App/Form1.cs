using PCInfo.Core;
using PCInfo.Core.Logging;
using PCInfo.Core.Metrics;
using PCInfo.Windows;
using Microsoft.Win32;

namespace PCInfo.App
{
    public partial class Form1 : Form
    {
        // 실시간 사용률 표시 컨트롤
        private readonly Label cpuUsageLabel = CreateLabel("측정 중...", Theme.Number, 42);
        private readonly Label cpuNameLabel = CreateLabel("", Theme.Small, 22, Theme.SubText);
        private readonly MeterBar cpuBar = new();

        private readonly Label ramUsageLabel = CreateLabel("측정 중...", Theme.Number, 42);
        private readonly Label ramDetailLabel = CreateLabel("", Theme.Small, 22, Theme.SubText);
        private readonly MeterBar ramBar = new();

        // 무선 기기, 시스템, 디스크 목록
        private readonly Label deviceCountLabel = CreateLabel("", Theme.Small, 22, Theme.SubText);
        private readonly TableLayoutPanel deviceList = CreateList();
        private readonly TableLayoutPanel systemList = CreateList();
        private readonly TableLayoutPanel diskList = CreateList();

        private readonly Button refreshButton;

        // 최신 값과 조회 일정
        private readonly MetricStore store;
        private readonly Scheduler scheduler;

        // 화면 갱신이 이미 예약되어 있는지 (0 또는 1)
        private int renderPending;

        // 화면에 표시 중인 기기 목록 (바뀌었을 때만 다시 그린다)
        private IReadOnlyList<WirelessDevice>? shownDevices;

        // 아무도 화면을 보지 않는 상태
        private bool isSessionLocked;
        private bool isSuspended;

        public Form1(MetricStore store, Scheduler scheduler)
        {
            this.store = store;
            this.scheduler = scheduler;

            SuspendLayout();

            // 기본 폼
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "PC 정보 확인 프로그램";
            ClientSize = new Size(780, 750);
            MinimumSize = new Size(640, 480);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Background;
            ForeColor = Theme.Text;
            Font = Theme.Body;

            refreshButton = new Button
            {
                Text = "새로고침",
                Size = new Size(104, 36),
                Anchor = AnchorStyles.Right,
                Margin = new Padding(6),
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Accent,
                ForeColor = Color.White,
                Cursor = Cursors.Hand
            };
            refreshButton.FlatAppearance.BorderSize = 0;
            refreshButton.Click += async (s, e) =>
            {
                scheduler.RequestRefresh();
                await RefreshSystemInfoAsync();
            };

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                Padding = new Padding(14)
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

            Label title = CreateLabel("내 PC 시스템 정보", Theme.Title, 44);
            title.Margin = new Padding(6);

            Card deviceCard = CreateCard("무선 기기", deviceCountLabel, deviceList);

            layout.Controls.Add(title, 0, 0);
            layout.Controls.Add(refreshButton, 1, 0);
            layout.Controls.Add(
                CreateCard("CPU 사용률", cpuUsageLabel, cpuBar, cpuNameLabel), 0, 1);
            layout.Controls.Add(
                CreateCard("RAM 사용률", ramUsageLabel, ramBar, ramDetailLabel), 1, 1);
            layout.Controls.Add(deviceCard, 0, 2);
            layout.SetColumnSpan(deviceCard, 2);
            layout.Controls.Add(CreateCard("시스템", systemList), 0, 3);
            layout.Controls.Add(CreateCard("디스크", diskList), 1, 3);

            // 창이 작으면 스크롤
            var scrollPanel = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            scrollPanel.Controls.Add(layout);
            Controls.Add(scrollPanel);

            ResumeLayout(true);

            // 프로그램 실행 시 정보 조회
            Load += async (s, e) =>
            {
                store.Changed += RequestRender;
                SystemEvents.SessionSwitch += OnSessionSwitch;
                SystemEvents.PowerModeChanged += OnPowerModeChanged;

                scheduler.SetDisplayed(
                    [
                        CpuProvider.Load,
                        MemoryProvider.Load, MemoryProvider.Used, MemoryProvider.Total
                    ],
                    showDevices: true);
                scheduler.Start();

                await RefreshSystemInfoAsync();
            };

            // 최소화하면 조회를 멈춘다
            Resize += (s, e) => UpdatePaused();

            // SystemEvents는 정적 이벤트이므로 반드시 해제해야 한다
            FormClosed += (s, e) =>
            {
                store.Changed -= RequestRender;
                SystemEvents.SessionSwitch -= OnSessionSwitch;
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            };
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock)
                isSessionLocked = true;
            else if (e.Reason == SessionSwitchReason.SessionUnlock)
                isSessionLocked = false;

            UpdatePaused();
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Suspend)
                isSuspended = true;
            else if (e.Mode == PowerModes.Resume)
                isSuspended = false;

            UpdatePaused();
        }

        private void UpdatePaused() => scheduler.SetPaused(
            isSessionLocked || isSuspended ||
            WindowState == FormWindowState.Minimized);

        private static Label CreateLabel(
            string text, Font font, int height, Color? color = null)
        {
            return new Label
            {
                Text = text,
                Font = font,
                ForeColor = color ?? Theme.Text,
                BackColor = Color.Transparent,
                AutoSize = false,
                AutoEllipsis = true,
                UseMnemonic = false,
                Height = height,
                Margin = Padding.Empty,
                TextAlign = ContentAlignment.MiddleLeft,
                Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top
            };
        }

        private static TableLayoutPanel CreateList()
        {
            var list = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                BackColor = Theme.Card,
                Margin = Padding.Empty,
                Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top
            };
            list.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            return list;
        }

        private static Card CreateCard(string heading, params Control[] contents)
        {
            var card = new Card();
            card.Controls.Add(CreateLabel(heading, Theme.Heading, 28));
            card.Controls.AddRange(contents);

            return card;
        }

        // 목록 내용 교체 (기존 컨트롤은 해제)
        private static void ReplaceItems(
            TableLayoutPanel list, IEnumerable<Control> items)
        {
            Control[] old = list.Controls.Cast<Control>().ToArray();

            list.SuspendLayout();
            list.Controls.Clear();
            list.Controls.AddRange(items.ToArray());
            list.ResumeLayout(true);

            foreach (Control control in old)
                control.Dispose();
        }

        // 실행 중에 만드는 컨트롤은 자동 배율이 적용되지 않으므로 높이를 직접 변환
        private Label CreateItemLabel(
            string text, Font font, int height, Color? color = null) =>
            CreateLabel(text, font, LogicalToDeviceUnits(height), color);

        // 사양과 디스크 정보 새로고침
        private async Task RefreshSystemInfoAsync()
        {
            refreshButton.Enabled = false;

            try
            {
                await LoadPCInfoAsync();
            }
            finally
            {
                refreshButton.Enabled = true;
            }
        }

        // 값이 바뀌었다는 알림. 조회 스레드에서 호출된다.
        // 화면이 바쁠 때 갱신이 쌓이지 않도록 한 번만 예약한다.
        private void RequestRender()
        {
            if (Interlocked.Exchange(ref renderPending, 1) == 1)
                return;

            try
            {
                BeginInvoke(() =>
                {
                    Volatile.Write(ref renderPending, 0);

                    if (!IsDisposed)
                        Render(store.Current);
                });
            }
            catch (InvalidOperationException)
            {
                // 창이 닫히는 중
            }
        }

        private void Render(MetricSnapshot snapshot)
        {
            RenderUsage(snapshot, CpuProvider.Load, cpuUsageLabel, cpuBar);
            RenderUsage(snapshot, MemoryProvider.Load, ramUsageLabel, ramBar);

            if (snapshot.Values.GetValueOrDefault(MemoryProvider.Used) is { } used &&
                snapshot.Values.GetValueOrDefault(MemoryProvider.Total) is { } total)
            {
                ramDetailLabel.Text =
                    $"{ByteFormat.Format((ulong)used)} 사용 중 / " +
                    $"전체 {ByteFormat.Format((ulong)total)}";
            }

            if (snapshot.Devices is { } devices)
                RenderDevices(devices);
        }

        private static void RenderUsage(
            MetricSnapshot snapshot, string id, Label label, MeterBar bar)
        {
            // 아직 읽지 않았으면 "측정 중..."을 그대로 둔다
            if (!snapshot.Values.TryGetValue(id, out double? value))
                return;

            label.Text = value is { } percent ? $"{percent:F1}%" : "—";
            bar.SetPercent(value ?? 0);
        }

        private void RenderDevices(IReadOnlyList<WirelessDevice> devices)
        {
            if (ReferenceEquals(devices, shownDevices))
                return;

            shownDevices = devices;

            deviceCountLabel.Text = devices.Count == 0
                ? "표시할 무선 기기가 없습니다."
                : $"{devices.Count(d => d.IsConnected)}대 연결됨 / 전체 {devices.Count}대";

            ReplaceItems(deviceList, devices.Select(d => new DeviceRow(d)));
        }

        // PC 정보 조회
        private async Task LoadPCInfoAsync()
        {
            try
            {
                SystemInfo info = await Task.Run(SystemInfoReader.Read);

                if (IsDisposed)
                    return;

                cpuNameLabel.Text = info.Cpu;

                var system = new List<Control>();

                AddInfo(system, "GPU", info.Gpus.Count > 0
                    ? info.Gpus
                    : ["정보 없음"]);
                AddInfo(system, "운영체제",
                    [info.OsName, "버전 " + info.OsVersion]);

                ReplaceItems(systemList, system);
                ReplaceItems(diskList, info.Disks.SelectMany(CreateDiskItems));
            }
            catch (Exception ex)
            {
                Log.Error("PC 정보를 조회하지 못했습니다.", ex);

                if (IsDisposed)
                    return;

                ReplaceItems(systemList,
                    [CreateItemLabel("정보 조회 오류: " + ex.Message, Theme.Body, 24)]);
                ReplaceItems(diskList, []);
            }
        }

        private void AddInfo(
            List<Control> items, string caption, IReadOnlyList<string> values)
        {
            items.Add(CreateItemLabel(caption, Theme.Small, 22, Theme.SubText));

            foreach (string value in values)
                items.Add(CreateItemLabel(value, Theme.Body, 24));

            items[^1].Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(8));
        }

        private IEnumerable<Control> CreateDiskItems(DiskInfo disk)
        {
            double used = disk.Size > 0
                ? 100.0 * (disk.Size - disk.Free) / disk.Size
                : 0;

            yield return CreateItemLabel(
                $"{disk.Drive}  {ByteFormat.Format(disk.Free)} 남음 / 전체 {ByteFormat.Format(disk.Size)}",
                Theme.Body, 24);

            var bar = new MeterBar
            {
                Height = LogicalToDeviceUnits(8),
                Margin = new Padding(3, 0, 3, LogicalToDeviceUnits(10))
            };
            bar.SetPercent(used);

            yield return bar;
        }
    }
}
