using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace DeskHud
{
    class HudConfig
    {
        public int X = int.MinValue;
        public int Y = int.MinValue;
        public double Opacity = 0.96;
        public string Theme = "dark";
        public bool Compact = false;
        public bool FocusMode = true;
        public int BatteryLevel = -1;
        public string BatteryAt = "";
        public string PingHost = "1.1.1.1";
        public bool MetricsLog = true;
        public int MetricsHours = 72;
        public int MetricsIntervalSec = 5;
        public string TodosPath = "";

        public static string FilePath
        {
            get { return Path.Combine(Program.AppDir, "hud-config.json"); }
        }

        public static string DefaultTodosPath()
        {
            try
            {
                return Path.Combine(Program.AppDir, "todos.json");
            }
            catch
            {
                return "todos.json";
            }
        }

        public static HudConfig Load()
        {
            var c = new HudConfig();
            c.TodosPath = DefaultTodosPath();

            try
            {
                if (!File.Exists(FilePath)) return c;
                var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(
                    File.ReadAllText(FilePath, Encoding.UTF8));
                if (d == null) return c;

                object v;
                if (d.TryGetValue("x", out v) && v != null) c.X = Convert.ToInt32(v);
                if (d.TryGetValue("y", out v) && v != null) c.Y = Convert.ToInt32(v);
                if (d.TryGetValue("opacity", out v) && v != null) c.Opacity = Convert.ToDouble(v);
                if (d.TryGetValue("theme", out v) && v != null)
                {
                    string t = Convert.ToString(v);
                    if (t == "light" || t == "dark") c.Theme = t;
                }
                if (d.TryGetValue("compact", out v) && v != null) c.Compact = Convert.ToBoolean(v);
                if (d.TryGetValue("focusMode", out v) && v != null) c.FocusMode = Convert.ToBoolean(v);
                if (d.TryGetValue("batteryLevel", out v) && v != null) c.BatteryLevel = Convert.ToInt32(v);
                if (d.TryGetValue("batteryAt", out v) && v != null) c.BatteryAt = Convert.ToString(v);
                if (d.TryGetValue("pingHost", out v) && v != null)
                {
                    string p = Convert.ToString(v);
                    if (!string.IsNullOrEmpty(p)) c.PingHost = p;
                }
                if (d.TryGetValue("metricsLog", out v) && v != null) c.MetricsLog = Convert.ToBoolean(v);
                if (d.TryGetValue("metricsHours", out v) && v != null) c.MetricsHours = Convert.ToInt32(v);
                if (d.TryGetValue("metricsIntervalSec", out v) && v != null) c.MetricsIntervalSec = Convert.ToInt32(v);
                if (d.TryGetValue("todosPath", out v) && v != null)
                {
                    string p = Convert.ToString(v);
                    if (!string.IsNullOrEmpty(p)) c.TodosPath = p;
                }
            }
            catch (Exception ex)
            {
                Program.Log("config load: " + ex.Message);
            }
            return c;
        }

        public void Save()
        {
            try
            {
                var d = new Dictionary<string, object>();
                d["x"] = X;
                d["y"] = Y;
                d["opacity"] = Math.Round(Opacity, 2);
                d["theme"] = Theme;
                d["compact"] = Compact;
                d["focusMode"] = FocusMode;
                d["batteryLevel"] = BatteryLevel;
                d["batteryAt"] = BatteryAt;
                d["pingHost"] = PingHost;
                d["metricsLog"] = MetricsLog;
                d["metricsHours"] = MetricsHours;
                d["metricsIntervalSec"] = MetricsIntervalSec;
                d["todosPath"] = TodosPath;
                string json = new JavaScriptSerializer().Serialize(d);
                File.WriteAllText(FilePath, json, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Program.Log("config save: " + ex.Message);
            }
        }
    }
}
