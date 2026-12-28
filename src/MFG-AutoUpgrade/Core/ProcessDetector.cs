using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace MFG.AutoUpgrade.Core
{
    public static class ProcessDetector
    {
        /// <summary>Returns the executable paths of running processes located under the given root directory.</summary>
        public static List<string> FindProcessesUnder(string rootDir)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(rootDir)) return result;
            Process[] processes;
            try { processes = Process.GetProcesses(); }
            catch { return result; }
            foreach (var process in processes)
            {
                try
                {
                    var path = process.MainModule != null ? process.MainModule.FileName : null;
                    if (!string.IsNullOrEmpty(path) && IsPathUnder(rootDir, path))
                    {
                        if (!result.Contains(path)) result.Add(path);
                    }
                }
                catch
                {
                    // Protected/system processes cannot be inspected; skip them.
                }
                finally
                {
                    try { process.Dispose(); } catch { }
                }
            }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        public static bool IsPathUnder(string rootDir, string filePath)
        {
            if (string.IsNullOrWhiteSpace(rootDir) || string.IsNullOrWhiteSpace(filePath)) return false;
            try
            {
                var root = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, '/', '\\');
                var file = Path.GetFullPath(filePath);
                if (string.Equals(root, file, StringComparison.OrdinalIgnoreCase)) return false;
                var prefix = root + Path.DirectorySeparatorChar;
                return file.Length > prefix.Length && file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static bool IsGameRunning(string rootDir)
        {
            return FindProcessesUnder(rootDir).Count > 0;
        }
    }
}
