using System.Drawing.Drawing2D;
using PCInfo.Core;

namespace PCInfo.App
{
    // 화면 전체에서 쓰는 색상과 글꼴
    internal static class Theme
    {
        public static readonly Color Background = Color.FromArgb(243, 244, 246);
        public static readonly Color Card = Color.White;
        public static readonly Color Border = Color.FromArgb(224, 227, 232);
        public static readonly Color Text = Color.FromArgb(28, 32, 38);
        public static readonly Color SubText = Color.FromArgb(98, 106, 118);
        public static readonly Color Muted = Color.FromArgb(130, 137, 148);
        public static readonly Color Track = Color.FromArgb(226, 229, 234);

        public static readonly Color Accent = Color.FromArgb(37, 99, 235);
        public static readonly Color AccentSoft = Color.FromArgb(235, 242, 255);
        public static readonly Color Good = Color.FromArgb(22, 145, 82);
        public static readonly Color Danger = Color.FromArgb(210, 45, 45);
        public static readonly Color Wired = Color.FromArgb(180, 83, 9);
        public static readonly Color Bluetooth = Color.FromArgb(79, 70, 200);

        public static readonly Font Title = new("맑은 고딕", 18, FontStyle.Bold);
        public static readonly Font Number = new("맑은 고딕", 20, FontStyle.Bold);
        public static readonly Font Heading = new("맑은 고딕", 11, FontStyle.Bold);
        public static readonly Font Body = new("맑은 고딕", 10);
        public static readonly Font Small = new("맑은 고딕", 9);

        public static GraphicsPath RoundedRectangle(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));

            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();

