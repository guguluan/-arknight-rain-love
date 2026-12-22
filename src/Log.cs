// Log.cs —— 极简文件日志。winexe 没有控制台，出问题只能靠它。
using System;
using System.IO;
using System.Text;

namespace AkRain
{
    public static class Log
    {
        static readonly object _lock = new object();
        static string _path;

        public static void Init(string dir)
        {
            _path = Path.Combine(dir, "ak-rain.log");
            try
            {
                if (File.Exists(_path) && new FileInfo(_path).Length > 2 * 1024 * 1024)
                    File.Delete(_path);
            }
            catch { }
        }

        public static string Path_ { get { return _path; } }

        public static void Write(string msg)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg;
            lock (_lock)
            {
                try { File.AppendAllText(_path, line + Environment.NewLine, Encoding.UTF8); } catch { }
            }
            try { Console.WriteLine(line); } catch { }
        }

        public static void Error(string where, Exception ex)
        {
            Write("[ERROR] " + where + " : " + (ex == null ? "null" : ex.ToString()));
        }
    }
}
