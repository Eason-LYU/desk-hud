using System;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace DeskHud
{
    static class PingStats
    {
        internal static string Source = "";
        static string lastHost, lastMode;
        static bool lastTcp;
        static int hits;
        internal static string[] Targets(string mode)
        {
            if (mode == "auto" || mode == "1.1.1.1" || String.IsNullOrWhiteSpace(mode))
                return new [] {"223.5.5.5", "119.29.29.29", "1.1.1.1"};
            if (mode == "cn") return new [] {"223.5.5.5", "119.29.29.29"};
            return new [] {mode == "global" ? "1.1.1.1" : mode};
        }

        public static double Read(string mode, int timeout)
        {
            return Select(mode, delegate(string host, bool tcp) { return Probe(host,tcp,timeout); });
        }

        internal static double Select(string mode, Func<string,bool,double> probe)
        {
            string[] targets = Targets(mode);
            bool prefer = mode == lastMode && lastHost != null && hits < 60;
            if (!prefer) hits = 0;
            for (int i=-1; i<targets.Length; i++)
            {
                if (i<0 && !prefer) continue;
                string host = i<0 ? lastHost : targets[i];
                if (i>=0 && prefer && host==lastHost) continue;
                for (int j=0; j<2; j++)
                {
                    bool tcp = (i<0 && lastTcp) ^ (j==1);
                    double ms = probe(host,tcp);
                    if (ms<0) continue;
                    lastMode=mode; lastHost=host; lastTcp=tcp; hits++;
                    Source=(tcp ? "TCP " : "ICMP ")+host;
                    return ms;
                }
            }
            lastHost=null; Source="";
            return -1;
        }

        static double Probe(string host, bool tcp, int timeout)
        {
            try
            {
                if (!tcp)
                {
                    using (var p=new Ping())
                    {
                        var reply=p.Send(host,timeout);
                        return reply.Status==IPStatus.Success ? reply.RoundtripTime : -1;
                    }
                }
                using(var c=new TcpClient())
                {
                    var sw=Stopwatch.StartNew();
                    var ar=c.BeginConnect(host,443,null,null);
                    using (var wait=ar.AsyncWaitHandle)
                    {
                        if (!wait.WaitOne(timeout)) return -1;
                        c.EndConnect(ar);
                        return sw.Elapsed.TotalMilliseconds;
                    }
                }
            }
            catch(Exception) { return -1; }
        }
        public static string IcmpTest(string mode)
        {
            string host=Targets(mode)[0];
            return host+" icmp="+Probe(host,false,1000)+"ms";
        }
    }
}
