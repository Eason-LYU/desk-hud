using System;
using System.IO;
using System.Text;

namespace DeskHud
{
    /// <summary>
    /// 指标循环录制：按小时一段 CSV，保留最近 N 个文件（默认 72 = 72 小时）。
    /// 每段自带表头，可以直接用 Excel 打开。
    /// </summary>
    static class MetricsLog
    {
        static readonly string Header =
            "ts,cpu,mem,memGb,gpu,vram,gtemp,gpow,netIn,netOut,ping,pingOk,bat";

        public static string Dir
        {
            get { return Path.Combine(Program.AppDir, "logs", "metrics"); }
        }

        public static void Write(string csvLine)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                string path = Path.Combine(Dir, "metrics-" + DateTime.Now.ToString("yyyyMMdd-HH") + ".csv");
                bool isNew = !File.Exists(path);

                using (var sw = new StreamWriter(path, true, new UTF8Encoding(false)))
                {
                    if (isNew) sw.WriteLine(Header);
                    sw.WriteLine(csvLine);
                }
            }
            catch (Exception ex)
            {
                Program.Log("metrics write: " + ex.Message);
            }
        }

        public static void Prune(int keepHours)
        {
            if (keepHours <= 0) return;
            try
            {
                if (!Directory.Exists(Dir)) return;
                string[] files = Directory.GetFiles(Dir, "metrics-*.csv");
                Array.Sort(files, StringComparer.Ordinal);

                int remove = files.Length - keepHours;
                for (int i = 0; i < remove; i++)
                {
                    try { File.Delete(files[i]); }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                Program.Log("metrics prune: " + ex.Message);
            }
        }
    }
}
