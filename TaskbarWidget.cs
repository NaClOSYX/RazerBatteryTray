using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

public struct WidgetState
{
    public int Percent;     // -1 = unknown
    public bool Charging;
    public bool Stale;
}

public static class WidgetRenderer
{
    public static readonly Color Amber = Color.FromArgb(210, 153, 34); // #D29922
    public static readonly Color Green = Color.FromArgb(63, 185, 80);  // #3FB950
    public static readonly Color Red = Color.FromArgb(248, 81, 73);    // #F85149

    const float DesignHeight = 32f;  // logical px @96dpi
    const float IconHeight = 20f;
    const float PadLeft = 3f;
    const float PadRight = 3f;
    const float Gap = 10f;           // icon -> text ink
    const float BoltGap = 3f;
    const float BoltW = 7f;
    const float BoltH = 11f;

    public static Color LevelColor(int percent)
    {
        if (percent < 0) return Amber;
        if (percent < 20) return Red;
        if (percent < 50) return Amber;
        return Green;
    }

    public static Bitmap Render(WidgetState st, float dpi)
    {
        string text = st.Percent < 0 ? "--%" : st.Percent + "%";
        int alpha = st.Percent < 0 ? 140 : (st.Stale ? 95 : 255);
        Color color = Color.FromArgb(alpha, LevelColor(st.Percent));

        float H = DesignHeight * dpi;
        float U = IconHeight * dpi;
        float iconW = U * 0.70f;
        float em = U * 1.0f;
        float stroke = Math.Max(1.5f * dpi, U * 0.078f);

        float textW;
        using (FontFamily ff = ResolveFamily())
        using (StringFormat sf = TypographicFormat())
        using (GraphicsPath tp = TextPath(text, ff, em, sf))
            textW = tp.GetBounds().Width;

        float boltW = st.Charging ? (BoltGap + BoltW) * dpi : 0f;
        int W = (int)Math.Ceiling(PadLeft * dpi + iconW + Gap * dpi + textW + boltW + PadRight * dpi);
        int Hi = (int)Math.Ceiling(H);

        Bitmap bmp = new Bitmap(W, Hi, PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(1, 0, 0, 0)); // invisible but hit-testable
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float left = PadLeft * dpi;
            float top = (Hi - U) / 2f;
            float cx = left + iconW / 2f;

            using (SolidBrush brush = new SolidBrush(color))
            using (Pen pen = new Pen(color, stroke))
            {
                pen.LineJoin = LineJoin.Round;
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;

                float r = U * 0.245f - stroke / 2f;
                using (GraphicsPath outline = RoundedRect(left + stroke / 2f, top + stroke / 2f, iconW - stroke, U - stroke, r))
                    g.DrawPath(pen, outline);
                g.DrawLine(pen, cx, top + stroke / 2f, cx, top + U * 0.31f);

                float textLeft = left + iconW + Gap * dpi;
                using (FontFamily ff = ResolveFamily())
                using (StringFormat sf = TypographicFormat())
                using (GraphicsPath tp = TextPath(text, ff, em, sf))
                {
                    RectangleF tb = tp.GetBounds();
                    using (Matrix m = new Matrix())
                    {
                        m.Translate(textLeft - tb.X, Hi / 2f - (tb.Y + tb.Height / 2f));
                        tp.Transform(m);
                    }
                    g.FillPath(brush, tp);

                    if (st.Charging)
                    {
                        float bx = textLeft + tb.Width + BoltGap * dpi;
                        float bw = BoltW * dpi, bh = BoltH * dpi;
                        float by = (Hi - bh) / 2f;
                        PointF[] pts =
                        {
                            new PointF(bx + 0.60f * bw, by),
                            new PointF(bx + 0.02f * bw, by + 0.60f * bh),
                            new PointF(bx + 0.40f * bw, by + 0.60f * bh),
                            new PointF(bx + 0.26f * bw, by + 1.00f * bh),
                            new PointF(bx + 0.95f * bw, by + 0.38f * bh),
                            new PointF(bx + 0.56f * bw, by + 0.38f * bh),
                        };
                        g.FillPolygon(brush, pts);
                    }
                }
            }
        }
        return bmp;
    }

    public static Icon CreateAppIcon()
    {
        const int S = 32;
        const float U = 26f;
        float iconW = U * 0.70f;
        float stroke = Math.Max(2f, U * 0.085f);
        float left = (S - iconW) / 2f;
        float top = (S - U) / 2f;
        Color color = Amber;
        using (Bitmap bmp = new Bitmap(S, S, PixelFormat.Format32bppPArgb))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using (Pen pen = new Pen(color, stroke))
                {
                    pen.LineJoin = LineJoin.Round;
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    float cx = left + iconW / 2f;
                    float r = U * 0.245f - stroke / 2f;
                    using (GraphicsPath outline = RoundedRect(left + stroke / 2f, top + stroke / 2f, iconW - stroke, U - stroke, r))
                        g.DrawPath(pen, outline);
                    g.DrawLine(pen, cx, top + stroke / 2f, cx, top + U * 0.31f);
                }
            }
            IntPtr h = bmp.GetHicon();
            return Icon.FromHandle(h);
        }
    }

    static FontFamily ResolveFamily()
    {
        try { return new FontFamily("Segoe UI"); }
        catch { return FontFamily.GenericSansSerif; }
    }

    static StringFormat TypographicFormat()
    {
        StringFormat sf = (StringFormat)StringFormat.GenericTypographic.Clone();
        sf.FormatFlags |= StringFormatFlags.NoClip;
        return sf;
    }

    static GraphicsPath TextPath(string text, FontFamily ff, float emPx, StringFormat sf)
    {
        GraphicsPath p = new GraphicsPath();
        p.AddString(text, ff, (int)FontStyle.Bold, emPx, new PointF(0, 0), sf);
        return p;
    }

    static GraphicsPath RoundedRect(float x, float y, float w, float h, float r)
    {
        if (r < 0) r = 0;
        float d = r * 2f;
        GraphicsPath p = new GraphicsPath();
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

public sealed class TaskbarWidget : Form
{
    const int WS_EX_LAYERED = 0x00080000;
    const int WS_EX_TOOLWINDOW = 0x00000080;
    const int WS_EX_NOACTIVATE = 0x08000000;
    const int WS_EX_TRANSPARENT = 0x00000020;
    static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010, SWP_SHOWWINDOW = 0x0040;
    const int SW_SHOWNOACTIVATE = 4, SW_HIDE = 0;
    const int SM_CXSCREEN = 0, SM_CYSCREEN = 1;
    const uint GW_HWNDPREV = 3;
    const int GWL_EXSTYLE = -20, WS_EX_TOPMOST = 0x0008;
    const uint MONITOR_DEFAULTTONEAREST = 2;
    const int DWMWA_CLOAKED = 14;
    static readonly uint OwnPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    struct SIZE { public int CX, CY; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }
    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO mi);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hWnd, int attr, out int value, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int idx);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int idx);

    readonly TipForm tip = new TipForm();
    readonly System.Windows.Forms.Timer hoverTimer = new System.Windows.Forms.Timer();
    string tipText = "";
    WidgetState state;
    Bitmap surface;
    bool dirty = true;
    bool shown;
    IntPtr fsWindow;
    int curX, curY, curW, curH;
    float dpi = 1f;

    public event EventHandler LeftClick;

    public TaskbarWidget()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Cursor = Cursors.Hand;
        Text = "Razer Battery";
        hoverTimer.Interval = 300;
        hoverTimer.Tick += delegate { hoverTimer.Stop(); ShowTipNow(); };
        IntPtr h = Handle; // create hidden handle now
        using (Graphics g = CreateGraphics()) dpi = g.DpiX / 96f;
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            return cp;
        }
    }

    public void SetState(WidgetState st)
    {
        if (st.Percent == state.Percent && st.Charging == state.Charging && st.Stale == state.Stale && surface != null)
            return;
        state = st;
        dirty = true;
    }

    public void SetTooltip(string text)
    {
        tipText = text ?? "";
        if (tip.Visible) ShowTipNow();
    }

    void ShowTipNow()
    {
        if (tipText.Length == 0 || !shown) return;
        tip.ShowText(tipText, new Rectangle(curX, curY, curW, curH), dpi);
    }

    public void Sync()
    {
        IntPtr hwnd = Handle;
        bool rebuilt = false;
        if (dirty || surface == null)
        {
            RebuildSurface();
            rebuilt = true;
        }

        bool visible = false;
        int x = 0, y = 0;
        IntPtr tray = FindWindow("Shell_TrayWnd", null);
        if (tray != IntPtr.Zero && IsWindowVisible(tray))
        {
            RECT tr;
            if (GetWindowRect(tray, out tr))
            {
                int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN);
                int th = tr.Bottom - tr.Top;
                bool onScreen = tr.Bottom <= sh + 1 && tr.Top >= -1 && tr.Left >= -1 && tr.Right <= sw + 1 && th >= 16 && th <= 160;
                bool bottomBar = tr.Top >= sh - 200;
                bool lift;
                if (onScreen && bottomBar && !IsFullscreenBlocking(tray, out lift))
                {
                    RECT anchor = tr;
                    IntPtr notify = FindWindowEx(tray, IntPtr.Zero, "TrayNotifyWnd", null);
                    RECT nr;
                    if (notify != IntPtr.Zero && GetWindowRect(notify, out nr) && nr.Left > tr.Left && nr.Left < tr.Right)
                        anchor = nr;
                    int gap = (int)Math.Round(8f * dpi);
                    x = anchor.Left - gap - curW;
                    y = tr.Top + (th - curH) / 2;
                    if (x < tr.Left) x = tr.Left;
                    if (lift) y = tr.Top - curH - (int)Math.Round(6f * dpi);
                    visible = true;
                }
            }
        }

        if (!visible)
        {
            hoverTimer.Stop();
            tip.HideTip();
            if (shown) { ShowWindow(hwnd, SW_HIDE); shown = false; }
            return;
        }

        bool moved = !shown || x != curX || y != curY;
        if (!rebuilt && !moved)
        {
            // explorer re-raises Shell_TrayWnd when its flyouts (e.g. the hidden-icons
            // chevron) open; if the taskbar ends up above us, the widget is covered
            if (shown && IsTaskbarAbove(hwnd, tray))
                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
            return;
        }

        SetWindowPos(hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE | (shown ? 0u : SWP_SHOWWINDOW));
        ApplyLayered(x, y);
        curX = x; curY = y; shown = true;
    }

    bool IsTaskbarAbove(IntPtr hwnd, IntPtr tray)
    {
        if (tray == IntPtr.Zero) return false;
        IntPtr h = GetWindow(hwnd, GW_HWNDPREV);
        int guard = 0;
        while (h != IntPtr.Zero && guard++ < 512)
        {
            if (h == tray) return true;
            if ((GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64() & WS_EX_TOPMOST) == 0) return false;
            h = GetWindow(h, GW_HWNDPREV);
        }
        return false;
    }

    void RebuildSurface()
    {
        Bitmap old = surface;
        surface = WidgetRenderer.Render(state, dpi);
        curW = surface.Width;
        curH = surface.Height;
        if (old != null) old.Dispose();
        dirty = false;
    }

    void ApplyLayered(int x, int y)
    {
        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr hBmp = surface.GetHbitmap(Color.FromArgb(0));
        IntPtr old = SelectObject(memDc, hBmp);
        try
        {
            POINT dst; dst.X = x; dst.Y = y;
            SIZE sz; sz.CX = surface.Width; sz.CY = surface.Height;
            POINT src; src.X = 0; src.Y = 0;
            BLENDFUNCTION blend;
            blend.BlendOp = 0;              // AC_SRC_OVER
            blend.BlendFlags = 0;
            blend.SourceConstantAlpha = 255;
            blend.AlphaFormat = 1;          // AC_SRC_ALPHA
            UpdateLayeredWindow(Handle, screenDc, ref dst, ref sz, memDc, ref src, 0, ref blend, 2); // ULW_ALPHA
        }
        finally
        {
            SelectObject(memDc, old);
            DeleteObject(hBmp);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    // Windows re-raises the taskbar above a fullscreen window whenever it loses focus
    // (e.g. a borderless-fullscreen game while another monitor's app is active), so keep
    // hiding while the window that last held the foreground fullscreen still covers the
    // taskbar's monitor; once it is minimized or stops covering, show the widget again.
    bool IsFullscreenBlocking(IntPtr tray, out bool lift)
    {
        lift = false;
        IntPtr fg = GetForegroundWindow();
        if (CoversTrayMonitor(fg, tray))
        {
            fsWindow = fg;
            return true;
        }
        // Show Desktop (Win+D) raises the desktop above every window instead of
        // minimizing them, so the latched fullscreen window still looks covering: the
        // desktop is what the user sees, show the widget and ignore the latch.
        if (IsDesktopForeground(fg)) return false;
        // The Start menu (Win) moves the taskbar into a system composition layer above
        // every normal window (topmost included), so the widget cannot sit on the
        // taskbar while Start is open; float it just above the taskbar instead.
        if (IsStartForeground(fg))
        {
            lift = true;
            return false;
        }
        if (fsWindow != IntPtr.Zero)
        {
            if (CoversTrayMonitor(fsWindow, tray)) return true;
            fsWindow = IntPtr.Zero;
        }
        // Started while a fullscreen app was already in the background (never seen as
        // foreground): mirror the taskbar itself, which sits below such a window.
        return IsTrayBelowCoveringWindow(tray);
    }

    static bool IsDesktopForeground(IntPtr h)
    {
        if (h == IntPtr.Zero) return false;
        StringBuilder sb = new StringBuilder(64);
        GetClassName(h, sb, 64);
        string cls = sb.ToString();
        return cls == "Progman" || cls == "WorkerW";
    }

    static bool IsStartForeground(IntPtr h)
    {
        if (h == IntPtr.Zero) return false;
        StringBuilder sb = new StringBuilder(64);
        GetClassName(h, sb, 64);
        if (sb.ToString() != "Windows.UI.Core.CoreWindow") return false;
        uint pid;
        GetWindowThreadProcessId(h, out pid);
        return IsProcessName(pid, "SearchHost") || IsProcessName(pid, "StartMenuExperienceHost");
    }

    static bool IsProcessName(uint pid, string name)
    {
        try
        {
            using (System.Diagnostics.Process p = System.Diagnostics.Process.GetProcessById((int)pid))
                return string.Equals(p.ProcessName, name, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    bool CoversTrayMonitor(IntPtr h, IntPtr tray)
    {
        if (h == IntPtr.Zero || h == Handle || !IsWindow(h) || !IsWindowVisible(h) || IsIconic(h)) return false;
        if (IsShellSurface(h)) return false;
        RECT m;
        if (!TryGetTrayMonitor(tray, out m)) return false;
        RECT r;
        if (!GetWindowRect(h, out r) || !Covers(r, m)) return false;
        int cloaked;
        if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
        return true;
    }

    bool IsTrayBelowCoveringWindow(IntPtr tray)
    {
        RECT m;
        if (!TryGetTrayMonitor(tray, out m)) return false;
        bool covered = false;
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            if (h == tray) return false;
            if (h == Handle) return true;
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            if (pid == OwnPid) return true;
            long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
            // layered/tool/click-through windows are always-on overlays (e.g. NVIDIA GeForce Overlay), not apps
            if ((ex & (WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) != 0) return true;
            RECT r;
            if (!GetWindowRect(h, out r) || !Covers(r, m)) return true;
            if (IsShellSurface(h)) return true;
            int cloaked;
            if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            covered = true;
            return false;
        }, IntPtr.Zero);
        return covered;
    }

    static bool TryGetTrayMonitor(IntPtr tray, out RECT m)
    {
        m = new RECT();
        IntPtr mon = MonitorFromWindow(tray, MONITOR_DEFAULTTONEAREST);
        if (mon == IntPtr.Zero) return false;
        MONITORINFO mi = new MONITORINFO();
        mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
        if (!GetMonitorInfo(mon, ref mi)) return false;
        m = mi.rcMonitor;
        return true;
    }

    static bool Covers(RECT r, RECT m)
    {
        return r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
    }

    static bool IsShellSurface(IntPtr h)
    {
        StringBuilder sb = new StringBuilder(64);
        GetClassName(h, sb, 64);
        string cls = sb.ToString();
        return cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd";
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        if (shown && tipText.Length > 0)
        {
            hoverTimer.Stop();
            hoverTimer.Start();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hoverTimer.Stop();
        tip.HideTip();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Right)
        {
            hoverTimer.Stop();
            tip.HideTip();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
        {
            EventHandler h = LeftClick;
            if (h != null) h(this, EventArgs.Empty);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (surface != null) { surface.Dispose(); surface = null; }
            hoverTimer.Dispose();
            tip.Dispose();
        }
        base.Dispose(disposing);
    }
}

sealed class TipForm : Form
{
    const int WS_EX_TOOLWINDOW = 0x00000080;
    const int WS_EX_NOACTIVATE = 0x08000000;
    const int CS_DROPSHADOW = 0x00020000;

    Font font;
    float scale;
    string text = "";

    public TipForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(249, 249, 249);
        DoubleBuffered = true;
        scale = 1f;
        font = new Font("Microsoft YaHei UI", 12.5f, FontStyle.Regular, GraphicsUnit.Pixel);
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            cp.ClassStyle |= CS_DROPSHADOW;
            return cp;
        }
    }

    public void ShowText(string text, Rectangle anchor, float dpi)
    {
        this.text = text;
        if (Math.Abs(scale - dpi) > 0.01f)
        {
            font.Dispose();
            font = new Font("Microsoft YaHei UI", 12.5f * dpi, FontStyle.Regular, GraphicsUnit.Pixel);
            scale = dpi;
        }
        Size ts = TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        int padX = (int)Math.Round(11 * dpi), padY = (int)Math.Round(6 * dpi);
        int w = ts.Width + padX * 2 + 2, h = ts.Height + padY * 2 + 2;
        ClientSize = new Size(w, h);
        int x = anchor.Left + (anchor.Width - w) / 2;
        int y = anchor.Top - h - (int)Math.Round(8 * dpi);
        if (x < 0) x = 0;
        if (y < 0) y = 0;
        Location = new Point(x, y);
        if (!Visible) Show();
        else { Invalidate(); Update(); }
    }

    public void HideTip()
    {
        if (Visible) Hide();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        int padX = (int)Math.Round(11 * scale), padY = (int)Math.Round(6 * scale);
        TextRenderer.DrawText(g, text, font, new Rectangle(padX + 1, padY + 1, ClientSize.Width, ClientSize.Height), Color.FromArgb(28, 28, 28), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        using (Pen p = new Pen(Color.FromArgb(200, 200, 200)))
            g.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) font.Dispose();
        base.Dispose(disposing);
    }
}
