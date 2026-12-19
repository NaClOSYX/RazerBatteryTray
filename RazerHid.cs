using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public sealed class RazerReading
{
    public bool Ok;
    public int Percent = -1;
    public bool Charging;
    public bool ChargingKnown;
    public ushort Pid;
    public string Product = "";
    public string Error = "";
    public int ErrorKind; // 0 none, 1 no-reply, 2 busy by another app, 3 io/open error
    public int DpiX;
    public int DpiY;
    public int PollRate;
}

public static class RazerHid
{
    public const ushort RazerVendorId = 0x1532;
    public const ushort WiredPid = 0x00E5;
    public const ushort ReceiverPid = 0x00E6;

    const int DIGCF_PRESENT = 0x02;
    const int DIGCF_DEVICEINTERFACE = 0x10;
    const uint GENERIC_READ = 0x80000000;
    const uint GENERIC_WRITE = 0x40000000;
    const uint FILE_SHARE_READ = 1;
    const uint FILE_SHARE_WRITE = 2;
    const uint OPEN_EXISTING = 3;
    const int HIDP_STATUS_SUCCESS = 0x00110000;

    const byte StatusOk = 2;
    const byte StatusBusy = 1;
    const byte StatusTimeout = 4;
    const int StatusForeign = 0x100;
    const int Sends = 10;
    const int InitialWaitMs = 60;
    const int BusyGapMs = 80;
    const int ForeignGapMs = 15;
    const int DeadlineMs = 1000;

    static readonly byte[] TransactionIds = { 0x1F, 0x3F, 0xFF, 0x9F, 0x08 };
    static readonly Dictionary<ushort, byte> PreferredTid = new Dictionary<ushort, byte>
    {
        { 0x00E5, 0x1F }, { 0x00E6, 0x1F },
    };
    static readonly Dictionary<ushort, string> KnownNames = new Dictionary<ushort, string>
    {
        { 0x00E5, "Razer Viper V4 Pro" }, { 0x00E6, "Razer Viper V4 Pro" },
    };

    static Guid GUID_DEVINTERFACE_HID = new Guid("4D1E55B2-F16F-11CF-88CB-001111000030");

    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct HIDD_ATTRIBUTES
    {
        public int Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct HIDP_CAPS
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr SetupDiGetClassDevsW(ref Guid ClassGuid, IntPtr Enumerator, IntPtr hwndParent, int Flags);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetupDiEnumDeviceInterfaces(IntPtr DeviceInfoSet, IntPtr DeviceInfoData, ref Guid InterfaceClassGuid, int MemberIndex, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr DeviceInfoSet, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData, IntPtr DeviceInterfaceDetailData, int DeviceInterfaceDetailDataSize, out int RequiredSize, IntPtr DeviceInfoData);

    [DllImport("setupapi.dll")]
    static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);

    [DllImport("hid.dll", SetLastError = true)]
    static extern bool HidD_GetAttributes(IntPtr HidDeviceObject, ref HIDD_ATTRIBUTES Attributes);

    [DllImport("hid.dll", SetLastError = true)]
    static extern bool HidD_GetPreparsedData(IntPtr HidDeviceObject, out IntPtr PreparsedData);

    [DllImport("hid.dll")]
    static extern bool HidD_FreePreparsedData(IntPtr PreparsedData);

    [DllImport("hid.dll")]
    static extern int HidP_GetCaps(IntPtr PreparsedData, out HIDP_CAPS Capabilities);

    [DllImport("hid.dll", CharSet = CharSet.Unicode)]
    static extern bool HidD_GetProductString(IntPtr HidDeviceObject, StringBuilder Buffer, int BufferLength);

    [DllImport("hid.dll", SetLastError = true)]
    static extern bool HidD_SetFeature(IntPtr HidDeviceObject, byte[] ReportBuffer, int ReportBufferLength);

