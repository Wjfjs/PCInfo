using System.Diagnostics;
using System.Security;
using PCInfo.Core;
using PCInfo.Core.Logging;
using PCInfo.Core.Metrics;
using PCInfo.Core.Settings;
using PCInfo.Windows;

namespace PCInfo.App
{
    // 설정 창. 바꾸는 즉시 적용되므로 저장 버튼이 없다.
    internal sealed class SettingsForm : Form
    {
        private readonly MetricStore store;
        private readonly SettingsStore settings;
        private readonly AutoStart autoStart;

        private readonly CheckBox autoStartBox = CreateCheckBox(
            "Windows를 시작할 때 자동으로 실행");
        private readonly Label autoStartNote = CreateNote(
            "Windows의 시작 앱 설정에서 꺼져 있어 실행되지 않습니다.");
        private readonly LinkLabel autoStartLink = new()
        {
            Text = "Windows 시작 앱 설정 열기",
            Font = Theme.Small,
            AutoSize = true,
            Margin = new Padding(20, 0, 3, 0),
            LinkColor = Theme.Accent
        };

        private readonly RadioButton allDevices = CreateRadio("감지된 모든 기기");
        private readonly RadioButton onlySelected = CreateRadio("선택한 기기만");
        private readonly CheckBox hideDisconnected = CreateCheckBox(
            "연결이 끊긴 기기는 숨기기");
        private readonly Label noDevices = CreateNote("아직 감지된 기기가 없습니다.");
        private readonly TableLayoutPanel deviceList = CreateList();

        // 표시 중인 기기. 보는 동안 순서가 바뀌지 않도록 새 기기는 끝에 붙인다.
        private readonly List<(string Id, CheckBox Box)> deviceBoxes = new();

        // 창을 열 때 이미 알던 기기. 여기에 없으면 새로 발견한 기기다.
        private readonly HashSet<string> knownAtOpen;

        // 코드에서 값을 바꾸는 동안에는 사용자가 바꾼 것으로 처리하지 않는다
        private bool updating;
        private int renderPending;

        public SettingsForm(MetricStore store, SettingsStore settings, AutoStart autoStart)
        {
            this.store = store;
            this.settings = settings;
            this.autoStart = autoStart;
            knownAtOpen = settings.Current.KnownDevices.Select(d => d.Id).ToHashSet();

            SuspendLayout();

            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "PCInfo 설정";
            Icon = AppIcon.Load(SystemInformation.IconSize.Width);
            ClientSize = new Size(480, 520);
            MinimumSize = new Size(400, 360);
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            BackColor = Theme.Background;
            ForeColor = Theme.Text;
            Font = Theme.Body;

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                Padding = new Padding(14)
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.Controls.Add(CreateCard(
                "일반", autoStartBox, autoStartNote, autoStartLink));
            layout.Controls.Add(CreateCard(
                "표시할 무선 기기",
                allDevices, onlySelected, deviceList, noDevices, hideDisconnected));

            var scrollPanel = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            scrollPanel.Controls.Add(layout);
            Controls.Add(scrollPanel);

            ResumeLayout(true);

            autoStartBox.CheckedChanged += (s, e) => ChangeAutoStart();
            autoStartLink.LinkClicked += (s, e) => OpenStartupSettings();
            onlySelected.CheckedChanged += (s, e) => ChangeMode();
            hideDisconnected.CheckedChanged += (s, e) =>
            {
                if (!updating)
                    ChangeDevices(d => d with { HideDisconnected = hideDisconnected.Checked });
            };

            // Windows 설정에서 바꾸고 돌아왔을 수 있으므로 매번 다시 읽는다
            Activated += (s, e) => ShowAutoStart();

            Load += (s, e) =>
            {
                store.Changed += RequestRender;
                settings.Changed += Render;
                Render();
            };
            FormClosed += (s, e) =>
            {
                store.Changed -= RequestRender;
                settings.Changed -= Render;
            };
        }

        private void ShowAutoStart()
        {
            AutoStartState state;

            try
            {
                state = autoStart.GetState();
            }
            catch (Exception ex) when (IsRegistryError(ex))
            {
                Log.Error("자동 실행 상태를 읽지 못했습니다.", ex);
                state = AutoStartState.Off;
            }

            updating = true;
            autoStartBox.Checked = state != AutoStartState.Off;
            updating = false;

            autoStartNote.Visible = autoStartLink.Visible =
                state == AutoStartState.DisabledByWindows;
        }

