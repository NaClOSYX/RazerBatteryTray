using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("Razer 鼠标电量")]
[assembly: System.Reflection.AssemblyProduct("RazerBatteryTray")]
[assembly: System.Reflection.AssemblyDescription("Razer 鼠标电量任务栏控件")]
[assembly: System.Reflection.AssemblyVersion("1.0.2.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.2.0")]
[assembly: System.Reflection.AssemblyInformationalVersion(AppInfo.Version)]

static class AppInfo
{
    public const string Version = "1.0.2";
}

static class Native
{
    [DllImport("user32.dll")]
    public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);
}

sealed class TrayContext : ApplicationContext
{
    const int PollIntervalMs = 30000;
    const int LowBatteryThreshold = 30;
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunValue = "RazerBatteryTray";

    readonly TaskbarWidget widget;
    readonly NotifyIcon notify;
    readonly ContextMenuStrip menu;
    readonly ToolStripMenuItem statusItem;
    readonly ToolStripMenuItem dpiItem;
    readonly ToolStripMenuItem dpiCustomItem;
    readonly ToolStripMenuItem pollItem;
    readonly ToolStripMenuItem refreshItem;
    readonly ToolStripMenuItem startupItem;
    readonly ToolStripMenuItem exitItem;
    readonly SynchronizationContext ui;
    readonly System.Threading.Timer timer;
    readonly System.Windows.Forms.Timer uiTimer;

    int polling;
    int rePoll;
    bool closed;
    bool lowNotified;

    RazerReading last;   // result of the most recent poll (may be a failure)
    RazerReading best;   // most recent successful reading
    DateTime bestAt = DateTime.MinValue;

