using System;
using System.IO;
using System.Text;

namespace MFG.AutoUpgrade.Core
{
    public class AppLogger
    {
        readonly string _path;
        readonly object _gate = new object();

        public AppLogger(string dataDir)
        {
            _path = Path.Combine(dataDir, "logs", "app.log");
        }

        public string FilePath { get { return _path; } }

        public void Info(string message) { Write("INFO", message); }
        public void Warn(string message) { Write("WARN", message); }

        public void Error(string message, Exception ex)
        {
            if (ex == null) Write("ERROR", message);
            else Write("ERROR", message + " | " + ex.GetType().Name + ": " + ex.Message);
        }

        void Write(string level, string message)
        {
            try
            {
                lock (_gate)
                {
                    var dir = Path.GetDirectoryName(_path);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    var line = string.Format("{0:yyyy-MM-dd HH:mm:ss} [{1}] {2}\r\n", DateTime.Now, level, message ?? string.Empty);
                    File.AppendAllText(_path, line, new UTF8Encoding(false));
                }
            }
            catch
            {
                // Logging must never take the application down.
            }
        }
    }

    public class AppPaths
    {
        public string ExeDir { get; private set; }
        public string DataDir { get; private set; }
        public bool UsedFallback { get; private set; }

        public string SettingsFile { get { return Path.Combine(DataDir, "settings.json"); } }
        public string StateFile { get { return Path.Combine(DataDir, "state.json"); } }
        public string OfficialDir { get { return Path.Combine(DataDir, "official"); } }
        public string ReleaseCacheDir { get { return Path.Combine(DataDir, "cache", "releases"); } }
        public string DownloadCacheDir { get { return Path.Combine(DataDir, "cache", "downloads"); } }
        public string LogsDir { get { return Path.Combine(DataDir, "logs"); } }

        public static AppPaths Resolve(string exeDir, string localAppData)
        {
            var fullExeDir = Path.GetFullPath(exeDir);
            var primary = Path.Combine(fullExeDir, "data");
            if (CanUseDataDir(primary))
            {
                return new AppPaths { ExeDir = fullExeDir, DataDir = primary, UsedFallback = false };
            }
            var fallback = Path.Combine(Path.Combine(localAppData, "MFG-AutoUpgrade"), "data");
            try { Directory.CreateDirectory(fallback); } catch { }
            return new AppPaths { ExeDir = fullExeDir, DataDir = fallback, UsedFallback = true };
        }

        static bool CanUseDataDir(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                var probe = Path.Combine(dir, ".write-test-" + Guid.NewGuid().ToString("N"));
                File.WriteAllBytes(probe, new byte[] { 0 });
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
