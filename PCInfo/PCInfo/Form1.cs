using System.Diagnostics;
using System.Management;

namespace PCInfo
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

        // 성능 측정 객체
        private PerformanceCounter? cpuCounter;
        private PerformanceCounter? availableMemoryCounter;

        // 자동 갱신 타이머
        private readonly System.Windows.Forms.Timer updateTimer;
        private readonly System.Windows.Forms.Timer batteryTimer;

        // 배터리 조회가 겹치지 않도록 하는 플래그
        private bool isUpdatingBattery;

        // 화면에 표시 중인 기기 목록 (바뀌었을 때만 다시 그린다)
        private List<WirelessDevice>? shownDevices;

        // 전체 RAM 용량
        private ulong totalRamBytes;

        private sealed record DiskInfo(string Drive, ulong Size, ulong Free);

        private sealed record SystemInfo(
            string Cpu, ulong RamBytes, string[] Gpus,
            string OsName, string OsVersion, List<DiskInfo> Disks);

        public Form1()
        {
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
            refreshButton.Click += async (s, e) => await RefreshAllAsync();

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

            // 성능 카운터 초기화
            InitializePerformanceCounters();

            // 1초마다 사용률 갱신
            updateTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            updateTimer.Tick += (s, e) => UpdateUsage();

            // 1초마다 무선 기기 상태 갱신
            batteryTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            batteryTimer.Tick += async (s, e) => await UpdateBatteryAsync();

            // 프로그램 실행 시 정보 조회
            Load += async (s, e) =>
            {
                updateTimer.Start();
                batteryTimer.Start();
                await RefreshAllAsync();
            };

            // 프로그램 종료 시 리소스 정리
            FormClosed += (s, e) =>
            {
                updateTimer.Dispose();
                batteryTimer.Dispose();

                cpuCounter?.Dispose();
                availableMemoryCounter?.Dispose();
            };
        }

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

        // 전체 정보 새로고침
        private async Task RefreshAllAsync()
        {
            refreshButton.Enabled = false;

            try
            {
                await Task.WhenAll(LoadPCInfoAsync(), UpdateBatteryAsync());
            }
            finally
            {
                refreshButton.Enabled = true;
            }
        }

        // 성능 카운터 초기화
        private void InitializePerformanceCounters()
        {
            try
            {
                // 전체 CPU 사용률
                cpuCounter = new PerformanceCounter(
                    "Processor",
                    "% Processor Time",
                    "_Total"
                );

                // 사용 가능한 메모리
                availableMemoryCounter = new PerformanceCounter(
                    "Memory",
                    "Available MBytes"
                );

                // 첫 번째 측정값은 기준값이므로 버림
                cpuCounter.NextValue();
            }
            catch (Exception ex)
            {
                cpuUsageLabel.Text = "측정 오류";
                ramUsageLabel.Text = "측정 오류";

                MessageBox.Show(
                    $"오류 종류: {ex.GetType().Name}\n" +
                    $"오류 내용: {ex.Message}\n\n" +
                    $"상세 정보:\n{ex}"
                );
            }
        }

        // CPU 및 RAM 사용률 갱신
        private void UpdateUsage()
        {
            try
            {
                // CPU 사용률
                if (cpuCounter != null)
                {
                    float cpuUsage =
                        Math.Clamp(cpuCounter.NextValue(), 0, 100);

                    cpuUsageLabel.Text = $"{cpuUsage:F1}%";
                    cpuBar.SetPercent(cpuUsage);
                }

                // RAM 사용률
                if (availableMemoryCounter != null &&
                    totalRamBytes > 0)
                {
                    double totalMB = totalRamBytes / 1024.0 / 1024.0;

                    double usedMB =
                        totalMB - availableMemoryCounter.NextValue();

                    double ramUsage =
                        Math.Clamp(usedMB / totalMB * 100, 0, 100);

                    ramUsageLabel.Text = $"{ramUsage:F1}%";
                    ramDetailLabel.Text =
                        $"{usedMB / 1024:N1} GB 사용 중 / 전체 {totalMB / 1024:N1} GB";
                    ramBar.SetPercent(ramUsage);
                }
            }
            catch (Exception ex)
            {
                cpuUsageLabel.Text = "측정 오류";
                cpuNameLabel.Text = ex.Message;
            }
        }

        // 무선 기기 배터리 갱신
        private async Task UpdateBatteryAsync()
        {
            if (isUpdatingBattery)
                return;

            isUpdatingBattery = true;

            try
            {
                // 화면이 멈추지 않도록 백그라운드에서 조회
                var devices = await Task.Run(WirelessDeviceMonitor.Read);

                if (IsDisposed ||
                    (shownDevices != null && devices.SequenceEqual(shownDevices)))
                    return;

                shownDevices = devices;

                deviceCountLabel.Text = devices.Count == 0
                    ? "표시할 무선 기기가 없습니다."
                    : $"{devices.Count(d => d.IsConnected)}대 연결됨 / 전체 {devices.Count}대";

                ReplaceItems(deviceList, devices.Select(d => new DeviceRow(d)));
            }
            catch (Exception ex)
            {
                if (IsDisposed)
                    return;

                shownDevices = null;
                ReplaceItems(deviceList, []);
                deviceCountLabel.Text = "배터리 조회 오류: " + ex.Message;
            }
            finally
            {
                isUpdatingBattery = false;
            }
        }

        // PC 정보 조회
        private async Task LoadPCInfoAsync()
        {
            try
            {
                SystemInfo info = await Task.Run(ReadSystemInfo);

                if (IsDisposed)
                    return;

                totalRamBytes = info.RamBytes;
                cpuNameLabel.Text = info.Cpu;

                if (totalRamBytes == 0)
                    ramUsageLabel.Text = "정보 없음";

                var system = new List<Control>();

                AddInfo(system, "GPU", info.Gpus.Length > 0
                    ? info.Gpus
                    : ["정보 없음"]);
                AddInfo(system, "운영체제",
                    [info.OsName, "버전 " + info.OsVersion]);

                ReplaceItems(systemList, system);
                ReplaceItems(diskList, info.Disks.SelectMany(CreateDiskItems));

                // 다음 타이머를 기다리지 않고 바로 사용률 표시
                UpdateUsage();
            }
            catch (Exception ex)
            {
                if (IsDisposed)
                    return;

                ReplaceItems(systemList,
                    [CreateItemLabel("정보 조회 오류: " + ex.Message, Theme.Body, 24)]);
                ReplaceItems(diskList, []);
            }
        }

        private void AddInfo(List<Control> items, string caption, string[] values)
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
                $"{disk.Drive}  {FormatBytes(disk.Free)} 남음 / 전체 {FormatBytes(disk.Size)}",
                Theme.Body, 24);

            var bar = new MeterBar
            {
                Height = LogicalToDeviceUnits(8),
                Margin = new Padding(3, 0, 3, LogicalToDeviceUnits(10))
            };
            bar.SetPercent(used);

            yield return bar;
        }

        private static SystemInfo ReadSystemInfo()
        {
            ulong.TryParse(
                GetWmiValue("Win32_ComputerSystem", "TotalPhysicalMemory"),
                out ulong ramBytes);

            var disks = new List<DiskInfo>();

            using var searcher = new ManagementObjectSearcher(
                "SELECT DeviceID, Size, FreeSpace " +
                "FROM Win32_LogicalDisk WHERE DriveType=3");
            using var results = searcher.Get();

            foreach (ManagementObject disk in results)
            {
                using (disk)
                {
                    disks.Add(new DiskInfo(
                        Convert.ToString(disk["DeviceID"]) ?? "",
                        Convert.ToUInt64(disk["Size"]),
                        Convert.ToUInt64(disk["FreeSpace"])));
                }
            }

            return new SystemInfo(
                GetWmiValue("Win32_Processor", "Name"),
                ramBytes,
                GetWmiValues("Win32_VideoController", "Name"),
                GetWmiValue("Win32_OperatingSystem", "Caption"),
                GetWmiValue("Win32_OperatingSystem", "Version"),
                disks);
        }

        // WMI 단일 값 조회
        private static string GetWmiValue(
            string className, string propertyName) =>
            GetWmiValues(className, propertyName)
                .FirstOrDefault("정보 없음");

        // WMI 여러 값 조회
        private static string[] GetWmiValues(
            string className, string propertyName)
        {
            var values = new List<string>();

            using var searcher =
                new ManagementObjectSearcher(
                    $"SELECT {propertyName} FROM {className}");

            using var results = searcher.Get();

            foreach (ManagementObject item in results)
            {
                using (item)
                {
                    string value = Convert.ToString(
                        item[propertyName]) ?? "";

                    if (!string.IsNullOrWhiteSpace(value))
                        values.Add(value.Trim());
                }
            }

            return values.ToArray();
        }

        // 바이트를 읽기 쉬운 단위로 변환
        private static string FormatBytes(ulong bytes)
        {
            string[] units = { "B", "KB", "MB", "GB", "TB" };

            double size = bytes;
            int index = 0;

            while (size >= 1024 && index < units.Length - 1)
            {
                size /= 1024;
                index++;
            }

            return $"{size:N1} {units[index]}";
        }
    }
}
