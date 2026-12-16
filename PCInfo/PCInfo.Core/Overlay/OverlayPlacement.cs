using System.Drawing;
using PCInfo.Core.Settings;

namespace PCInfo.Core.Overlay
{
    // 오버레이의 위치 계산. 해상도나 크기가 바뀌어도 같은 모서리에 붙고
    // 화면 밖으로 나가지 않도록, 모서리에서 떨어진 비율로 저장한다.
    public static class OverlayPlacement
    {
        // area: 모니터에서 작업 표시줄을 뺀 영역
        public static Point Locate(Rectangle area, Size size, OverlaySettings settings)
        {
            int x = (int)Math.Round(settings.OffsetX * area.Width);
            int y = (int)Math.Round(settings.OffsetY * area.Height);

            bool right = settings.Anchor is
                OverlayAnchor.TopRight or OverlayAnchor.BottomRight;
            bool bottom = settings.Anchor is
                OverlayAnchor.BottomLeft or OverlayAnchor.BottomRight;

            return Clamp(area, size, new Point(
                right ? area.Right - size.Width - x : area.Left + x,
                bottom ? area.Bottom - size.Height - y : area.Top + y));
        }

        // 사용자가 끌어다 놓은 위치를 가장 가까운 모서리 기준으로 바꾼다
        public static OverlaySettings MoveTo(
            OverlaySettings settings, Rectangle area, Size size, Point location)
        {
            location = Clamp(area, size, location);

            int left = location.X - area.Left;
            int right = area.Right - size.Width - location.X;
            int top = location.Y - area.Top;
            int bottom = area.Bottom - size.Height - location.Y;

            return settings with
            {
                Anchor = (right < left, bottom < top) switch
                {
                    (false, false) => OverlayAnchor.TopLeft,
                    (true, false) => OverlayAnchor.TopRight,
                    (false, true) => OverlayAnchor.BottomLeft,
                    _ => OverlayAnchor.BottomRight
                },
                OffsetX = Ratio(Math.Min(left, right), area.Width),
                OffsetY = Ratio(Math.Min(top, bottom), area.Height)
            };
        }

        // 영역보다 크면 왼쪽 위를 맞춘다
        private static Point Clamp(Rectangle area, Size size, Point location) => new(
            Math.Max(area.Left, Math.Min(location.X, area.Right - size.Width)),
            Math.Max(area.Top, Math.Min(location.Y, area.Bottom - size.Height)));

        private static double Ratio(int distance, int length) =>
            length > 0 ? Math.Clamp((double)distance / length, 0, 1) : 0;
    }
}
