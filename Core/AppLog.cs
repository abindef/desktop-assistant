using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace DesktopAssistant.Core
{
    /// <summary>
    /// 轻量分级日志，服务于"崩溃后快速定位"。设计约束：
    /// 1. 日志自身永不抛异常——写失败一律吞掉，绝不中断业务；
    /// 2. 同步写 + 每次 Flush，进程被终止时日志不丢；Error/Fatal 额外 Flush(true) 强制落盘；
    /// 3. 只有低频路径调用（阶段切换、状态变更、外部调用、异常），200ms 心跳与逐帧渲染不写；
    /// 4. 上下文由调用方以 key=value 短串传入，不记录配置全文、文件路径等敏感或冗余信息；
    /// 5. 文件设上限并轮转，避免长期运行无限增长。
    ///
    /// 文件：app.log（全级别）、error.log（仅 Error/Fatal，兼容原有查看习惯）。
    /// Debug 默认关闭，启动时传 --log-debug 开启。
    /// </summary>
    public static class AppLog
    {
        private enum Level { Debug, Info, Warn, Error, Fatal }

        private const long MainMaxBytes = 512 * 1024;
        private const long ErrorMaxBytes = 256 * 1024;

        private static readonly object Gate = new object();
        private static readonly string DataDir = ConfigStore.DataDirectory;
        private static readonly string MainPath = Path.Combine(DataDir, "app.log");
        private static readonly string ErrorPath = Path.Combine(DataDir, "error.log");

        private static StreamWriter? _main;
        private static StreamWriter? _error;
        private static long _mainBytes;
        private static long _errorBytes;
        private static bool _debugEnabled;

        /// <summary>由启动时解析 --log-debug 调用一次；默认关闭 Debug。</summary>
        public static void Configure(bool enableDebug) => _debugEnabled = enableDebug;

        /// <summary>每次启动写一条分隔线，便于在追加日志中区分多次运行。</summary>
        public static void SessionStarted(string version, string flags) =>
            Info("App", "===== 会话启动 =====", $"version={version} flags={flags}");

        public static void Debug(string module, string message, string context = "", Exception? ex = null) =>
            Write(Level.Debug, module, message, context, ex);

        public static void Info(string module, string message, string context = "", Exception? ex = null) =>
            Write(Level.Info, module, message, context, ex);

        public static void Warn(string module, string message, string context = "", Exception? ex = null) =>
            Write(Level.Warn, module, message, context, ex);

        public static void Error(string module, string message, string context = "", Exception? ex = null) =>
            Write(Level.Error, module, message, context, ex);

        public static void Fatal(string module, string message, string context = "", Exception? ex = null) =>
            Write(Level.Fatal, module, message, context, ex);

        private static bool Enabled(Level level) => level != Level.Debug || _debugEnabled;

        private static void Write(Level level, string module, string message,
                                  string context, Exception? ex)
        {
            if (!Enabled(level)) return;
            try
            {
                var sb = new StringBuilder(256);
                sb.Append('[').Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
                  .Append("] [").Append(Tag(level)).Append("] [").Append(module).Append("] ").Append(message);
                if (!string.IsNullOrEmpty(context)) sb.Append(" | ").Append(context);
                sb.Append('\n');
                // Exception.ToString() 已含类型、消息、堆栈与内部异常链，无需重复拼装
                if (ex != null) sb.Append(ex).Append('\n');

                var text = sb.ToString();
                var bytes = Encoding.UTF8.GetByteCount(text);

                lock (Gate)
                {
                    EnsureStreams();
                    if (_main != null)
                    {
                        _main.Write(text);
                        _main.Flush();
                        // 错误必须真正落盘：进程被 Kill 或系统崩溃时仍可追溯
                        if (level >= Level.Error) (_main.BaseStream as FileStream)?.Flush(true);
                        _mainBytes += bytes;
                        if (_mainBytes >= MainMaxBytes) RotateMain();
                    }

                    if (level >= Level.Error && _error != null)
                    {
                        _error.Write(text);
                        _error.Flush();
                        (_error.BaseStream as FileStream)?.Flush(true);
                        _errorBytes += bytes;
                        if (_errorBytes >= ErrorMaxBytes) RotateError();
                    }
                }
            }
            catch
            {
                // 日志失败不影响程序运行——这是本类的第一约束
            }
        }

        private static void EnsureStreams()
        {
            if (_main == null)
            {
                Directory.CreateDirectory(DataDir);
                var fs = new FileStream(MainPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                _main = new StreamWriter(fs, new UTF8Encoding(false));
                _mainBytes = fs.Length;
            }
            if (_error == null)
            {
                Directory.CreateDirectory(DataDir);
                var fs = new FileStream(ErrorPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                _error = new StreamWriter(fs, new UTF8Encoding(false));
                _errorBytes = fs.Length;
            }
        }

        private static void RotateMain()
        {
            try
            {
                _main?.Dispose();
                _main = null;
                File.Move(MainPath, Path.Combine(DataDir, "app.1.log"), true);
                _mainBytes = 0;
            }
            catch { /* 轮转失败继续写原文件 */ }
        }

        private static void RotateError()
        {
            try
            {
                _error?.Dispose();
                _error = null;
                File.Move(ErrorPath, Path.Combine(DataDir, "error.1.log"), true);
                _errorBytes = 0;
            }
            catch { /* 轮转失败继续写原文件 */ }
        }

        private static string Tag(Level level) => level switch
        {
            Level.Debug => "DEBUG",
            Level.Info => "INFO ",
            Level.Warn => "WARN ",
            Level.Error => "ERROR",
            Level.Fatal => "FATAL",
            _ => "?????"
        };

        /// <summary>退出前释放文件句柄；不释放也不影响数据，因为每次写入已 Flush。</summary>
        public static void Close()
        {
            try
            {
                lock (Gate)
                {
                    _main?.Dispose();
                    _error?.Dispose();
                    _main = null;
                    _error = null;
                }
            }
            catch { /* 忽略 */ }
        }
    }
}
