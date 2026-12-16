using System.Runtime.InteropServices;
using Microsoft.Win32;
using PCInfo.Core.Metrics;
using PCInfo.Core.Overlay;
using PCInfo.Core.Settings;

namespace PCInfo.App
{
    // 설정대로 오버레이 창을 만들고 최신 값을 그린다.
    // 사용자가 창을 움직이면 설정을 바꾸고, 설정이 바뀌면 창에 다시 반영한다.
    internal sealed class OverlayManager : IDisposable
    {
        // 편집 중에는 잘 보이도록 이보다 투명하게 하지 않는다
        private const double MinEditOpacity = 0.6;

        private static readonly IReadOnlyList<OverlayRow> EmptyRows =
            [new OverlayRow("표시할 항목이 없습니다", "")];

        private readonly MetricStore store;
        private readonly SettingsStore settings;
        private readonly IReadOnlyDictionary<string, MetricDescriptor> metrics;
        private readonly SynchronizationContext ui;
        private readonly Action openSettings;

        private readonly Dictionary<string, OverlayWindow> windows = new();
        private readonly EditHotkey hotkey = new();
        private readonly ContextMenuStrip menu = new();

        // 모니터를 꽂은 직후에는 배치가 여러 번 바뀌므로 잠시 뒤에 다시 맞춘다
        private readonly System.Windows.Forms.Timer settleTimer = new() { Interval = 1500 };

        private bool isEditing;
        private bool isDisposed;

        // 화면 갱신이 이미 예약되어 있는지 (0 또는 1)
        private int syncPending;

        public OverlayManager(
            MetricStore store, SettingsStore settings,
            IEnumerable<MetricDescriptor> metrics,
            SynchronizationContext ui, Action openSettings)
        {
            this.store = store;
            this.settings = settings;
            this.metrics = metrics.ToDictionary(m => m.Id);
            this.ui = ui;
            this.openSettings = openSettings;

            hotkey.Pressed += () => IsEditing = !IsEditing;
            settleTimer.Tick += (s, e) =>
            {
                settleTimer.Stop();
                Sync();
            };

            store.Changed += RequestSync;
            settings.Changed += Sync;
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            SystemEvents.UserPreferenceChanged += OnPreferenceChanged;

            Sync();
        }

        // 끌어서 옮기고 크기를 바꿀 수 있는 상태
        public bool IsEditing
        {
            get => isEditing;
            set
            {
                if (isEditing == value)
                    return;

                isEditing = value;

                // 숨겨져 있으면 편집할 수 없으므로 보이게 한다
                if (value && !settings.Current.VisibleOverlays.Any())
                    settings.Update(s => (s with { ShowOverlays = true })
                        .WithOverlay(s.MainOverlay.Id, o => o with { Enabled = true }));
                else
                    Sync();
            }
        }

        // 다른 프로그램이 같은 단축키를 쓰고 있어 등록하지 못함
        public bool IsHotkeyTaken => hotkey.IsTaken;

        public void Dispose()
        {
            isDisposed = true;

            store.Changed -= RequestSync;
            settings.Changed -= Sync;
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;

            foreach (OverlayWindow window in windows.Values)
                window.Dispose();

            windows.Clear();
            hotkey.Dispose();
            settleTimer.Dispose();
            menu.Dispose();
        }

        // 조회 스레드에서 호출된다
        private void RequestSync()
        {
            if (Interlocked.Exchange(ref syncPending, 1) == 0)
            {
                ui.Post(_ =>
                {
                    Volatile.Write(ref syncPending, 0);
                    Sync();
                }, null);
            }
        }

        private void OnDisplayChanged(object? sender, EventArgs e)
        {
            Sync();
            settleTimer.Stop();
            settleTimer.Start();
        }

