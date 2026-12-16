using System.Diagnostics;
using PCInfo.Core;
using PCInfo.Core.Logging;
using PCInfo.Core.Metrics;
using PCInfo.Core.Overlay;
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
        private readonly OverlayManager overlays;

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

        private readonly CheckBox editHotkeyBox = CreateCheckBox(
            "Ctrl+Alt+O로 오버레이 편집 모드 켜고 끄기");
        private readonly Label editHotkeyNote = CreateNote(
            "다른 앱이 사용 중이라 이 단축키를 쓸 수 없습니다.");

        // 설정할 오버레이. 아래의 항목은 모두 여기서 고른 오버레이에 적용된다.
        private readonly ComboBox overlayBox = CreateComboBox("설정할 오버레이");
        private readonly Button addButton = CreateButton("추가");
        private readonly Button removeButton = CreateButton("삭제");
        private readonly CheckBox enabledBox = CreateCheckBox("이 오버레이 표시");
        private readonly ComboBox monitorBox = CreateComboBox("모니터");
        private readonly ComboBox anchorBox = CreateComboBox("기준 모서리");
        private readonly SliderRow scaleSlider = new("크기",
            (int)(OverlaySettings.MinScale * 100), (int)(OverlaySettings.MaxScale * 100));
        private readonly SliderRow opacitySlider = new("불투명도",
            (int)(OverlaySettings.MinOpacity * 100), (int)(OverlaySettings.MaxOpacity * 100));

        // 절반을 넘으면 반대쪽 모서리가 더 가깝다
        private readonly SliderRow offsetXSlider = new("가로 여백", 0, 50);
        private readonly SliderRow offsetYSlider = new("세로 여백", 0, 50);
        private readonly CheckBox clickThroughBox = CreateCheckBox(
            "마우스 클릭을 아래 창으로 통과");
        private readonly Button editButton = CreateButton("끌어서 위치와 크기 편집");

        private readonly TableLayoutPanel metricList = CreateList();
        private readonly List<(string Id, CheckBox Box)> metricBoxes = new();

        private string overlayId;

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

        private readonly Updater updater;
        private readonly Label versionLabel = CreateText();
        private readonly Label updateStatus = CreateText();
        private readonly Button updateButton = CreateButton("업데이트 확인");
        private readonly CheckBox checkUpdatesBox = CreateCheckBox(
            "하루에 한 번 새 버전 확인 (GitHub에 접속)");
        private readonly LinkLabel releasesLink = new()
        {
            Text = "버전별 변경 내용 보기",
            Font = Theme.Small,
            AutoSize = true,
            Margin = new Padding(3, 4, 3, 0),
            LinkColor = Theme.Accent
        };

        // 코드에서 값을 바꾸는 동안에는 사용자가 바꾼 것으로 처리하지 않는다
        private bool updating;
        private int renderPending;

        public SettingsForm(
            MetricStore store, SettingsStore settings, AutoStart autoStart,
            IReadOnlyList<MetricDescriptor> metrics, OverlayManager overlays,
            Updater updater, Action installUpdate)
        {
            this.updater = updater;
            this.overlays = overlays;
            overlayId = settings.Current.MainOverlay.Id;
            this.store = store;
            this.settings = settings;
            this.autoStart = autoStart;
            knownAtOpen = settings.Current.KnownDevices.Select(d => d.Id).ToHashSet();

            SuspendLayout();

            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "PCInfo 설정";
            Icon = AppIcon.Load(SystemInformation.IconSize.Width);
            ClientSize = new Size(540, 820);
            MinimumSize = new Size(460, 360);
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
                "일반", autoStartBox, autoStartNote, autoStartLink,
                editHotkeyBox, editHotkeyNote));
            layout.Controls.Add(CreateCard(
                "오버레이",
                CreateRow(overlayBox, addButton, removeButton),
                enabledBox,
                CreateRow(CreateCaption("모니터"), monitorBox),
                CreateRow(CreateCaption("기준 모서리"), anchorBox),
                offsetXSlider, offsetYSlider, scaleSlider, opacitySlider,
                clickThroughBox, editButton));
            layout.Controls.Add(CreateCard("표시할 항목", metricList));
            layout.Controls.Add(CreateCard(
                "표시할 무선 기기",
                allDevices, onlySelected, deviceList, noDevices, hideDisconnected));
            layout.Controls.Add(CreateCard(
                "버전", versionLabel, updateStatus, updateButton,
                checkUpdatesBox, releasesLink));

            var scrollPanel = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            scrollPanel.Controls.Add(layout);
            Controls.Add(scrollPanel);

            // 기기 이름 옆에 "이름 변경"을 놓는다
            deviceList.ColumnCount = 2;
            deviceList.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            AddMetrics(metrics);
            anchorBox.Items.AddRange(["왼쪽 위", "오른쪽 위", "왼쪽 아래", "오른쪽 아래"]);

            ResumeLayout(true);

            autoStartBox.CheckedChanged += (s, e) => ChangeAutoStart();
            autoStartLink.LinkClicked += (s, e) => OpenLink("ms-settings:startupapps");
            onlySelected.CheckedChanged += (s, e) => ChangeMode();
            ConnectOverlayControls();
            updateButton.Click += async (s, e) =>
            {
                if (updater.State == UpdateState.Available)
                    installUpdate();
                else
                    await updater.CheckAsync();
            };
            checkUpdatesBox.CheckedChanged += (s, e) =>
            {
                if (!updating)
                    settings.Update(c => c with { CheckUpdates = checkUpdatesBox.Checked });
            };
            releasesLink.LinkClicked += (s, e) => OpenLink(Updater.ReleasesUrl);
            hideDisconnected.CheckedChanged += (s, e) =>
            {
                if (!updating)
                    ChangeDevices(d => d with { HideDisconnected = hideDisconnected.Checked });
            };

            // Windows 설정에서 바꾸고 돌아왔을 수 있으므로 매번 다시 읽는다
            Activated += (s, e) =>
            {
                ShowAutoStart();
                Render();
            };

            Load += (s, e) =>
            {
                // 화면이 작아도 창이 작업 영역을 벗어나지 않게 한다
                Rectangle area = Screen.FromControl(this).WorkingArea;

                if (Height > area.Height)
                    Bounds = new Rectangle(Left, area.Top, Width, area.Height);

                store.Changed += RequestRender;
                settings.Changed += Render;
                updater.Changed += RenderUpdate;
                Render();
                RenderUpdate();
            };
            FormClosed += (s, e) =>
            {
                store.Changed -= RequestRender;
                settings.Changed -= Render;
                updater.Changed -= RenderUpdate;
            };
        }

        private void RenderUpdate()
        {
            UpdateState state = updater.State;

            versionLabel.Text = $"PCInfo {Updater.CurrentVersion}";
            updateStatus.Text = state switch
            {
                UpdateState.NotInstalled => "설치 파일로 설치한 버전에서만 업데이트할 수 있습니다.",
                UpdateState.Checking => "확인하는 중입니다...",
                UpdateState.UpToDate => "최신 버전입니다.",
                UpdateState.Available => $"새 버전 {updater.NewVersion}을(를) 설치할 수 있습니다.",
                UpdateState.Downloading => $"내려받는 중입니다... {updater.Progress}%",
                UpdateState.Failed => "업데이트하지 못했습니다. 인터넷 연결을 확인하고 다시 시도하세요.",
                _ => ""
            };
            updateStatus.Visible = updateStatus.Text != "";
            updateButton.Text = state == UpdateState.Available
                ? "설치하고 다시 시작" : "업데이트 확인";
            updateButton.Enabled = state is not (UpdateState.NotInstalled or
                UpdateState.Checking or UpdateState.Downloading);
            checkUpdatesBox.Enabled = state != UpdateState.NotInstalled;
        }

        private OverlaySettings Overlay =>
            settings.Current.Overlays.FirstOrDefault(o => o.Id == overlayId) ??
            settings.Current.MainOverlay;

        private void ChangeOverlay(Func<OverlaySettings, OverlaySettings> change)
        {
            if (!updating)
                settings.Update(s => s.WithOverlay(overlayId, change));
        }

        private void ConnectOverlayControls()
        {
            editHotkeyBox.CheckedChanged += (s, e) =>
            {
                if (!updating)
                    settings.Update(c => c with { EditHotkey = editHotkeyBox.Checked });
            };

            overlayBox.SelectedIndexChanged += (s, e) =>
            {
                if (updating)
                    return;

                overlayId = settings.Current.Overlays[overlayBox.SelectedIndex].Id;
                Render();
            };
            addButton.Click += (s, e) =>
            {
                // 아직 오버레이가 없는 모니터에 먼저 놓는다
                string? monitor = Screen.AllScreens.Select(m => m.DeviceName)
                    .Except(settings.Current.Overlays.Select(
                        o => o.Monitor ?? Screen.PrimaryScreen?.DeviceName ?? ""))
                    .FirstOrDefault();

                settings.Update(c => c.WithNewOverlay(monitor, out overlayId));
            };
            removeButton.Click += (s, e) =>
            {
                if (MessageBox.Show(
                    this, $"'{overlayBox.Text}'를 삭제할까요?", Text,
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                    return;

                string removed = overlayId;
                overlayId = settings.Current.Overlays.First(o => o.Id != removed).Id;
                settings.Update(c => c.WithoutOverlay(removed));
            };

            enabledBox.CheckedChanged += (s, e) =>
                ChangeOverlay(o => o with { Enabled = enabledBox.Checked });
            monitorBox.SelectedIndexChanged += (s, e) => ChangeOverlay(
                o => o with { Monitor = ((MonitorItem)monitorBox.SelectedItem!).DeviceName });
            anchorBox.SelectedIndexChanged += (s, e) =>
                ChangeOverlay(o => o with { Anchor = (OverlayAnchor)anchorBox.SelectedIndex });
            offsetXSlider.ValueChanged += v => ChangeOverlay(o => o with { OffsetX = v / 100.0 });
            offsetYSlider.ValueChanged += v => ChangeOverlay(o => o with { OffsetY = v / 100.0 });
            scaleSlider.ValueChanged += v => ChangeOverlay(o => o with { Scale = v / 100.0 });
            opacitySlider.ValueChanged += v => ChangeOverlay(o => o with { Opacity = v / 100.0 });
            clickThroughBox.CheckedChanged += (s, e) =>
                ChangeOverlay(o => o with { ClickThrough = clickThroughBox.Checked });
            editButton.Click += (s, e) =>
            {
                overlays.IsEditing = !overlays.IsEditing;
                Render();
            };
        }

        // 등록된 공급자의 항목으로 목록을 만든다. 새 센서를 추가해도 고칠 필요가 없다.
        private void AddMetrics(IReadOnlyList<MetricDescriptor> metrics)
        {
            metricList.ColumnCount = 2;
            metricList.ColumnStyles.Clear();
            metricList.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            metricList.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

            foreach ((string id, string name) in metrics
                .Select(m => (m.Id, m.DisplayName))
                .Append((OverlayContent.Devices, "무선 기기")))
            {
                CheckBox box = CreateCheckBox(name);
                box.CheckedChanged += (s, e) => ChangeMetrics();
                metricBoxes.Add((id, box));
                metricList.Controls.Add(box);
            }

            CheckBox cpuTemperature = CreateCheckBox("CPU 온도 (사용할 수 없음)");
            cpuTemperature.Enabled = false;
            metricList.Controls.Add(cpuTemperature);
        }

        private void ChangeMetrics() => ChangeOverlay(o => o with
        {
            // 목록의 순서대로 표시한다. 지금 없는 항목(빠진 드라이브 등)은 남겨 둔다
            Metrics = metricBoxes.Where(m => m.Box.Checked).Select(m => m.Id)
                .Concat(o.Metrics.Except(metricBoxes.Select(m => m.Id))).ToList()
        });

        private void RenderOverlay()
        {
            OverlaySettings overlay = Overlay;
            IReadOnlyList<OverlaySettings> all = settings.Current.Overlays;

            // 오버레이에서 바로 바꾸거나 삭제했을 수 있다
            overlayId = overlay.Id;

            SetItems(overlayBox, all.Select((o, i) => (object)$"오버레이 {i + 1}").ToList());
            overlayBox.SelectedIndex = all.ToList().FindIndex(o => o.Id == overlay.Id);
            removeButton.Enabled = all.Count > 1;

            List<object> monitors = MonitorItem.List(overlay.Monitor);
            SetItems(monitorBox, monitors);
            monitorBox.SelectedIndex = monitors.FindIndex(
                m => ((MonitorItem)m).DeviceName == overlay.Monitor);

            editHotkeyBox.Checked = settings.Current.EditHotkey;
            editHotkeyNote.Visible = overlays.IsHotkeyTaken;
            enabledBox.Checked = overlay.Enabled;
            anchorBox.SelectedIndex = (int)overlay.Anchor;
            offsetXSlider.SetValue(overlay.OffsetX);
            offsetYSlider.SetValue(overlay.OffsetY);
            scaleSlider.SetValue(overlay.Scale);
            opacitySlider.SetValue(overlay.Opacity);
            clickThroughBox.Checked = overlay.ClickThrough;
            editButton.Text = overlays.IsEditing ? "편집 끝내기" : "끌어서 위치와 크기 편집";

            foreach ((string id, CheckBox box) in metricBoxes)
                box.Checked = overlay.Metrics.Contains(id);
        }

        // 펼쳐 둔 목록이 닫히지 않도록 내용이 바뀌었을 때만 다시 채운다
        private static void SetItems(ComboBox box, List<object> items)
        {
            if (box.Items.Cast<object>().SequenceEqual(items))
                return;

            box.Items.Clear();
            box.Items.AddRange(items.ToArray());
        }

        // 모니터 선택 목록의 한 줄. DeviceName이 null이면 기본 모니터
        private sealed record MonitorItem(string? DeviceName, string Text)
        {
            public override string ToString() => Text;

            public static List<object> List(string? selected)
            {
                var items = new List<object> { new MonitorItem(null, "기본 모니터") };

                items.AddRange(Screen.AllScreens.Select(s => new MonitorItem(
                    s.DeviceName,
                    $"{GetName(s.DeviceName)} ({s.Bounds.Width}×{s.Bounds.Height})")));

                if (selected != null &&
                    !items.Cast<MonitorItem>().Any(i => i.DeviceName == selected))
                    items.Add(new MonitorItem(
                        selected, $"{GetName(selected)} (연결 안 됨)"));

                return items;
            }

            private static string GetName(string deviceName) =>
                deviceName.Replace(@"\\.\DISPLAY", "모니터 ");
        }

        private void ShowAutoStart()
        {
            AutoStartState state;

            try
            {
                state = autoStart.GetState();
            }
            catch (Exception ex) when (AutoStart.IsRegistryError(ex))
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
            catch (Exception ex) when (AutoStart.IsRegistryError(ex))
            {
                Log.Error("자동 실행을 바꾸지 못했습니다.", ex);
                MessageBox.Show(
                    this, "자동 실행 설정을 바꾸지 못했습니다.\n" + ex.Message,
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            ShowAutoStart();
        }

        private static void OpenLink(string address)
        {
            using Process? process = Process.Start(
                new ProcessStartInfo(address) { UseShellExecute = true });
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
            ChangeOverlay(o => o with { Devices = change(o.Devices) });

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
            DeviceSelection selection = Overlay.Devices;
            IReadOnlyList<WirelessDevice> present = store.Current.Devices ?? [];
            IReadOnlyList<KnownDevice> known = settings.Current.KnownDevices;

            updating = true;
            RenderOverlay();

            checkUpdatesBox.Checked = settings.Current.CheckUpdates;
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
                string name = known.FirstOrDefault(k => k.Id == id)?.DisplayName ??
                    device?.Name ?? id;

                // 이름이 같은 기기가 있으면 ID의 끝자리로 구분한다
                if (known.Count(k => k.DisplayName == name) > 1)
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

            var rename = new LinkLabel
            {
                Text = "이름 변경",
                Font = Theme.Small,
                AutoSize = true,
                Anchor = AnchorStyles.Right,
                Margin = new Padding(3, 0, 3, 0),
                LinkColor = Theme.Accent
            };
            rename.LinkClicked += (s, e) => RenameDevice(id);

            deviceBoxes.Add((id, box));
            deviceList.Controls.Add(box);
            deviceList.Controls.Add(rename);
        }

        private void RenameDevice(string id)
        {
            if (settings.Current.KnownDevices.FirstOrDefault(k => k.Id == id)
                is not { } device)
                return;

            using var dialog = new RenameDialog(device);

            if (dialog.ShowDialog(this) == DialogResult.OK)
                settings.Update(s => s.WithDeviceAlias(id, dialog.NewName));
        }

        private static ComboBox CreateComboBox(string name) => new()
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = name,
            Dock = DockStyle.Fill,
            Margin = new Padding(3, 3, 3, 3)
        };

        private static Button CreateButton(string text) => new()
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(8, 2, 8, 2),
            Margin = new Padding(3, 3, 3, 3),
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Card,
            Cursor = Cursors.Hand
        };

        private static Label CreateCaption(string text) => new()
        {
            Text = text,
            AutoSize = false,
            Size = new Size(100, 28),
            Margin = Padding.Empty,
            TextAlign = ContentAlignment.MiddleLeft
        };

        // 목록 상자는 남는 너비를 채우고 나머지는 자기 크기만 쓴다
        private static TableLayoutPanel CreateRow(params Control[] controls)
        {
            var row = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = controls.Length,
                RowCount = 1,
                BackColor = Theme.Card,
                Margin = new Padding(3, 0, 3, 0),
                Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top
            };

            foreach (Control control in controls)
            {
                row.ColumnStyles.Add(control is ComboBox
                    ? new ColumnStyle(SizeType.Percent, 100)
                    : new ColumnStyle(SizeType.AutoSize));
                row.Controls.Add(control);
            }

            return row;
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

        private static Label CreateText() => new()
        {
            AutoSize = true,
            BackColor = Theme.Card,
            Margin = new Padding(3, 2, 3, 4)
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
