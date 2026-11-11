using System;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace DeskHud
{
    /// <summary>
    /// 单次往返延迟。
    /// 首选 IcmpSendEcho（真正的 ICMP）；如果当前进程被系统拒绝（低完整性下常见 拒绝访问），
    /// 自动退化为 TCP 连接耗时（对 443 端口做一次握手），并在进程内记住不再重试 ICMP。
    /// </summary>
    static class PingStats
    {
        [DllImport("iphlpapi.dll", SetLastError = true)]
        static extern IntPtr IcmpCreateFile();
        [DllImport("iphlpapi.dll", SetLastError = true)]
        static extern bool IcmpCloseHandle(IntPtr handle);
        [DllImport("iphlpapi.dll", SetLastError = true)]
        static extern uint IcmpSendEcho(IntPtr handle, uint address, byte[] requestData, ushort requestSize,
                                        IntPtr requestOptions, byte[] replyBuffer, uint replySize, uint timeout);

        static bool _tcpOnly;

        public static bool UsingTcp { get { return _tcpOnly; } }

        public static double Read(string host, int timeoutMs)
        {
            if (!_tcpOnly)
            {
                double ms = IcmpPing(host, timeoutMs);
                if (ms >= 0) return ms;
                if (_tcpOnly) return TcpPing(host, 443, timeoutMs);
                return -1;
            }
            return TcpPing(host, 443, timeoutMs);
        }

        static double IcmpPing(string host, int timeoutMs)
        {
            IntPtr handle = IcmpCreateFile();
            if (handle == IntPtr.Zero || handle == new IntPtr(-1))
            {
                int err = Marshal.GetLastWin32Error();
                LogOnce("icmp create failed err=" + err);
                if (err == 5) _tcpOnly = true;
                return -1;
            }

            try
            {
                IPAddress ip;
                if (!IPAddress.TryParse(host, out ip))
                {
                    _tcpOnly = true;   // ICMP 需要 IP 字面量
                    return -1;
                }
                uint addr = BitConverter.ToUInt32(ip.GetAddressBytes(), 0);

                var payload = new byte[32];
                for (int i = 0; i < payload.Length; i++) payload[i] = (byte)(i + 1);
                var reply = new byte[64 + payload.Length + 16];

                uint n = IcmpSendEcho(handle, addr, payload, (ushort)payload.Length, IntPtr.Zero,
                                      reply, (uint)reply.Length, (uint)timeoutMs);
                if (n == 0)
                {
                    int err = Marshal.GetLastWin32Error();
                    LogOnce("icmp send=0 err=" + err);
                    if (err == 5) _tcpOnly = true;
                    return -1;
                }

                uint status = BitConverter.ToUInt32(reply, 0);
                uint rtt = BitConverter.ToUInt32(reply, 4);
                if (status != 0)
                {
                    LogOnce("icmp status=" + status);
                    return -1;
                }
                return rtt;
            }
            finally
            {
                IcmpCloseHandle(handle);
            }
        }

        static double TcpPing(string host, int port, int timeoutMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using (var c = new TcpClient())
                {
                    IAsyncResult ar = c.BeginConnect(host, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) return -1;
                    c.EndConnect(ar);
                    sw.Stop();
                    return sw.Elapsed.TotalMilliseconds;
                }
            }
            catch
            {
                return -1;
            }
        }

        static void LogOnce(string msg)
        {
            Program.Log("ping " + msg);
        }

        public static string IcmpTest(string host)
        {
            double ms = IcmpPing(host, 1000);
            return "icmp=" + ms + "ms tcpOnly=" + _tcpOnly;
        }
    }
}
