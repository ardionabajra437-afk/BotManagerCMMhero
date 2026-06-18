using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace CSharpAppLauncher
{
    /// <summary>
    /// Logger terpusat — menulis ke file dengan auto-capture nama method caller.
    /// Log: %LOCALAPPDATA%\BotManager\app.log
    /// Otomatis trim jika > 5 MB setiap kali nulis.
    /// </summary>
    public static class AppLogger
    {
        private static readonly string LogDir;
        private static readonly string LogPath;
        private static readonly object _lock = new();

        /// <summary>Counter untuk auto-trim periodik (setiap 100 writes).</summary>
        private static int _writeCount;

        static AppLogger()
        {
            LogDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "BotManager");
            try { Directory.CreateDirectory(LogDir); } catch { }
            LogPath = Path.Combine(LogDir, "app.log");
        }

        /// <summary>Write an info message. Caller method auto-captured.</summary>
        public static void Info(string msg, [CallerMemberName] string caller = "")
        {
            Write($"[INFO] [{caller}] {msg}");
        }

        /// <summary>Write a warning. Caller method auto-captured.</summary>
        public static void Warn(string msg, [CallerMemberName] string caller = "")
        {
            Write($"[WARN] [{caller}] {msg}");
        }

        /// <summary>
        /// Log exception with auto-captured caller name.
        /// Gunakan: AppLogger.Error(ex); — method name otomatis terdeteksi.
        /// </summary>
        public static void Error(Exception? ex = null, [CallerMemberName] string caller = "")
        {
            if (ex != null)
                Write($"[ERROR] [{caller}] {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            else
                Write($"[ERROR] [{caller}] (no exception)");
        }

        /// <summary>Write a raw line to the log file (thread-safe + auto-trim).</summary>
        private static void Write(string msg)
        {
            try
            {
                lock (_lock)
                {
                    File.AppendAllText(LogPath,
                        $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {msg}\n");

                    // Auto-trim setiap 100 writes
                    _writeCount++;
                    if (_writeCount >= 100)
                    {
                        _writeCount = 0;
                        TrimNow();
                    }
                }
            }
            catch
            {
                // Nothing we can do if logging itself fails
            }
        }

        /// <summary>
        /// Truncate log file if it exceeds 5 MB.
        /// Otomatis dijalankan setiap 100 writes.
        /// </summary>
        private static void TrimNow()
        {
            try
            {
                var fi = new FileInfo(LogPath);
                if (fi.Exists && fi.Length > 5 * 1024 * 1024) // 5 MB
                {
                    string content = File.ReadAllText(LogPath);
                    if (content.Length > 10000)
                        content = content.Substring(content.Length - 10000);
                    File.WriteAllText(LogPath, content);
                }
            }
            catch { }
        }

        /// <summary>
        /// Manual trim — panggil jika perlu (jarang diperlukan karena auto-trim aktif).
        /// </summary>
        public static void TrimIfNeeded()
        {
            lock (_lock) { TrimNow(); }
        }
    }
}