    [DllImport("hid.dll", SetLastError = true)]
    static extern bool HidD_GetFeature(IntPtr HidDeviceObject, byte[] ReportBuffer, int ReportBufferLength);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr hObject);

    sealed class HidIface
    {
        public string Path;
        public ushort Pid;
        public string Product;
        public int Mi;
        public int Order;
    }

    public static string TransportLabel(ushort pid)
    {
        if (pid == WiredPid) return "有线";
        if (pid == ReceiverPid) return "无线";
        return "";
    }

    static List<HidIface> Enumerate()
    {
        List<HidIface> list = new List<HidIface>();
        Guid g = GUID_DEVINTERFACE_HID;
        IntPtr h = SetupDiGetClassDevsW(ref g, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (h == new IntPtr(-1)) return list;
        try
        {
            int idx = 0;
            while (true)
            {
                SP_DEVICE_INTERFACE_DATA did = new SP_DEVICE_INTERFACE_DATA();
                did.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                if (!SetupDiEnumDeviceInterfaces(h, IntPtr.Zero, ref g, idx, ref did)) break;
                idx++;

                int req = 0;
                SetupDiGetDeviceInterfaceDetailW(h, ref did, IntPtr.Zero, 0, out req, IntPtr.Zero);
                if (req <= 0) continue;
                IntPtr buf = Marshal.AllocHGlobal(req);
                string path = null;
                try
                {
                    Marshal.WriteInt32(buf, 8);
                    int req2;
                    if (SetupDiGetDeviceInterfaceDetailW(h, ref did, buf, req, out req2, IntPtr.Zero))
                        path = Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4));
                }
                finally { Marshal.FreeHGlobal(buf); }
                if (path == null) continue;

                IntPtr dev = CreateFileW(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                if (dev == new IntPtr(-1)) continue;
                try
                {
                    HIDD_ATTRIBUTES attr = new HIDD_ATTRIBUTES();
                    attr.Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES));
                    if (!HidD_GetAttributes(dev, ref attr)) continue;
                    if (attr.VendorID != RazerVendorId) continue;

                    IntPtr pp;
                    if (!HidD_GetPreparsedData(dev, out pp)) continue;
                    HIDP_CAPS caps = new HIDP_CAPS();
                    int rc = HidP_GetCaps(pp, out caps);
                    HidD_FreePreparsedData(pp);
                    if (rc != HIDP_STATUS_SUCCESS) continue;
                    if (caps.FeatureReportByteLength != 91) continue;
                    if (caps.UsagePage != 0x000C) continue;

                    StringBuilder prod = new StringBuilder(128);
                    string pname = HidD_GetProductString(dev, prod, prod.Capacity * 2) ? prod.ToString().Trim() : "";
                    HidIface it = new HidIface();
                    it.Path = path;
                    it.Pid = attr.ProductID;
                    it.Product = pname;
                    it.Mi = ParseMi(path);
                    it.Order = list.Count;
                    list.Add(it);
                }
                finally { CloseHandle(dev); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(h); }
        return list;
    }

    static int ParseMi(string path)
    {
        string lower = path.ToLowerInvariant();
        int i = lower.IndexOf("&mi_");
        if (i < 0) return 99;
        i += 4;
        int j = i;
        while (j < lower.Length && lower[j] != '&' && lower[j] != '#') j++;
        int v;
        if (int.TryParse(lower.Substring(i, j - i), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out v))
            return v;
        return 99;
    }

    static int PidRank(ushort pid)
    {
        if (pid == WiredPid) return 0;
        if (pid == ReceiverPid) return 1;
        return 2;
    }

    public static RazerReading Poll()
    {
        List<HidIface> ifaces = Enumerate();
        RazerReading notFound = new RazerReading();
        notFound.Error = "未发现雷蛇设备";
        notFound.ErrorKind = 1;
        if (ifaces.Count == 0) return notFound;

        ifaces.Sort(delegate(HidIface a, HidIface b)
        {
            int ra = PidRank(a.Pid), rb = PidRank(b.Pid);
            if (ra != rb) return ra.CompareTo(rb);
            if (a.Mi != b.Mi) return a.Mi.CompareTo(b.Mi);
            if (a.Pid != b.Pid) return a.Pid.CompareTo(b.Pid);
            return a.Order.CompareTo(b.Order);
        });

        RazerReading foreign = null, io = null, noReply = null;
        foreach (HidIface it in ifaces)
        {
            RazerReading r = PollIface(it);
            if (r.Ok) return r;
            if (r.ErrorKind == 2) foreign = r;
            else if (r.ErrorKind == 3) io = r;
            else noReply = r;
        }
        if (foreign != null) return foreign;
        if (io != null) return io;
        return noReply != null ? noReply : notFound;
    }

    static RazerReading PollIface(HidIface it)
    {
        RazerReading res = new RazerReading();
        res.Pid = it.Pid;
        string known;
        if (KnownNames.TryGetValue(it.Pid, out known)) res.Product = known;
        else if (it.Product.Length > 0) res.Product = it.Product;
        else res.Product = "Razer " + it.Pid.ToString("X4");

        IntPtr dev = CreateFileW(it.Path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (dev == new IntPtr(-1))
        {
            res.Error = "无法打开设备";
            res.ErrorKind = 3;
            return res;
        }
        try
        {
            List<byte> tids = new List<byte>();
            byte pref;
            if (PreferredTid.TryGetValue(it.Pid, out pref)) tids.Add(pref);
            foreach (byte t in TransactionIds)
                if (!tids.Contains(t)) tids.Add(t);

            bool sawTimeout = false;
            foreach (byte tid in tids)
            {
                byte[] rep;
                int st = Query(dev, tid, 0x07, 0x80, 2, null, out rep);
                if (st == -1)
                {
                    res.Error = "设备通信失败";
                    res.ErrorKind = 3;
                    return res;
                }
                if (st == StatusOk && rep != null)
                {
                    int raw = rep[10];
                    int level = (int)Math.Round(raw / 255.0 * 100, MidpointRounding.ToEven);
                    if (level > 100) level = 100;
                    res.Ok = true;
                    res.Percent = level;
                    int cst = Query(dev, tid, 0x07, 0x84, 2, null, out rep);
                    if (cst == StatusOk && rep != null)
                    {
                        res.ChargingKnown = true;
                        res.Charging = rep[10] != 0;
                    }
                    ReadDpiAndRate(dev, tid, res);
                    return res;
                }
                if (st == StatusForeign)
                {
                    res.Error = "设备回复被其它程序（如 Synapse）占用";
                    res.ErrorKind = 2;
                    return res;
                }
                if (st == StatusTimeout) { sawTimeout = true; continue; }
            }
            res.Error = sawTimeout ? "设备无响应（可能处于休眠）" : "设备未正常回复";
            res.ErrorKind = 1;
            return res;
        }
        finally { CloseHandle(dev); }
    }

    static void ReadDpiAndRate(IntPtr dev, byte tid, RazerReading res)
    {
        byte[] rep;
        int st = Query(dev, tid, 0x04, 0x85, 7, null, out rep);
        if (st == StatusOk && rep != null)
        {
            int dx = (rep[10] << 8) | rep[11];
            int dy = (rep[12] << 8) | rep[13];
            if (dx > 0)
            {
                res.DpiX = dx;
                res.DpiY = dy > 0 ? dy : dx;
            }
        }
        st = Query(dev, tid, 0x00, 0xC0, 1, null, out rep);
        if (st == StatusOk && rep != null)
            res.PollRate = PollRateCodeToHz(rep[10]);
    }

    static int PollRateCodeToHz(int code)
    {
        switch (code)
        {
            case 0x01: return 8000;
            case 0x02: return 4000;
            case 0x04: return 2000;
            case 0x08: return 1000;
            case 0x10: return 500;
            case 0x20: return 250;
            case 0x40: return 125;
            default: return 0;
        }
    }

    static byte PollRateHzToCode(int hz)
    {
        switch (hz)
        {
            case 8000: return 0x01;
            case 4000: return 0x02;
            case 2000: return 0x04;
            case 1000: return 0x08;
            case 500: return 0x10;
            case 250: return 0x20;
            case 125: return 0x40;
            default: return 0;
        }
    }

    public static bool SetDpi(int dpiX, int dpiY, out string error)
    {
        if (dpiX < 100) dpiX = 100;
        if (dpiX > 50000) dpiX = 50000;
        if (dpiY < 100) dpiY = 100;
        if (dpiY > 50000) dpiY = 50000;
        byte[] args = new byte[7];
        args[0] = 0x01;
        args[1] = (byte)((dpiX >> 8) & 0xFF);
        args[2] = (byte)(dpiX & 0xFF);
        args[3] = (byte)((dpiY >> 8) & 0xFF);
        args[4] = (byte)(dpiY & 0xFF);
        return SendSetting(0x04, 0x05, 7, args, out error, null);
    }

    public static bool SetPollRate(int hz, out string error)
    {
        byte code = PollRateHzToCode(hz);
        if (code == 0)
        {
            error = "不支持的回报率";
            return false;
        }
        return SendSetting(0x00, 0x40, 2, new byte[] { 0x00, code }, out error, new byte[] { 0x01, code });
    }

    static bool SendSetting(byte cls, byte cmd, byte size, byte[] args, out string error, byte[] altArgs)
    {
        error = "";
        List<HidIface> ifaces = Enumerate();
        if (ifaces.Count == 0)
        {
            error = "未发现雷蛇设备";
            return false;
        }
        ifaces.Sort(delegate(HidIface a, HidIface b)
        {
            int ra = PidRank(a.Pid), rb = PidRank(b.Pid);
            if (ra != rb) return ra.CompareTo(rb);
            if (a.Mi != b.Mi) return a.Mi.CompareTo(b.Mi);
            if (a.Pid != b.Pid) return a.Pid.CompareTo(b.Pid);
            return a.Order.CompareTo(b.Order);
        });
        string last = "未检测到设备";
        foreach (HidIface it in ifaces)
        {
            IntPtr dev = CreateFileW(it.Path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (dev == new IntPtr(-1))
            {
                last = "无法打开设备";
                continue;
            }
            try
            {
                List<byte> tids = new List<byte>();
                byte pref;
                if (PreferredTid.TryGetValue(it.Pid, out pref)) tids.Add(pref);
                foreach (byte t in TransactionIds)
                    if (!tids.Contains(t)) tids.Add(t);
                foreach (byte tid in tids)
                {
                    byte[] rep;
                    int st = Query(dev, tid, 0x07, 0x80, 2, null, out rep);
                    if (st == StatusOk && rep != null)
                        return SendSettingOn(dev, tid, cls, cmd, size, args, altArgs, out error);
                    if (st == -1)
                    {
                        last = "设备通信失败";
                        break;
                    }
                    if (st == StatusForeign)
                    {
                        last = "设备回复被其它程序（如 Synapse）占用";
                        break;
                    }
                    if (st == StatusTimeout) last = "设备无响应（可能处于休眠）";
                }
            }
            finally { CloseHandle(dev); }
        }
        error = last;
        return false;
    }

    static bool SendSettingOn(IntPtr dev, byte tid, byte cls, byte cmd, byte size, byte[] args, byte[] altArgs, out string error)
    {
        error = "";
        byte[] rep;
        int st = Query(dev, tid, cls, cmd, size, args, out rep);
        if (st == StatusOk && altArgs != null)
            st = Query(dev, tid, cls, cmd, size, altArgs, out rep);
        if (st == StatusOk) return true;
        if (st == StatusForeign) error = "设备回复被其它程序（如 Synapse）占用";
        else if (st == -1) error = "设备通信失败";
        else if (st == StatusBusy) error = "设备忙，请重试";
        else if (st == StatusTimeout) error = "设备无响应（可能处于休眠）";
        else error = "设备拒绝设置（状态码 " + st + "）";
        return false;
    }

    static byte[] BuildRequest(byte tid, byte cls, byte cmd, byte size, byte[] args)
    {
        byte[] f = new byte[90];
        f[1] = tid;
        f[5] = size;
        f[6] = cls;
        f[7] = cmd;
        if (args != null)
        {
            int n = Math.Min(args.Length, 80);
            for (int i = 0; i < n; i++) f[8 + i] = args[i];
        }
        byte crc = 0;
        for (int i = 2; i < 88; i++) crc ^= f[i];
        f[88] = crc;
        return f;
    }

    // Returns StatusOk/StatusBusy/StatusTimeout/StatusForeign (or a device status code), or -1 on HID I/O failure.
    // reply receives the 91-byte response buffer on a matching successful reply.
    static int Query(IntPtr dev, byte tid, byte cls, byte cmd, byte size, byte[] args, out byte[] reply)
    {
        reply = null;
        byte[] req = BuildRequest(tid, cls, cmd, size, args);
        byte[] frame = new byte[91];
        Array.Copy(req, 0, frame, 1, 90);
        if (!HidD_SetFeature(dev, frame, 91)) return -1;

        int sends = 1;
        Stopwatch sw = Stopwatch.StartNew();
        Thread.Sleep(InitialWaitMs);
        while (true)
        {
            byte[] resp = new byte[91];
            if (!HidD_GetFeature(dev, resp, 91)) return -1;
            int st = resp[1];
            bool match = resp[7] == cls && resp[8] == cmd;
            bool foreign = st == StatusOk && !match;
            if (sw.ElapsedMilliseconds < DeadlineMs && (st == StatusBusy || foreign))
            {
                if (foreign && sends < Sends)
                {
                    // Another app's reply overwrote ours: re-ask at once and read back quickly.
                    if (!HidD_SetFeature(dev, frame, 91)) return -1;
                    sends++;
                    Thread.Sleep(ForeignGapMs);
                    continue;
                }
                Thread.Sleep(BusyGapMs);
                continue;
            }
            if (foreign) return StatusForeign;
            if (st == StatusOk && match) reply = resp;
            return st;
        }
    }
}
