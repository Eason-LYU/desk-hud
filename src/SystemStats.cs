using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DeskHud
{
    /// <summary>
    /// 零依赖的系统指标：CPU 占用（GetSystemTimes）、物理内存（GlobalMemoryStatusEx）、
    /// 网络吞吐（GetIfTable 累计计数差分）。全部不需要管理员权限。
    /// </summary>
    static class SystemStats
    {
        [StructLayout(LayoutKind.Sequential)]
        struct FILETIME { public uint Low; public uint High; }

        [DllImport("kernel32.dll")]
        static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

        static ulong _prevIdle, _prevKernel, _prevUser;
        static bool _hasPrev;

        static ulong Join(FILETIME t)
        {
            return ((ulong)t.High << 32) | t.Low;
        }

        public static double CpuPercent()
        {
            FILETIME idle, kernel, user;
            if (!GetSystemTimes(out idle, out kernel, out user)) return 0;

            ulong i = Join(idle), k = Join(kernel), u = Join(user);
            if (!_hasPrev)
            {
                _prevIdle = i; _prevKernel = k; _prevUser = u;
                _hasPrev = true;
                return 0;
            }

            ulong di = i - _prevIdle, dk = k - _prevKernel, du = u - _prevUser;
            _prevIdle = i; _prevKernel = k; _prevUser = u;

            ulong total = dk + du;          // kernel 已包含 idle
            if (total == 0) return 0;
            if (di > total) di = total;
            double busy = (double)(total - di);
            double pct = busy * 100.0 / total;
            if (pct < 0) return 0;
            if (pct > 100) return 100;
            return pct;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

        public static void Memory(out double usedGb, out double totalGb, out double percent)
        {
            usedGb = totalGb = percent = 0;
            var m = new MEMORYSTATUSEX();
            m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            if (!GlobalMemoryStatusEx(ref m) || m.ullTotalPhys == 0) return;

            totalGb = m.ullTotalPhys / 1073741824.0;
            usedGb = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0;
            percent = m.dwMemoryLoad;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MIB_IFROW
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string wszName;
            public uint dwIndex;
            public uint dwType;
            public uint dwMtu;
            public uint dwSpeed;
            public uint dwPhysAddrLen;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public byte[] bPhysAddr;
            public uint dwAdminStatus;
            public uint dwOperStatus;
            public uint dwLastChange;
            public uint dwInOctets;
            public uint dwInUcastPkts;
            public uint dwInNUcastPkts;
            public uint dwInDiscards;
            public uint dwInErrors;
            public uint dwInUnknownProtos;
            public uint dwOutOctets;
            public uint dwOutUcastPkts;
            public uint dwOutNUcastPkts;
            public uint dwOutDiscards;
            public uint dwOutErrors;
            public uint dwOutQLen;
            public uint dwDescrLen;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public byte[] bDescr;
        }

        [DllImport("iphlpapi.dll")]
        static extern int GetIfTable(IntPtr pIfTable, ref int pdwSize, bool bOrder);

        class IfCounter
        {
            public uint In;
            public uint Out;
        }

        static readonly Dictionary<uint, IfCounter> _ifPrev = new Dictionary<uint, IfCounter>();
        static int _lastNetTick;

        public static void NetRates(out double inBps, out double outBps)
        {
            inBps = outBps = 0;

            int size = 0;
            GetIfTable(IntPtr.Zero, ref size, false);
            if (size <= 0) return;

            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                if (GetIfTable(buf, ref size, false) != 0) return;

                int count = Marshal.ReadInt32(buf);
                int rowSize = Marshal.SizeOf(typeof(MIB_IFROW));
                IntPtr p = new IntPtr(buf.ToInt64() + 4);
                ulong din = 0, dout = 0;

                for (int i = 0; i < count; i++)
                {
                    var row = (MIB_IFROW)Marshal.PtrToStructure(p, typeof(MIB_IFROW));
                    p = new IntPtr(p.ToInt64() + rowSize);

                    if (row.dwType == 24 || row.dwType == 131) continue;   // loopback / tunnel
                    if (row.dwOperStatus != 4 && row.dwOperStatus != 5) continue; // connected / operational

                    IfCounter c;
                    if (!_ifPrev.TryGetValue(row.dwIndex, out c))
                    {
                        c = new IfCounter();
                        c.In = row.dwInOctets;
                        c.Out = row.dwOutOctets;
                        _ifPrev[row.dwIndex] = c;
                        continue;
                    }

                    din += unchecked((uint)(row.dwInOctets - c.In));
                    dout += unchecked((uint)(row.dwOutOctets - c.Out));
                    c.In = row.dwInOctets;
                    c.Out = row.dwOutOctets;
                }

                int now = Environment.TickCount;
                if (_lastNetTick != 0)
                {
                    double dt = (now - _lastNetTick) / 1000.0;
                    if (dt > 0.05)
                    {
                        inBps = din / dt;
                        outBps = dout / dt;
                    }
                }
                _lastNetTick = now;
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }
    }
}
