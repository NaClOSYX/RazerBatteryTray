using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

static class HidDump
{
    const int DIGCF_PRESENT = 0x02;
    const int DIGCF_DEVICEINTERFACE = 0x10;
    const uint GENERIC_READ = 0x80000000;
    const uint GENERIC_WRITE = 0x40000000;
    const uint FILE_SHARE_READ = 1;
    const uint FILE_SHARE_WRITE = 2;
    const uint OPEN_EXISTING = 3;
    const uint IOCTL_HID_GET_REPORT_DESCRIPTOR = 0x000B0003;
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

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetupDiGetDeviceInstanceIdW(IntPtr DeviceInfoSet, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData, StringBuilder DeviceInstanceId, int DeviceInstanceIdSize, out int RequiredSize);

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

    [DllImport("hid.dll", CharSet = CharSet.Unicode)]
    static extern bool HidD_GetManufacturerString(IntPtr HidDeviceObject, StringBuilder Buffer, int BufferLength);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(IntPtr hDevice, uint dwIoControlCode, byte[] lpInBuffer, int nInBufferSize, byte[] lpOutBuffer, int nOutBufferSize, out int lpBytesReturned, IntPtr lpOverlapped);

    static string Hex(byte[] d, int count)
    {
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < count; i++) sb.Append(d[i].ToString("X2")).Append(' ');
        return sb.ToString().Trim();
    }

    static void Main(string[] args)
    {
        bool all = args.Length > 0 && args[0] == "-a";
        Guid g = GUID_DEVINTERFACE_HID;
        IntPtr h = SetupDiGetClassDevsW(ref g, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (h == new IntPtr(-1)) { Console.WriteLine("SetupDiGetClassDevs failed: " + Marshal.GetLastWin32Error()); return; }

        int idx = 0;
        SP_DEVICE_INTERFACE_DATA did = new SP_DEVICE_INTERFACE_DATA();
        while (true)
        {
            did = new SP_DEVICE_INTERFACE_DATA();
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

            StringBuilder iid = new StringBuilder(512);
            int r3;
            SetupDiGetDeviceInstanceIdW(h, ref did, iid, iid.Capacity, out r3);

            IntPtr dev = CreateFileW(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            uint access = GENERIC_READ | GENERIC_WRITE;
            if (dev == new IntPtr(-1))
            {
                dev = CreateFileW(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                access = 0;
            }
            if (dev == new IntPtr(-1)) { Console.WriteLine("[open failed] " + iid + " err=" + Marshal.GetLastWin32Error()); continue; }

            HIDD_ATTRIBUTES attr = new HIDD_ATTRIBUTES();
            attr.Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES));
            HidD_GetAttributes(dev, ref attr);

            if (!all && attr.VendorID != 0x1532) { CloseHandle(dev); continue; }

            IntPtr pp = IntPtr.Zero;
            HIDP_CAPS caps = new HIDP_CAPS();
            string capsStr = "?";
            if (HidD_GetPreparsedData(dev, out pp))
            {
                int st = HidP_GetCaps(pp, out caps);
                HidD_FreePreparsedData(pp);
                if (st == HIDP_STATUS_SUCCESS)
                    capsStr = string.Format("UP=0x{0:X4} U=0x{1:X4} In={2} Out={3} Feat={4} LinkCols={5}",
                        caps.UsagePage, caps.Usage, caps.InputReportByteLength, caps.OutputReportByteLength, caps.FeatureReportByteLength, caps.NumberLinkCollectionNodes);
            }

            StringBuilder prod = new StringBuilder(128);
            string prodStr = "";
            if (HidD_GetProductString(dev, prod, prod.Capacity * 2)) prodStr = prod.ToString();

            Console.WriteLine("------------------------------------------------------------");
            Console.WriteLine("IID : " + iid);
            Console.WriteLine("PATH: " + path);
            Console.WriteLine(string.Format("ATTR: VID={0:X4} PID={1:X4} VER={2:X4} access={3} Product=\"{4}\"", attr.VendorID, attr.ProductID, attr.VersionNumber, access == 0 ? "R" : "RW", prodStr));
            Console.WriteLine("CAPS: " + capsStr);

            if (args.Length > 0 && args[0] == "-v" || (all))
            {
                byte[] desc = new byte[4096];
                int got = 0;
                bool ok = DeviceIoControl(dev, IOCTL_HID_GET_REPORT_DESCRIPTOR, null, 0, desc, desc.Length, out got, IntPtr.Zero);
                if (!ok) Console.WriteLine("GET_REPORT_DESCRIPTOR failed err=" + Marshal.GetLastWin32Error());
                if (ok && got > 0)
                {
                    Console.WriteLine("REPORT DESCRIPTOR (" + got + " bytes):");
                    for (int i = 0; i < got; i += 16)
                    {
                        int n = Math.Min(16, got - i);
                        byte[] part = new byte[n];
                        Array.Copy(desc, i, part, 0, n);
                        Console.WriteLine("  " + (i.ToString("X3")) + ": " + Hex(part, n));
                    }
                }
            }
            CloseHandle(dev);
        }
        SetupDiDestroyDeviceInfoList(h);
    }
}
