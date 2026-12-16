using System.ComponentModel;
using System.Runtime.InteropServices;
using PCInfo.Core.Overlay;

namespace PCInfo.App
{
    // 오버레이 창에 보일 모습
    internal sealed record OverlayFrame(
        IReadOnlyList<OverlayRow> Rows,
        double Scale,
        double Opacity,
        Point Location,
        bool ClickThrough,
        bool Editing);

    // 다른 창 위에 떠 있는 반투명 창 하나.
    // 포커스를 가져가지 않고, 평소에는 마우스 입력도 아래 창으로 통과시킨다.
    // 설정은 알지 못하며, 사용자의 조작은 이벤트로 알린다.
    internal sealed class OverlayWindow : NativeWindow, IDisposable
    {
        private OverlayFrame? shown;

        // 사용자가 끌고 있는 동안에는 위치를 바꾸지 않는다
        private bool moving;

        // 크기를 바꾸기 시작했을 때의 마우스 위치와 배율
        private (int X, double Scale)? resizeStart;

        // 끌어다 놓은 새 위치
        public event Action<Rectangle>? Moved;

        // 손잡이로 바꾼 배율 (모니터 배율 포함)
        public event Action<double>? Resized;

        // 오른쪽 클릭한 위치와 그곳의 줄
        public event Action<Point, OverlayRow?>? MenuRequested;

        public OverlayWindow()
        {
            CreateHandle(new CreateParams
            {
                Caption = "PCInfo 오버레이",
                Style = unchecked((int)0x80000000), // WS_POPUP
                ExStyle = ExTopMost | ExToolWindow | ExLayered | ExNoActivate | ExTransparent
            });
        }

        public void Update(OverlayFrame frame)
        {
            if (moving && shown != null)
                frame = frame with { Location = GetBounds().Location };

            if (shown == null || shown.ClickThrough != frame.ClickThrough)
                SetClickThrough(frame.ClickThrough);

            bool sameImage = shown != null &&
                shown.Scale == frame.Scale &&
                shown.Editing == frame.Editing &&
                shown.Rows.SequenceEqual(frame.Rows);

            if (!sameImage || shown!.Opacity != frame.Opacity)
            {
                using Bitmap image = OverlayRenderer.Draw(
                    frame.Rows, frame.Scale, frame.Editing);
                Present(image, frame.Location, frame.Opacity);
            }
            // 모니터 배치가 바뀌면 Windows가 창을 옮기기도 하므로 실제 위치와 비교한다
            else if (GetBounds().Location != frame.Location)
            {
                SetWindowPos(Handle, 0, frame.Location.X, frame.Location.Y, 0, 0,
                    0x1 | 0x4 | 0x10); // NOSIZE | NOZORDER | NOACTIVATE
            }

            if (shown == null)
                ShowWindow(Handle, 4); // SW_SHOWNOACTIVATE

            shown = frame;
        }

        // 메뉴가 바깥을 클릭했을 때 닫히려면 앞에 있는 창이 필요하다.
        // 사용자가 이 창을 직접 클릭했을 때만 부른다.
        public void BringToFront() => SetForegroundWindow(Handle);

        public void Dispose() => DestroyHandle();

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case 0x21: // WM_MOUSEACTIVATE
                    m.Result = 3; // MA_NOACTIVATE
                    return;

                case 0x2E0: // WM_DPICHANGED: 크기는 직접 정한다
                    m.Result = 0;
                    return;

                case 0x84 when shown is { Editing: true }: // WM_NCHITTEST
                    // 제목 표시줄인 것처럼 답하면 Windows가 끌기를 처리해 준다
                    m.Result = IsGrip(GetPoint(m.LParam)) ? HitClient : HitCaption;
                    return;

                case 0x20 when shown is { Editing: true }: // WM_SETCURSOR
                    Cursor.Current = (m.LParam & 0xFFFF) == HitCaption
                        ? Cursors.SizeAll : Cursors.SizeNWSE;
                    m.Result = 1;
                    return;

                case 0x231: // WM_ENTERSIZEMOVE
                    moving = true;
                    break;

                case 0x232: // WM_EXITSIZEMOVE
                    moving = false;
                    Moved?.Invoke(GetBounds());
                    break;

                case 0x201 when shown is { Editing: true } frame: // WM_LBUTTONDOWN
                    resizeStart = (ClientToScreen(m.LParam).X, frame.Scale);
                    SetCapture(Handle);
                    return;

