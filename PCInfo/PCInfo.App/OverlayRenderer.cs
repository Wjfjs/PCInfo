using System.Drawing.Drawing2D;
using System.Drawing.Text;
using PCInfo.Core.Metrics;
using PCInfo.Core.Overlay;

namespace PCInfo.App
{
    // 오버레이의 내용을 투명도가 있는 그림으로 그린다.
    // 크기는 모두 100% 배율 기준이며 scale을 곱해 쓴다.
    internal static class OverlayRenderer
    {
        private const float Width = 230;
        private const float Padding = 12;
        private const float TextHeight = 21;
        private const float BarSpace = 8;

        // 편집 모드에서 크기를 바꾸는 오른쪽 아래 손잡이
        public const float GripSize = 20;

        private static readonly Color Panel = Color.FromArgb(22, 26, 33);
        private static readonly Color Label = Color.FromArgb(176, 184, 196);
        private static readonly Color Value = Color.White;
        private static readonly Color Muted = Color.FromArgb(118, 126, 138);
        private static readonly Color Track = Color.FromArgb(58, 64, 74);
        private static readonly Color Bar = Color.FromArgb(86, 148, 255);
        private static readonly Color Battery = Color.FromArgb(62, 196, 124);
        private static readonly Color Warning = Color.FromArgb(255, 184, 77);
        private static readonly Color Critical = Color.FromArgb(255, 99, 99);

        public static Size Measure(IReadOnlyList<OverlayRow> rows, double scale) => new(
            (int)Math.Ceiling(Width * scale),
            (int)Math.Ceiling((Padding * 2 + rows.Sum(RowHeight)) * scale));

        // 창 안의 좌표에 있는 줄
        public static OverlayRow? RowAt(
            IReadOnlyList<OverlayRow> rows, double scale, int y)
        {
            double top = Padding;

            foreach (OverlayRow row in rows)
            {
                double bottom = top + RowHeight(row);

                if (y >= top * scale && y < bottom * scale)
                    return row;

                top = bottom;
            }

            return null;
        }

        public static Bitmap Draw(
            IReadOnlyList<OverlayRow> rows, double scale, bool editing)
        {
            Size size = Measure(rows, scale);
            var bitmap = new Bitmap(
                size.Width, size.Height,
                System.Drawing.Imaging.PixelFormat.Format32bppPArgb);

            using Graphics g = Graphics.FromImage(bitmap);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // ClearType은 투명한 배경에서 글자 테두리에 색이 번진다
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform((float)scale, (float)scale);

            float height = size.Height / (float)scale;
            float width = size.Width / (float)scale;

            Theme.FillRounded(g, Panel, new RectangleF(0, 0, width, height), 10);

            using var labelFont = new Font("맑은 고딕", 12, GraphicsUnit.Pixel);
            using var valueFont = new Font(
                "맑은 고딕", 13, FontStyle.Bold, GraphicsUnit.Pixel);
            using var format = new StringFormat(StringFormat.GenericTypographic)
            {
                LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter,
                FormatFlags = StringFormatFlags.NoWrap
            };

            float y = Padding;

            foreach (OverlayRow row in rows)
            {
                DrawRow(g, row, y, width, labelFont, valueFont, format);
                y += RowHeight(row);
            }

            if (editing)
                DrawEditFrame(g, width, height);

            return bitmap;
        }

        private static float RowHeight(OverlayRow row) =>
            TextHeight + (row.Percent != null ? BarSpace : 0);

        private static void DrawRow(
            Graphics g, OverlayRow row, float y, float width,
            Font labelFont, Font valueFont, StringFormat format)
        {
            Color color = row.IsMuted ? Muted : row.Severity switch
            {
                Severity.Critical => Critical,
                Severity.Warning => Warning,
                _ => Value
            };

            float valueWidth = g.MeasureString(
                row.Value, valueFont, int.MaxValue, format).Width + 1;
            float right = width - Padding;

            using (var brush = new SolidBrush(row.IsMuted ? Muted : Label))
                g.DrawString(row.Label, labelFont, brush, new RectangleF(
                    Padding, y,
                    Math.Max(0, right - valueWidth - 8 - Padding), TextHeight), format);

            using (var brush = new SolidBrush(color))
                g.DrawString(row.Value, valueFont, brush, new RectangleF(
                    right - valueWidth, y, valueWidth + 2, TextHeight), format);

            if (row.Percent is not { } percent)
                return;

            Color barColor = row.IsMuted ? Muted
                : row.Severity != Severity.Normal ? color
                : row.DeviceId != null ? Battery
                : Bar;

            var bar = new RectangleF(Padding, y + TextHeight, right - Padding, 3);
            Theme.DrawMeter(g, bar, percent, barColor, Track);
        }

        private static void DrawEditFrame(Graphics g, float width, float height)
        {
            using var pen = new Pen(Bar, 2) { DashStyle = DashStyle.Dash };
            using GraphicsPath path = Theme.RoundedRectangle(
                new RectangleF(1, 1, width - 2, height - 2), 9);
            g.DrawPath(pen, path);

            using var grip = new Pen(Color.White, 2);

            for (int i = 1; i <= 2; i++)
                g.DrawLine(grip,
                    width - 5 - i * 4, height - 5, width - 5, height - 5 - i * 4);
        }
    }
}