        private void ChangeAutoStart()
        {
            if (updating)
                return;

            try
            {
                autoStart.SetEnabled(autoStartBox.Checked);
            }
            catch (Exception ex) when (IsRegistryError(ex))
            {
                Log.Error("자동 실행을 바꾸지 못했습니다.", ex);
                MessageBox.Show(
                    this, "자동 실행 설정을 바꾸지 못했습니다.\n" + ex.Message,
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            ShowAutoStart();
        }

        private static bool IsRegistryError(Exception ex) =>
            ex is UnauthorizedAccessException or SecurityException or IOException;

        private static void OpenStartupSettings()
        {
            using Process? process = Process.Start(
                new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true });
        }

        private void ChangeMode()
        {
            if (updating)
                return;

            ChangeDevices(d => d with
            {
                OnlySelected = onlySelected.Checked,
                // 처음 켤 때 기기가 모두 사라지지 않도록 지금 목록에서 시작한다
                Selected = onlySelected.Checked && d.Selected.Count == 0
                    ? deviceBoxes.Select(b => b.Id).ToList()
                    : d.Selected
            });
        }

        private void ChangeSelected(string id, bool selected) =>
            ChangeDevices(d => d with
            {
                Selected = selected
                    ? [.. d.Selected.Where(s => s != id), id]
                    : d.Selected.Where(s => s != id).ToList()
            });

        private void ChangeDevices(Func<DeviceSelection, DeviceSelection> change) =>
            settings.Update(s => s.WithMainOverlay(
                s.MainOverlay with { Devices = change(s.MainOverlay.Devices) }));

        // 조회 스레드에서 호출된다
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
                        Render();
                });
            }
            catch (InvalidOperationException)
            {
                // 창이 닫히는 중
            }
        }

        private void Render()
        {
            DeviceSelection selection = settings.Current.MainOverlay.Devices;
            IReadOnlyList<WirelessDevice> present = store.Current.Devices ?? [];
            IReadOnlyList<KnownDevice> known = settings.Current.KnownDevices;

            updating = true;

            onlySelected.Checked = selection.OnlySelected;
            allDevices.Checked = !selection.OnlySelected;
            hideDisconnected.Checked = selection.HideDisconnected;

            // 감지된 기기(연결된 것이 먼저)를 위에, 전에 본 기기를 아래에 놓는다
            foreach (string id in present.Select(d => d.Id)
                .Concat(known.Select(k => k.Id))
                .Except(deviceBoxes.Select(b => b.Id)).ToList())
                AddDevice(id);

            foreach ((string id, CheckBox box) in deviceBoxes)
            {
                WirelessDevice? device = present.FirstOrDefault(d => d.Id == id);
                string name = device?.Name ??
                    known.FirstOrDefault(k => k.Id == id)?.Name ?? id;

                // 이름이 같은 기기가 있으면 ID의 끝자리로 구분한다
                if (known.Count(k => k.Name == name) > 1)
                    name += $" ({id[^Math.Min(4, id.Length)..]})";

                string status = device is { IsConnected: true }
                    ? DeviceRow.GetConnectionText(device.Connection)
                    : "연결 안 됨";

                bool isNew = selection.OnlySelected &&
                    knownAtOpen.Count > 0 && !knownAtOpen.Contains(id);

                box.Text = $"{name}  —  {status}" + (isNew ? "  (새 기기)" : "");
                box.Checked = !selection.OnlySelected || selection.Selected.Contains(id);
                box.Enabled = selection.OnlySelected;
            }

            noDevices.Visible = deviceBoxes.Count == 0;
            updating = false;
        }

        private void AddDevice(string id)
        {
            CheckBox box = CreateCheckBox("");
            box.Height = LogicalToDeviceUnits(26);
            box.Margin = new Padding(LogicalToDeviceUnits(20), 0, 0, 0);
            box.CheckedChanged += (s, e) =>
            {
                if (!updating)
                    ChangeSelected(id, box.Checked);
            };

            deviceBoxes.Add((id, box));
            deviceList.Controls.Add(box);
        }

        private static CheckBox CreateCheckBox(string text) => new()
        {
            Text = text,
            AutoSize = false,
            AutoEllipsis = true,
            UseMnemonic = false,
            Height = 28,
            BackColor = Theme.Card,
            Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top
        };

        private static RadioButton CreateRadio(string text) => new()
        {
            Text = text,
            AutoSize = false,
            Height = 28,
            Margin = new Padding(3, 0, 3, 0),
            BackColor = Theme.Card,
            Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top
        };

        private static Label CreateNote(string text) => new()
        {
            Text = text,
            Font = Theme.Small,
            ForeColor = Theme.SubText,
            BackColor = Theme.Card,
            AutoSize = true,
            Margin = new Padding(20, 2, 3, 2),
            Visible = false
        };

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
            card.Controls.Add(new Label
            {
                Text = heading,
                Font = Theme.Heading,
                BackColor = Theme.Card,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 6)
            });
            card.Controls.AddRange(contents);

            return card;
        }
    }
}