                case 0x200 when resizeStart is { } start && shown != null: // WM_MOUSEMOVE
                    double startWidth = OverlayRenderer.Measure(
                        shown.Rows, start.Scale).Width;
                    Resized?.Invoke(start.Scale * Math.Max(
                        0.1, 1 + (ClientToScreen(m.LParam).X - start.X) / startWidth));
                    return;

                case 0x202 when resizeStart != null: // WM_LBUTTONUP
                    ReleaseCapture();
                    return;

                case 0x215: // WM_CAPTURECHANGED
                    resizeStart = null;
                    break;

                // 기본 처리는 시스템 메뉴를 띄우려고 버튼을 뗄 때까지 기다린다
                case 0xA4: // WM_NCRBUTTONDOWN
                    return;

                case 0xA5: // WM_NCRBUTTONUP
                case 0x205: // WM_RBUTTONUP
                    Point cursor = m.Msg == 0xA5
                        ? GetPoint(m.LParam) : ClientToScreen(m.LParam);
                    MenuRequested?.Invoke(cursor, shown == null ? null
                        : OverlayRenderer.RowAt(
                            shown.Rows, shown.Scale, cursor.Y - GetBounds().Y));
                    return;
            }

            base.WndProc(ref m);
        }

        private bool IsGrip(Point screen)
        {
            Rectangle bounds = GetBounds();
            double grip = OverlayRenderer.GripSize * shown!.Scale;

            return screen.X >= bounds.Right - grip && screen.Y >= bounds.Bottom - grip;
        }

        // 보조 모니터의 좌표는 음수일 수 있으므로 부호를 유지한다
        private static Point GetPoint(nint lParam) =>
            new((short)(lParam & 0xFFFF), (short)((lParam >> 16) & 0xFFFF));

        // 테두리가 없으므로 창 안의 좌표에 창의 위치를 더하면 된다
        private Point ClientToScreen(nint lParam)
        {
            Point point = GetPoint(lParam);
            point.Offset(GetBounds().Location);
            return point;
        }

        private Rectangle GetBounds()
        {
            GetWindowRect(Handle, out Rect r);
            return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        }

        private void SetClickThrough(bool value)
        {
            int style = GetWindowLongW(Handle, ExStyleIndex);
            SetWindowLongW(Handle, ExStyleIndex,
                value ? style | ExTransparent : style & ~ExTransparent);
        }

        // 픽셀마다 투명도가 있는 그림으로 창의 내용을 바꾼다
        private void Present(Bitmap image, Point location, double opacity)
        {
            nint screen = GetDC(0);
            nint memory = CreateCompatibleDC(screen);
            nint bitmap = image.GetHbitmap(Color.FromArgb(0));
            nint previous = SelectObject(memory, bitmap);

            try
            {
                Size size = image.Size;
                Point source = default;
                var blend = new Blend
                {
                    SourceAlpha = (byte)Math.Round(opacity * 255),
                    Format = 1 // AC_SRC_ALPHA
                };

                if (!UpdateLayeredWindow(
                    Handle, screen, ref location, ref size,
                    memory, ref source, 0, ref blend, 2)) // ULW_ALPHA
                    throw new Win32Exception();
            }
            finally
            {
                SelectObject(memory, previous);
                DeleteObject(bitmap);
                DeleteDC(memory);
                _ = ReleaseDC(0, screen);
            }
        }

        private const int ExTopMost = 0x8;
        private const int ExTransparent = 0x20;
        private const int ExToolWindow = 0x80;
        private const int ExLayered = 0x80000;
        private const int ExNoActivate = 0x8000000;
        private const int ExStyleIndex = -20;

        private const int HitClient = 1;
        private const int HitCaption = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left, Top, Right, Bottom;
        }

        // BLENDFUNCTION
        [StructLayout(LayoutKind.Sequential)]
        private struct Blend
        {
            public byte Operation, Flags, SourceAlpha, Format;
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UpdateLayeredWindow(
            nint window, nint screen, ref Point location, ref Size size,
            nint source, ref Point sourceLocation, int colorKey,
            ref Blend blend, int flags);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(
            nint window, nint after, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(nint window, int command);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(nint window);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(nint window, out Rect rect);

        [DllImport("user32.dll")]
        private static extern int GetWindowLongW(nint window, int index);

        [DllImport("user32.dll")]
        private static extern int SetWindowLongW(nint window, int index, int value);

        [DllImport("user32.dll")]
        private static extern nint SetCapture(nint window);

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern nint GetDC(nint window);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(nint window, nint dc);

        [DllImport("gdi32.dll")]
        private static extern nint CreateCompatibleDC(nint dc);

        [DllImport("gdi32.dll")]
        private static extern nint SelectObject(nint dc, nint item);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(nint item);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(nint dc);
    }
}
