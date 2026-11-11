using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace DeskHud
{
    class TodoItem
    {
        public string Title = "";
        public string DueText = "";
        public string Source = "";
        public DateTime? Due;
        public int Num = 9999;
    }

    /// <summary>
    /// 读 todos.json（结构见仓库里的 todos.example.json），取 status=open 的待办按截止日排序。
    /// 只依赖 .NET Framework 自带的 JavaScriptSerializer。
    /// </summary>
    static class TodoStore
    {
        public static List<TodoItem> Load(string path, out int openCount, out string error)
        {
            openCount = 0;
            error = "";
            var list = new List<TodoItem>();

            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    // 没有待办文件是正常状态（面板显示“暂无未完成待办”），不算错误
                    return list;
                }

                string json = File.ReadAllText(path, Encoding.UTF8);
                var root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
                if (root == null) { error = "todos.json 为空"; return list; }

                object itemsObj;
                if (!root.TryGetValue("items", out itemsObj) || itemsObj == null)
                {
                    error = "todos.json 缺少 items";
                    return list;
                }

                var items = itemsObj as IList;
                if (items == null) { error = "todos.json 格式不符"; return list; }

                foreach (object o in items)
                {
                    var it = o as Dictionary<string, object>;
                    if (it == null) continue;

                    if (Str(it, "status") != "open") continue;
                    openCount++;

                    var t = new TodoItem();
                    t.Title = Str(it, "title");
                    t.DueText = Str(it, "dueText");
                    t.Source = Str(it, "source");
                    t.Due = ParseDate(Obj(it, "due"));
                    t.Num = ToInt(Obj(it, "num"), 9999);
                    if (t.Title.Length == 0) t.Title = "(无标题)";
                    list.Add(t);
                }

                list.Sort(delegate(TodoItem a, TodoItem b)
                {
                    if (a.Due.HasValue != b.Due.HasValue) return a.Due.HasValue ? -1 : 1;
                    if (a.Due.HasValue)
                    {
                        int c = a.Due.Value.CompareTo(b.Due.Value);
                        if (c != 0) return c;
                    }
                    return a.Num.CompareTo(b.Num);
                });
            }
            catch (Exception ex)
            {
                error = "待办解析失败：" + ex.Message;
            }
            return list;
        }

        static object Obj(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) ? v : null;
        }

        static string Str(Dictionary<string, object> d, string key)
        {
            object v = Obj(d, key);
            if (v == null) return "";
            if (v is DateTime) return ((DateTime)v).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        static int ToInt(object v, int fallback)
        {
            if (v == null) return fallback;
            try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        static DateTime? ParseDate(object v)
        {
            if (v == null) return null;
            if (v is DateTime) return ((DateTime)v).Date;

            string s = Convert.ToString(v, CultureInfo.InvariantCulture);
            if (string.IsNullOrEmpty(s)) return null;

            DateTime dt;
            if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                return dt.Date;
            return null;
        }
    }
}
