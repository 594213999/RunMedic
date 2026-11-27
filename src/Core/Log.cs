using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RunMedic.Core
{
    public enum LogLevel { Info, Ok, Warn, Error, Step }

    public sealed class LogEntry
    {
        public DateTime Time { get; set; }
        public LogLevel Level { get; set; }
        public string Text { get; set; }
    }

    /// <summary>
    /// 线程安全的日志中枢：内存队列（供 UI 渲染）+ 磁盘滚动文件。
    /// 位置：%ProgramData%\RunMedic\logs\yyyy-MM-dd.log，失败则退回 %TEMP%。
    /// </summary>
    public static class Log
    {
        private static readonly object Gate = new object();
        private static readonly List<LogEntry> Buffer = new List<LogEntry>();
        private static string _logDir;
        private static bool _diskEnabled = true;

        /// <summary>UI 订阅此事件刷新日志面板。回调可能在后台线程触发，UI 侧需自行封送。</summary>
        public static event Action<LogEntry> Written;

        public static string LogDirectory
        {
            get
            {
                if (_logDir != null) return _logDir;
                try
                {
                    var root = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                    _logDir = Path.Combine(root, "RunMedic", "logs");
                    Directory.CreateDirectory(_logDir);
                    // 验证真的可写（ProgramData 在受限账户下可能只给读）
                    var probe = Path.Combine(_logDir, ".w");
                    File.WriteAllText(probe, "1");
                    File.Delete(probe);
                }
                catch
                {
                    _logDir = Path.Combine(Path.GetTempPath(), "RunMedic-logs");
                    try { Directory.CreateDirectory(_logDir); } catch { _diskEnabled = false; }
                }
                return _logDir;
            }
        }

        public static void Write(LogLevel level, string text)
        {
            var e = new LogEntry { Time = DateTime.Now, Level = level, Text = text ?? string.Empty };
            lock (Gate)
            {
                Buffer.Add(e);
                if (Buffer.Count > 20000) Buffer.RemoveRange(0, 5000);
            }
            if (_diskEnabled) AppendToDisk(e);
            var h = Written;
            if (h != null)
            {
                try { h(e); } catch { /* 日志自身的异常绝不可外抛 */ }
            }
        }

        public static void Info(string t) { Write(LogLevel.Info, t); }
        public static void Ok(string t) { Write(LogLevel.Ok, t); }
        public static void Warn(string t) { Write(LogLevel.Warn, t); }
        public static void Error(string t) { Write(LogLevel.Error, t); }
        public static void Step(string t) { Write(LogLevel.Step, t); }

        public static LogEntry[] Snapshot()
        {
            lock (Gate) { return Buffer.ToArray(); }
        }

        private static void AppendToDisk(LogEntry e)
        {
            try
            {
                var path = Path.Combine(LogDirectory, e.Time.ToString("yyyy-MM-dd") + ".log");
                var line = string.Format("{0:HH:mm:ss.fff} [{1,-5}] {2}{3}",
                    e.Time, e.Level.ToString().ToUpperInvariant(), e.Text, Environment.NewLine);
                lock (Gate) { File.AppendAllText(path, line, Encoding.UTF8); }
            }
            catch
            {
                _diskEnabled = false;
            }
        }
    }
}