        // 작업 표시줄의 위치나 크기가 바뀐 경우
        private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.Desktop)
                Sync();
        }

        private void Sync()
        {
            if (isDisposed)
                return;

            hotkey.SetEnabled(settings.Current.EditHotkey);

            var used = new HashSet<string>();

            foreach (OverlaySettings overlay in settings.Current.VisibleOverlays)
            {
                IReadOnlyList<OverlayRow> rows = GetRows(overlay);

                if (rows.Count == 0)
                    continue;

                used.Add(overlay.Id);

                if (!windows.TryGetValue(overlay.Id, out OverlayWindow? window))
                    windows[overlay.Id] = window = CreateWindow(overlay.Id);

                Screen screen = FindScreen(overlay.Monitor);
                double scale = overlay.Scale * GetDpiScale(screen);

                window.Update(new OverlayFrame(
                    rows, scale,
                    isEditing ? Math.Max(overlay.Opacity, MinEditOpacity) : overlay.Opacity,
                    OverlayPlacement.Locate(
                        screen.WorkingArea, OverlayRenderer.Measure(rows, scale), overlay),
                    overlay.ClickThrough && !isEditing, isEditing));
            }

            foreach (string id in windows.Keys.Except(used).ToList())
            {
                windows.Remove(id, out OverlayWindow? window);
                window!.Dispose();
            }
        }

        private IReadOnlyList<OverlayRow> GetRows(OverlaySettings overlay)
        {
            MetricSnapshot snapshot = store.Current;
            IReadOnlyList<OverlayRow> rows = OverlayContent.Build(
                overlay,
                snapshot with
                {
                    Devices = snapshot.Devices is { } devices
                        ? settings.Current.ApplyAliases(devices) : null
                },
                metrics);

            return rows.Count == 0 && isEditing ? EmptyRows : rows;
        }

        private OverlayWindow CreateWindow(string id)
        {
            var window = new OverlayWindow();

            window.Moved += bounds => Place(
                id, Screen.FromRectangle(bounds), bounds.Location, scale: null);
            window.Resized += scale =>
            {
                if (settings.Current.Overlays.FirstOrDefault(o => o.Id == id) is not { } overlay)
                    return;

                // 왼쪽 위를 고정하고 크기만 바꾼다
                Screen screen = FindScreen(overlay.Monitor);
                double current = overlay.Scale * GetDpiScale(screen);
                Point location = OverlayPlacement.Locate(
                    screen.WorkingArea,
                    OverlayRenderer.Measure(GetRows(overlay), current), overlay);

                Place(id, null, location, scale / GetDpiScale(screen));
            };
            window.MenuRequested += (point, row) => ShowMenu(id, window, point, row);

            return window;
        }

        // 위치(와 배율)를 설정에 저장한다. 창은 설정이 바뀌었다는 알림으로 다시 그려진다.
        // moved가 null이면 저장된 모니터를 바꾸지 않는다. 지금 빠져 있는 모니터를
        // 기억해 두어야 다시 연결했을 때 돌아갈 수 있다.
        private void Place(string id, Screen? moved, Point location, double? scale)
        {
            settings.Update(s => s.WithOverlay(id, overlay =>
            {
                overlay = overlay with
                {
                    Monitor = moved?.DeviceName ?? overlay.Monitor,
                    Scale = Math.Clamp(
                        scale ?? overlay.Scale,
                        OverlaySettings.MinScale, OverlaySettings.MaxScale)
                };

                Screen screen = FindScreen(overlay.Monitor);
                Size size = OverlayRenderer.Measure(
                    GetRows(overlay), overlay.Scale * GetDpiScale(screen));

                return OverlayPlacement.MoveTo(
                    overlay, screen.WorkingArea, size, location);
            }));
        }

        private void ShowMenu(
            string id, OverlayWindow window, Point point, OverlayRow? row)
        {
            menu.Items.Clear();

            if (row?.DeviceId is { } deviceId)
            {
                ToolStripItem hide = menu.Items.Add(
                    $"'{row.Label.Replace("&", "&&")}' 숨기기");
                hide.Click += (s, e) =>
                    settings.Update(current => current.WithDeviceHidden(id, deviceId));
                menu.Items.Add(new ToolStripSeparator());
            }

            menu.Items.Add(
                isEditing ? "편집 끝내기" : "위치와 크기 편집", null,
                (s, e) => IsEditing = !IsEditing);
            menu.Items.Add("설정", null, (s, e) => openSettings());

            window.BringToFront();
            menu.Show(point);
        }

        // 저장된 모니터가 지금 없으면 임시로 기본 모니터를 쓴다.
        // 설정은 그대로 두므로 다시 연결되면 원래 모니터로 돌아간다.
        private static Screen FindScreen(string? monitor) =>
            Screen.AllScreens.FirstOrDefault(s => s.DeviceName == monitor) ??
            Screen.PrimaryScreen ?? Screen.AllScreens[0];

        private static double GetDpiScale(Screen screen)
        {
            nint monitor = MonitorFromPoint(screen.Bounds.Location, 2); // NEAREST

            return GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0
                ? dpi / 96.0 : 1;
        }

        [DllImport("user32.dll")]
        private static extern nint MonitorFromPoint(Point point, uint flags);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(
            nint monitor, int type, out uint x, out uint y);

        // 편집 모드를 바꾸는 전역 단축키 (Ctrl+Alt+O).
        // 키 입력을 가로채지 않고 Windows에 등록만 한다.
        private sealed class EditHotkey : NativeWindow, IDisposable
        {
            private bool enabled;
            private bool registered;

            public event Action? Pressed;

            public bool IsTaken => enabled && !registered;

            public void SetEnabled(bool value)
            {
                if (enabled == value)
                    return;

                enabled = value;

                if (value)
                {
                    if (Handle == 0)
                        CreateHandle(new CreateParams { Parent = -3 }); // HWND_MESSAGE

                    // MOD_ALT | MOD_CONTROL | MOD_NOREPEAT
                    registered = RegisterHotKey(Handle, 1, 0x1 | 0x2 | 0x4000, (uint)Keys.O);
                }
                else if (registered)
                {
                    UnregisterHotKey(Handle, 1);
                    registered = false;
                }
            }

            public void Dispose()
            {
                SetEnabled(false);
                DestroyHandle();
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x312) // WM_HOTKEY
                    Pressed?.Invoke();

                base.WndProc(ref m);
            }

            [DllImport("user32.dll")]
            private static extern bool RegisterHotKey(
                nint window, int id, uint modifiers, uint key);

            [DllImport("user32.dll")]
            private static extern bool UnregisterHotKey(nint window, int id);
        }
    }
}