            return path;
        }

        public static void FillRounded(
            Graphics g, Color color, RectangleF r, float radius)
        {
            if (r.Width <= 0 || r.Height <= 0)
                return;

            using var path = RoundedRectangle(r, radius);
            using var brush = new SolidBrush(color);
            g.FillPath(brush, path);
        }

        // 막대 그래프. 값이 0보다 크면 최소한 점으로라도 보이게 한다
        public static void DrawMeter(
            Graphics g, RectangleF r, double percent, Color color, Color? track = null)
        {
            FillRounded(g, track ?? Track, r, r.Height / 2);

            if (percent > 0)
            {
                r.Width = Math.Max(
                    r.Height, (float)(r.Width * Math.Min(percent, 100) / 100));
                FillRounded(g, color, r, r.Height / 2);
            }
        }
    }

    // 둥근 테두리가 있는 흰색 카드. 추가한 컨트롤을 세로로 쌓는다.
    internal sealed class Card : TableLayoutPanel
    {
        public Card()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Dock = DockStyle.Fill;
            BackColor = Theme.Background;
            Padding = new Padding(18, 14, 18, 16);
            Margin = new Padding(6);
            ColumnCount = 1;
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            using var path = Theme.RoundedRectangle(
                new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f),
                LogicalToDeviceUnits(10));
            using var brush = new SolidBrush(Theme.Card);
            using var pen = new Pen(Theme.Border);

            e.Graphics.FillPath(brush, path);
            e.Graphics.DrawPath(pen, path);
        }
    }

    // 사용률 막대
    internal sealed class MeterBar : Control
    {
        private double percent;

        public MeterBar()
        {
            SetStyle(
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);

            BackColor = Theme.Card;
            Height = 8;
            Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
        }

        public void SetPercent(double value)
        {
            if (percent == value)
                return;

            percent = value;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            Theme.DrawMeter(
                e.Graphics,
                new RectangleF(0, 0, Width - 1, Height - 1),
                percent,
                percent >= 90 ? Theme.Danger : Theme.Accent);
        }
    }

    // 무선 기기 한 대를 표시하는 행. 연결된 기기는 색과 굵은 글씨로 강조한다.
    internal sealed class DeviceRow : Control
    {
        private readonly WirelessDevice device;

        public DeviceRow(WirelessDevice device)
        {
            this.device = device;

            SetStyle(
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);

            BackColor = Theme.Card;
            Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            Margin = new Padding(3, 4, 3, 4);
            Height = LogicalToDeviceUnits(62);

            // 직접 그리는 컨트롤이므로 화면 읽기 프로그램용 설명을 제공
            AccessibleRole = AccessibleRole.StaticText;
            AccessibleName =
                $"{device.Name}, {ConnectionText}, {StatusText}, 배터리 {LevelText}";
        }

        private string ConnectionText => GetConnectionText(device.Connection);

        public static string GetConnectionText(ConnectionType connection) => connection switch
        {
            ConnectionType.Wired => "유선",
            ConnectionType.Dongle => "무선 · 2.4GHz",
            _ => "무선 · 블루투스"
        };

        private string StatusText
        {
            get
            {
                if (device.IsSleeping)
                    return "절전 중";

                if (device.IsCharging)
                    return "충전 중";

                if (device.IsConnected)
                    return "연결됨";

                // 동글은 절전과 전원 꺼짐을 구분할 수 없다
                string status = device.Connection == ConnectionType.Dongle
                    ? "절전 또는 꺼짐"
                    : "연결 안 됨";

                return device.Level == null
                    ? status
                    : status + " (마지막 배터리 값)";
            }
        }

        private string LevelText =>
            device.Level is int level ? $"{level}%"
            : device.Connection == ConnectionType.Wired ? "USB 전원"
            : "정보 없음";

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int U(int value) => LogicalToDeviceUnits(value);

            bool on = device.IsConnected;
            var bounds = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);

            using (var path = Theme.RoundedRectangle(bounds, U(8)))
            using (var brush = new SolidBrush(on ? Theme.AccentSoft : Theme.Card))
            using (var pen = new Pen(on ? Theme.Accent : Theme.Border))
            {
                g.FillPath(brush, path);
                g.DrawPath(pen, path);
            }

            // 연결 상태 점
            using (var brush = new SolidBrush(on ? Theme.Good : Theme.Track))
                g.FillEllipse(brush, U(16), (Height - U(10)) / 2f, U(10), U(10));

            int left = U(40);
            int meterWidth = U(130);
            int meterLeft = Width - U(18) - meterWidth;
            int textWidth = Math.Max(0, meterLeft - left - U(12));

            const TextFormatFlags flags =
                TextFormatFlags.NoPadding |
                TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis;

            // 기기 이름
            TextRenderer.DrawText(
                g, device.Name, on ? Theme.Heading : Theme.Body,
                new Rectangle(left, U(7), textWidth, U(24)),
                on ? Theme.Text : Theme.Muted, flags);

            // 유선/무선 표시
            Color badgeColor = !on ? Theme.Muted : device.Connection switch
            {
                ConnectionType.Wired => Theme.Wired,
                ConnectionType.Dongle => Theme.Accent,
                _ => Theme.Bluetooth
            };

            Size badgeText = TextRenderer.MeasureText(
                g, ConnectionText, Theme.Small,
                new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            var badge = new Rectangle(
                left, U(33), badgeText.Width + U(14), U(20));

            if (on)
            {
                Theme.FillRounded(g, badgeColor, badge, U(10));
            }
            else
            {
                using var path = Theme.RoundedRectangle(badge, U(10));
                using var pen = new Pen(Theme.Border);
                g.DrawPath(pen, path);
            }

            TextRenderer.DrawText(
                g, ConnectionText, Theme.Small, badge,
                on ? Color.White : badgeColor,
                flags | TextFormatFlags.HorizontalCenter);

            // 연결 상태
            int statusLeft = badge.Right + U(8);
            TextRenderer.DrawText(
                g, StatusText, Theme.Small,
                new Rectangle(
                    statusLeft, badge.Y,
                    Math.Max(0, meterLeft - U(12) - statusLeft), badge.Height),
                on ? Theme.SubText : Theme.Muted, flags);

            // 배터리 잔량
            bool low = on && !device.IsCharging && device.Level <= 20;
            TextRenderer.DrawText(
                g, LevelText, on ? Theme.Heading : Theme.Body,
                new Rectangle(meterLeft, U(7), meterWidth, U(24)),
                low ? Theme.Danger : on ? Theme.Text : Theme.Muted,
                flags | TextFormatFlags.Right);

            if (device.Level is int level)
            {
                Theme.DrawMeter(
                    g, new RectangleF(meterLeft, U(39), meterWidth, U(8)), level,
                    low ? Theme.Danger : on ? Theme.Good : Theme.Muted);
            }
        }
    }
}
