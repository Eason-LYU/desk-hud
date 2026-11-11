using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace DeskHud
{
    /// <summary>
    /// Reads ATK/VXE 2.4G mouse battery over the vendor HID interface
    /// (usage page 0xFF05, report id 0x08, request 7D 72 02 00 01 07 01,
    ///  reply byte 7 = battery percentage).
    /// </summary>
    static class HidBattery
    {
        public static Action<string> Tracer;

        static void T(string s)
        {
            var t = Tracer;
            if (t != null) t(s);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct GUID { public uint Data1; public ushort Data2; public ushort Data3; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public byte[] Data4; }

        [StructLayout(LayoutKind.Sequential)]
        struct SP_DEVICE_INTERFACE_DATA { public uint cbSize; public GUID InterfaceClassGuid; public uint Flags; public IntPtr Reserved; }

        [StructLayout(LayoutKind.Sequential)]
        struct HIDD_ATTRIBUTES { public uint Size; public ushort VendorID; public ushort ProductID; public ushort VersionNumber; }

        [StructLayout(LayoutKind.Sequential)]
        struct HIDP_CAPS
        {
            public ushort Usage; public ushort UsagePage;
            public ushort InputReportByteLength; public ushort OutputReportByteLength; public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps; public ushort NumberInputValueCaps; public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps; public ushort NumberOutputValueCaps; public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps; public ushort NumberFeatureValueCaps; public ushort NumberFeatureDataIndices;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct OVERLAPPED { public IntPtr Internal; public IntPtr InternalHigh; public uint Offset; public uint OffsetHigh; public IntPtr hEvent; }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr SetupDiGetClassDevs(ref GUID classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetupDiEnumDeviceInterfaces(IntPtr hDevInfo, IntPtr devInfo, ref GUID interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr hDevInfo, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, out uint requiredSize, IntPtr deviceInfoData);
        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        [DllImport("hid.dll", SetLastError = true)]
        static extern bool HidD_GetAttributes(IntPtr hidDeviceObject, ref HIDD_ATTRIBUTES attributes);
        [DllImport("hid.dll", SetLastError = true)]
        static extern bool HidD_GetPreparsedData(IntPtr hidDeviceObject, out IntPtr preparsedData);
        [DllImport("hid.dll", SetLastError = true)]
        static extern int HidP_GetCaps(IntPtr preparsedData, ref HIDP_CAPS capabilities);
        [DllImport("hid.dll", SetLastError = true)]
        static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateFile(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool WriteFile(IntPtr hFile, byte[] buffer, uint numberOfBytesToWrite, out uint numberOfBytesWritten, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool ReadFile(IntPtr hFile, byte[] buffer, uint numberOfBytesToRead, out uint numberOfBytesRead, ref OVERLAPPED overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr CreateEvent(IntPtr eventAttributes, bool manualReset, bool initialState, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetOverlappedResult(IntPtr hFile, ref OVERLAPPED overlapped, out uint numberOfBytesTransferred, bool wait);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CancelIoEx(IntPtr hFile, ref OVERLAPPED overlapped);

        const uint DIGCF_PRESENT = 0x02;
        const uint DIGCF_DEVICEINTERFACE = 0x10;
        const uint GENERIC_READ = 0x80000000;
        const uint GENERIC_WRITE = 0x40000000;
        const uint FILE_SHARE_READ = 1;
        const uint FILE_SHARE_WRITE = 2;
        const uint OPEN_EXISTING = 3;
        const uint FILE_FLAG_OVERLAPPED = 0x40000000;
        static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);
        static readonly Guid HidInterfaceGuid = new Guid("4D1E55B2-F16F-11CF-88CB-001111000030");

        public static int? Read(ushort vid, ushort usagePage, out string error)
        {
            error = "";
            string path = FindPath(vid, usagePage);
            T("FindPath -> " + (path ?? "null"));
            if (path == null)
            {
                error = "未找到设备接口（接收器没插？）";
                return null;
            }

            IntPtr writeHandle = CreateFile(path, GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            T("writeHandle=" + writeHandle.ToInt64() + " err=" + Marshal.GetLastWin32Error());
            if (writeHandle == INVALID_HANDLE_VALUE)
            {
                error = "打开写入句柄失败，错误码 " + Marshal.GetLastWin32Error();
                return null;
            }

            IntPtr readHandle = CreateFile(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            T("readHandle=" + readHandle.ToInt64() + " err=" + Marshal.GetLastWin32Error());
            if (readHandle == INVALID_HANDLE_VALUE)
            {
                error = "打开读取句柄失败，错误码 " + Marshal.GetLastWin32Error();
                CloseHandle(writeHandle);
                return null;
            }

            try
            {
                var req = new byte[64];
                req[0] = 0x08; req[1] = 0x7D; req[2] = 0x72; req[3] = 0x02;
                req[4] = 0x00; req[5] = 0x01; req[6] = 0x07; req[7] = 0x01;

                for (int attempt = 0; attempt < 3; attempt++)
                {
                    uint written;
                    bool wok = WriteFile(writeHandle, req, (uint)req.Length, out written, IntPtr.Zero);
                    T("attempt " + attempt + " write=" + wok + " n=" + written + " err=" + Marshal.GetLastWin32Error());
                    if (!wok)
                    {
                        error = "发送请求失败，错误码 " + Marshal.GetLastWin32Error();
                        return null;
                    }

                    int? level = WaitForReply(readHandle, 600);
                    T("attempt " + attempt + " level=" + (level.HasValue ? level.Value.ToString() : "null"));
                    if (level.HasValue) return level;
                    Thread.Sleep(120);
                }

                error = "接收器没有回复（鼠标可能休眠，动一下鼠标）";
                return null;
            }
            finally
            {
                CloseHandle(readHandle);
                CloseHandle(writeHandle);
            }
        }

        static string FindPath(ushort vid, ushort usagePage)
        {
            byte[] gb = HidInterfaceGuid.ToByteArray();
            var guid = new GUID
            {
                Data1 = BitConverter.ToUInt32(gb, 0),
                Data2 = BitConverter.ToUInt16(gb, 4),
                Data3 = BitConverter.ToUInt16(gb, 6),
                Data4 = new byte[8]
            };
            Array.Copy(gb, 8, guid.Data4, 0, 8);

            IntPtr set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            T("SetupDiGetClassDevs=" + set.ToInt64());
            if (set == INVALID_HANDLE_VALUE) return null;

            try
            {
                for (uint i = 0; ; i++)
                {
                    var did = new SP_DEVICE_INTERFACE_DATA();
                    did.cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref did)) break;

                    uint required;
                    SetupDiGetDeviceInterfaceDetail(set, ref did, IntPtr.Zero, 0, out required, IntPtr.Zero);
                    if (required == 0) continue;

                    IntPtr buffer = Marshal.AllocHGlobal((int)required);
                    try
                    {
                        Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref did, buffer, required, out required, IntPtr.Zero))
                            continue;

                        string path = Marshal.PtrToStringUni(IntPtr.Add(buffer, 4));
                        if (string.IsNullOrEmpty(path)) continue;

                        IntPtr h = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero,
                            OPEN_EXISTING, 0, IntPtr.Zero);
                        if (h == INVALID_HANDLE_VALUE) continue;
                        try
                        {
                            var attrs = new HIDD_ATTRIBUTES();
                            attrs.Size = (uint)Marshal.SizeOf(typeof(HIDD_ATTRIBUTES));
                            if (!HidD_GetAttributes(h, ref attrs) || attrs.VendorID != vid) continue;

                            IntPtr pp;
                            if (!HidD_GetPreparsedData(h, out pp)) continue;
                            try
                            {
                                var caps = new HIDP_CAPS();
                                if (HidP_GetCaps(pp, ref caps) != 0x110000) continue;
                                if (caps.UsagePage == usagePage) return path;
                            }
                            finally { HidD_FreePreparsedData(pp); }
                        }
                        finally { CloseHandle(h); }
                    }
                    finally { Marshal.FreeHGlobal(buffer); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return null;
        }

        static int? WaitForReply(IntPtr readHandle, int timeoutMs)
        {
            var buf = new byte[64];
            var deadline = Environment.TickCount + timeoutMs;
            while (Environment.TickCount < deadline)
            {
                int remaining = deadline - Environment.TickCount;
                if (remaining <= 0) break;
                int? n = ReadOnce(readHandle, buf, Math.Min(remaining, 150));
                if (!n.HasValue || n.Value < 8) continue;
                int len = n.Value;
                if (buf[1] == 0x72 && buf[5] == 0x07)
                {
                    int level = buf[7];
                    if (level >= 0 && level <= 100) return level;
                }
            }
            return null;
        }

        static int? ReadOnce(IntPtr handle, byte[] buffer, int timeoutMs)
        {
            var ov = new OVERLAPPED();
            ov.hEvent = CreateEvent(IntPtr.Zero, true, false, null);
            if (ov.hEvent == IntPtr.Zero) return null;

            try
            {
                uint read;
                if (ReadFile(handle, buffer, (uint)buffer.Length, out read, ref ov))
                    return (int)read;

                int err = Marshal.GetLastWin32Error();
                if (err != 997) return null; // ERROR_IO_PENDING
                uint wait = WaitForSingleObject(ov.hEvent, (uint)timeoutMs);
                if (wait != 0)
                {
                    CancelIoEx(handle, ref ov);
                    uint drained;
                    GetOverlappedResult(handle, ref ov, out drained, true);
                    return null;
                }
                if (!GetOverlappedResult(handle, ref ov, out read, false)) return null;
                return (int)read;
            }
            finally
            {
                CloseHandle(ov.hEvent);
            }
        }
    }
}
