using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class Probe
{
    const int DIGCF_PRESENT = 0x02;
    const int DIGCF_DEVICEINTERFACE = 0x10;
    const uint GENERIC_READ = 0x80000000;
    const uint GENERIC_WRITE = 0x40000000;
    const uint FILE_SHARE_READ = 1;
    const uint FILE_SHARE_WRITE = 2;
    const uint OPEN_EXISTING = 3;
    const int HIDP_STATUS_SUCCESS = 0x00110000;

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

    static string Hex(byte[] d, int off, int count)
    {
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < count && off + i < d.Length; i++) sb.Append(d[off + i].ToString("X2")).Append(' ');
        return sb.ToString().Trim();
    }

    const byte StatusOk = 2, StatusBusy = 1, StatusTimeout = 4;
    const int StatusForeign = 0x100;

    static byte[] BuildRequest(byte txn, byte cls, byte cmd)
    {
        byte[] frame = new byte[90];
        frame[1] = txn;
        frame[5] = 2;
        frame[6] = cls;
        frame[7] = cmd;
        byte crc = 0;
        for (int i = 2; i < 88; i++) crc ^= frame[i];
        frame[88] = crc;
        return frame;
    }

    // returns (status, value)
    static void Query(IntPtr dev, byte txn, byte cls, byte cmd, bool verbose, out int status, out int value)
    {
        value = -1;
        byte[] req = BuildRequest(txn, cls, cmd);
        byte[] frame = new byte[91];
        Array.Copy(req, 0, frame, 1, 90);
        if (!HidD_SetFeature(dev, frame, 91))
        {
            Console.WriteLine("    SetFeature failed err=" + Marshal.GetLastWin32Error());
            status = -1;
            return;
        }
        int sends = 1, foreign = 0, polls = 0;
        Stopwatch sw = Stopwatch.StartNew();
        Thread.Sleep(60);
        status = -1;
        while (true)
        {
            byte[] resp = new byte[91];
            if (!HidD_GetFeature(dev, resp, 91))
            {
                Console.WriteLine("    GetFeature failed err=" + Marshal.GetLastWin32Error());
                return;
            }
            polls++;
            byte st = resp[1];
            bool match = resp[7] == cls && resp[8] == cmd;
            status = st;
            if (verbose) Console.WriteLine(string.Format("    poll#{0} t={1}ms status={2:X2} tid'={3:X2} cls={4:X2} cmd={5:X2} raw={6}", polls, sw.ElapsedMilliseconds, st, resp[2], resp[7], resp[8], Hex(resp, 1, 14)));
            bool isForeign = st == StatusOk && !match;
            if (sw.ElapsedMilliseconds < 1000 && (st == StatusBusy || isForeign))
            {
                if (isForeign)
                {
                    foreign++;
                    if (sends < 10)
                    {
                        if (!HidD_SetFeature(dev, frame, 91)) { Console.WriteLine("    re-SetFeature failed err=" + Marshal.GetLastWin32Error()); return; }
                        sends++;
                        Thread.Sleep(15);
                        continue;
                    }
                }
                Thread.Sleep(80);
                continue;
            }
            if (isForeign) { status = StatusForeign; return; }
            if (match) value = resp[10];
            if (verbose || sends > 1 || polls > 3) Console.WriteLine(string.Format("    done: status={0:X2} value={1} sends={2} foreign={3} polls={4} elapsed={5}ms", status, value, sends, foreign, polls, sw.ElapsedMilliseconds));
            return;
        }
    }

    static void Main(string[] args)
    {
        bool verbose = args.Length > 0 && args[0] == "-v";
        byte[] tids = { 0x1F, 0x3F, 0xFF, 0x9F, 0x08 };
        Guid g = GUID_DEVINTERFACE_HID;
        IntPtr h = SetupDiGetClassDevsW(ref g, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (h == new IntPtr(-1)) { Console.WriteLine("SetupDiGetClassDevs failed: " + Marshal.GetLastWin32Error()); return; }

        int idx = 0;
        while (true)
        {
            SP_DEVICE_INTERFACE_DATA did = new SP_DEVICE_INTERFACE_DATA();
            did.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
            if (!SetupDiEnumDeviceInterfaces(h, IntPtr.Zero, ref g, idx, ref did)) break;
            idx++;

            int req = 0;
            SetupDiGetDeviceInterfaceDetailW(h, ref did, IntPtr.Zero, 0, out req, IntPtr.Zero);
            IntPtr buf = Marshal.AllocHGlobal(req);
            Marshal.WriteInt32(buf, 8);
            string path = null;
            int req2;
            if (SetupDiGetDeviceInterfaceDetailW(h, ref did, buf, req, out req2, IntPtr.Zero))
                path = Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4));
            Marshal.FreeHGlobal(buf);
            if (path == null) continue;

            IntPtr dev = CreateFileW(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (dev == new IntPtr(-1)) continue;

            HIDD_ATTRIBUTES attr = new HIDD_ATTRIBUTES();
            attr.Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES));
            HidD_GetAttributes(dev, ref attr);
            if (attr.VendorID != 0x1532) { CloseHandle(dev); continue; }

            IntPtr pp = IntPtr.Zero;
            HIDP_CAPS caps = new HIDP_CAPS();
            bool hasCaps = false;
            if (HidD_GetPreparsedData(dev, out pp))
            {
                int st = HidP_GetCaps(pp, out caps);
                HidD_FreePreparsedData(pp);
                hasCaps = st == HIDP_STATUS_SUCCESS;
            }
            if (!hasCaps || caps.FeatureReportByteLength != 91) { CloseHandle(dev); continue; }

            StringBuilder prod = new StringBuilder(128);
            HidD_GetProductString(dev, prod, prod.Capacity * 2);
            Console.WriteLine("============================================================");
            Console.WriteLine(string.Format("PID={0:X4} iface caps: UP={1:X4} U={2:X4} In={3} Out={4} Feat={5} \"{6}\"", attr.ProductID, caps.UsagePage, caps.Usage, caps.InputReportByteLength, caps.OutputReportByteLength, caps.FeatureReportByteLength, prod));
            Console.WriteLine("PATH: " + path);

            // battery
            int st0 = 0, raw = -1; byte usedTid = 0;
            foreach (byte t in tids)
            {
                Query(dev, t, 0x07, 0x80, verbose, out st0, out raw);
                Console.WriteLine(string.Format("  [battery 07:80] tid={0:X2} -> status={1:X2} raw={2}", t, st0, raw));
                if (st0 == StatusOk) { usedTid = t; break; }
                if (st0 == -1 || st0 == StatusForeign) break;
            }
            if (st0 == StatusOk && raw >= 0)
            {
                int level = (int)Math.Round(raw / 255.0 * 100, MidpointRounding.ToEven);
                Console.WriteLine(string.Format("  => LEVEL {0}% (raw {1})", level, raw));
                if (usedTid == 0) usedTid = 0x1F;
                int cst = 0, craw = -1;
                Query(dev, usedTid, 0x07, 0x84, verbose, out cst, out craw);
                Console.WriteLine(string.Format("  [charging 07:84] tid={0:X2} -> status={1:X2} raw={2} => charging={3}", usedTid, cst, craw, cst == StatusOk && craw >= 0 ? (craw != 0).ToString() : "unknown"));
            }
            CloseHandle(dev);
        }
        SetupDiDestroyDeviceInfoList(h);
        Console.WriteLine("done.");
    }
}