    public TrayContext()
    {
        ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        statusItem = new ToolStripMenuItem();
        statusItem.Enabled = false;
        refreshItem = new ToolStripMenuItem("立即刷新");
        startupItem = new ToolStripMenuItem("开机自启");
        exitItem = new ToolStripMenuItem("退出");

        ToolStripMenuItem versionItem = new ToolStripMenuItem("版本 " + AppInfo.Version);
        versionItem.Enabled = false;

        refreshItem.Click += delegate { TriggerPoll(); };
        startupItem.Click += OnStartupClick;
        exitItem.Click += delegate { ExitThread(); };

        dpiItem = new ToolStripMenuItem("DPI：—");
        int[] dpiPresets = { 400, 800, 1600, 3200, 6400 };
        foreach (int preset in dpiPresets)
        {
            int v = preset;
            ToolStripMenuItem mi = new ToolStripMenuItem(v + " DPI");
            mi.Tag = v;
            mi.Click += delegate { ChangeDpi(v); };
            dpiItem.DropDownItems.Add(mi);
        }
        dpiItem.DropDownItems.Add(new ToolStripSeparator());
        dpiCustomItem = new ToolStripMenuItem("自定义…");
        dpiCustomItem.Click += delegate { OnDpiCustom(); };
        dpiItem.DropDownItems.Add(dpiCustomItem);

        pollItem = new ToolStripMenuItem("回报率：—");
        int[] rateOptions = { 8000, 4000, 2000, 1000, 500, 125 };
        foreach (int option in rateOptions)
        {
            int hz = option;
            ToolStripMenuItem mi = new ToolStripMenuItem(hz + " Hz");
            mi.Tag = hz;
            mi.Click += delegate { ChangePollRate(hz); };
            pollItem.DropDownItems.Add(mi);
        }

        menu = new ContextMenuStrip();
        menu.Items.Add(statusItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(dpiItem);
        menu.Items.Add(pollItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(refreshItem);
        menu.Items.Add(startupItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(versionItem);
        menu.Opening += delegate { SyncMenu(); TriggerPoll(); };

        widget = new TaskbarWidget();
        notify = new NotifyIcon();
        notify.Icon = WidgetRenderer.CreateAppIcon();
        notify.Text = "雷蛇鼠标电量";
        notify.Visible = true;
        widget.LeftClick += delegate { TriggerPoll(); };
        widget.MouseUp += delegate(object s, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                // menu must own the foreground or keyboard navigation / outside-click dismissal break
                Native.SetForegroundWindow(menu.Handle);
                menu.Show(widget, e.Location);
            }
        };
        UpdateVisuals();
        widget.Sync();
        SyncMenu();

        uiTimer = new System.Windows.Forms.Timer();
        uiTimer.Interval = 300;
        uiTimer.Tick += delegate { widget.Sync(); };
        uiTimer.Start();

        timer = new System.Threading.Timer(OnTimer, null, 0, PollIntervalMs);
    }

    void OnTimer(object state)
    {
        if (closed) return;
        if (Interlocked.Exchange(ref polling, 1) == 1)
        {
            Interlocked.Exchange(ref rePoll, 1);
            return;
        }
        RazerReading r;
        try { r = RazerHid.Poll(); }
        catch (Exception ex)
        {
            r = new RazerReading();
            r.Error = "内部错误：" + ex.Message;
            r.ErrorKind = 3;
        }
        try
        {
            ui.Post(delegate
            {
                try { Apply(r); }
                finally { ReleasePoll(); }
            }, null);
        }
        catch
        {
            ReleasePoll();
        }
    }

    void ReleasePoll()
    {
        Interlocked.Exchange(ref polling, 0);
        if (Interlocked.Exchange(ref rePoll, 0) == 1 && !closed) TriggerPoll();
    }

    delegate bool SettingAction(out string error);

    void ChangeDpi(int dpi)
    {
        ApplySetting("DPI", delegate(out string err) { return RazerHid.SetDpi(dpi, dpi, out err); });
    }

    void ChangePollRate(int hz)
    {
        ApplySetting("回报率", delegate(out string err) { return RazerHid.SetPollRate(hz, out err); });
    }

    void OnDpiCustom()
    {
        int cur = best != null && best.DpiX > 0 ? best.DpiX : 1600;
        using (DpiDialog dlg = new DpiDialog(cur))
        {
            if (dlg.ShowDialog() != DialogResult.OK) return;
            int dpi = dlg.Dpi;
            if (best != null && best.DpiX == dpi && (best.DpiY <= 0 || best.DpiY == dpi)) return;
            ChangeDpi(dpi);
        }
    }

    void ApplySetting(string name, SettingAction action)
    {
        if (closed) return;
        ThreadPool.QueueUserWorkItem(delegate
        {
            while (Interlocked.Exchange(ref polling, 1) == 1) Thread.Sleep(40);
            string err = "";
            bool ok = false;
            try
            {
                ok = action(out err);
                if (ok)
                {
                    if (closed) { ReleasePoll(); return; }
                    RazerReading r;
                    try { r = RazerHid.Poll(); }
                    catch (Exception ex)
                    {
                        r = new RazerReading();
                        r.Error = "内部错误：" + ex.Message;
                        r.ErrorKind = 3;
                    }
                    RazerReading rr = r;
                    ui.Post(delegate { try { Apply(rr); } finally { ReleasePoll(); } }, null);
                    return;
                }
            }
            catch (Exception ex)
            {
                ok = false;
                err = "内部错误：" + ex.Message;
            }
            string fail = name + " 修改失败：" + (err.Length > 0 ? err : "未知错误");
            try
            {
                ui.Post(delegate
                {
                    try
                    {
                        if (!closed)
                        {
                            notify.BalloonTipTitle = "修改" + name + "失败";
                            notify.BalloonTipText = Clip(fail, 250);
                            notify.BalloonTipIcon = ToolTipIcon.Warning;
                            notify.ShowBalloonTip(5000);
                        }
                    }
                    finally { ReleasePoll(); }
                }, null);
            }
            catch { ReleasePoll(); }
        });
    }

    void Apply(RazerReading r)
    {
        if (closed) return;
        last = r;
        if (r != null && r.Ok)
        {
            best = r;
            bestAt = DateTime.Now;
            bool charging = r.ChargingKnown && r.Charging;
            bool low = r.Percent >= 0 && r.Percent < LowBatteryThreshold && !charging;
            if (low && !lowNotified)
            {
                notify.BalloonTipTitle = r.Product + " 电量低";
                notify.BalloonTipText = "当前电量 " + r.Percent + "%，请及时充电";
                notify.BalloonTipIcon = ToolTipIcon.Warning;
                notify.ShowBalloonTip(10000);
            }
            lowNotified = low;
        }
        UpdateVisuals();
        SyncMenu();
    }

    void TriggerPoll()
    {
        if (closed) return;
        try { timer.Change(0, PollIntervalMs); }
        catch (ObjectDisposedException) { }
    }

    string lastVisualKey;
    string lastTip;

    void UpdateVisuals()
    {
        WidgetState st = BuildState();
        string key = st.Percent + "|" + st.Charging + "|" + st.Stale;
        if (key != lastVisualKey)
        {
            lastVisualKey = key;
            widget.SetState(st);
            widget.Sync();
        }
        string tip = Clip(BuildTooltip(), 1023);
        if (tip != lastTip)
        {
            lastTip = tip;
            widget.SetTooltip(tip);
        }
    }

    WidgetState BuildState()
    {
        WidgetState st = new WidgetState();
        if (best != null)
        {
            st.Percent = best.Percent;
            st.Charging = best.ChargingKnown && best.Charging;
            st.Stale = !(last != null && last.Ok);
        }
        else
        {
            st.Percent = -1;
        }
        return st;
    }

    string DeviceName()
    {
        if (best != null) return best.Product;
        if (last != null && last.Product.Length > 0) return last.Product;
        return "Razer 鼠标";
    }

    string Detail()
    {
        if (last == null) return "正在检测设备…";
        if (last.Ok)
        {
            RazerReading r = last;
            string s = "电量 " + r.Percent + "%";
            if (r.ChargingKnown) s += r.Charging ? " · 充电中" : " · 电池供电";
            string t = RazerHid.TransportLabel(r.Pid);
            if (t.Length > 0) s += " · " + t;
            return s;
        }
        if (best != null)
            return "上次读数 " + best.Percent + "% · " + last.Error + " · " + Ago(DateTime.Now - bestAt);
        return "未检测到设备：" + last.Error;
    }

    string BuildTooltip()
    {
        return DeviceName() + " · " + Detail();
    }

    static string Ago(TimeSpan span)
    {
        if (span.TotalSeconds < 60) return "刚刚";
        if (span.TotalMinutes < 60) return ((int)span.TotalMinutes) + "分钟前";
        return ((int)span.TotalHours) + "小时前";
    }

    static string Clip(string s, int max)
    {
        if (s == null) return "";
        return s.Length <= max ? s : s.Substring(0, max);
    }

    void SyncMenu()
    {
        statusItem.Text = "  " + BuildTooltip();
        startupItem.Checked = IsStartupEnabled();

        int dx = best != null ? best.DpiX : 0;
        int dy = best != null ? best.DpiY : 0;
        bool haveDpi = dx > 0;
        bool symmetric = dy <= 0 || dy == dx;
        dpiItem.Text = haveDpi ? "DPI：" + (symmetric ? dx.ToString() : dx + " × " + dy) : "DPI：—";
        dpiItem.Enabled = best != null;
        dpiCustomItem.Text = haveDpi ? "自定义…（当前 " + dx + "）" : "自定义…";
        foreach (ToolStripItem ti in dpiItem.DropDownItems)
        {
            ToolStripMenuItem mi = ti as ToolStripMenuItem;
            if (mi == null || !(mi.Tag is int)) continue;
            mi.Checked = haveDpi && symmetric && (int)mi.Tag == dx;
        }

        int hz = best != null ? best.PollRate : 0;
        pollItem.Text = hz > 0 ? "回报率：" + hz + " Hz" : "回报率：—";
        pollItem.Enabled = best != null;
        foreach (ToolStripItem ti in pollItem.DropDownItems)
        {
            ToolStripMenuItem mi = ti as ToolStripMenuItem;
            if (mi == null || !(mi.Tag is int)) continue;
            mi.Checked = hz > 0 && (int)mi.Tag == hz;
        }
    }

    void OnStartupClick(object sender, EventArgs e)
    {
        SetStartup(!IsStartupEnabled());
        SyncMenu();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !closed)
        {
            closed = true;
            try { timer.Dispose(); } catch { }
            try { uiTimer.Stop(); uiTimer.Dispose(); } catch { }
            try { widget.Dispose(); } catch { }
            try { notify.Visible = false; notify.Dispose(); } catch { }
            menu.Dispose();
        }
        base.Dispose(disposing);
    }

    static bool IsStartupEnabled()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, false))
            {
                if (k == null) return false;
                string s = k.GetValue(RunValue) as string;
                return s != null && s.Length > 0;
            }
        }
        catch { return false; }
    }

    static void SetStartup(bool on)
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (k == null) return;
                if (on) k.SetValue(RunValue, "\"" + Application.ExecutablePath + "\"");
                else k.DeleteValue(RunValue, false);
            }
        }
        catch { }
    }
}

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (Array.IndexOf(args, "--once") >= 0)
        {
            RunOnce();
            return;
        }

        bool createdNew;
        using (Mutex m = new Mutex(true, "Local\\RazerBatteryTray", out createdNew))
        {
            if (!createdNew) return;
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new TrayContext());
        }
    }

    static void RunOnce()
    {
        try { Console.OutputEncoding = Encoding.UTF8; } catch { }
        RazerReading r = RazerHid.Poll();
        if (r.Ok)
        {
            string charge = r.ChargingKnown ? (r.Charging ? "充电中" : "未充电") : "充电状态未知";
            Console.WriteLine(r.Product + "  " + r.Percent + "%  " + charge + "  [" + RazerHid.TransportLabel(r.Pid) + " " + r.Pid.ToString("X4") + "]");
        }
        else
        {
            Console.WriteLine("读取失败: " + r.Error + (r.Product.Length > 0 ? " (" + r.Product + " " + r.Pid.ToString("X4") + ")" : ""));
            Environment.ExitCode = 1;
        }
    }
}
