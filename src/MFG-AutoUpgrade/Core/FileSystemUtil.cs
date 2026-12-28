using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace MFG.AutoUpgrade.Core
{
    /// <summary>File helpers shared by Core logic: atomic writes, hashing, safe path checks, directory deletion.</summary>
    public static class FileSystemUtil
    {
        public static string Sha256File(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(stream);
                return ToHex(hash);
            }
        }

        public static string Sha256Bytes(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                return ToHex(sha.ComputeHash(data));
            }
        }

        public static string ToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++) sb.Append(bytes[i].ToString("x2"));
            return sb.ToString();
        }

        public static bool IsSafeFileName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (name == "." || name == "..") return false;
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
            if (name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0 || name.IndexOf(':') >= 0) return false;
            if (name[0] == ' ' || name[name.Length - 1] == ' ' || name[name.Length - 1] == '.') return false;
            return true;
        }

        public static string SanitizeSegment(string value)
        {
            if (string.IsNullOrEmpty(value)) return "_";
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c == ':' || c == '/' || c == '\\' || c == '*' || c == '?' || c == '"' || c == '<' || c == '>' || c == '|' || c < 32 || Array.IndexOf(invalid, c) >= 0)
                    sb.Append('_');
                else
                    sb.Append(c);
            }
            var result = sb.ToString().Trim().TrimEnd('.');
            if (result.Length == 0 || result == "." || result == "..") result = "_";
            if (result.Length > 80)
            {
                result = result.Substring(0, 72) + "_" + Sha1Short(value);
            }
            return result;
        }

        public static string Sha1Short(string value)
        {
            using (var sha = SHA1.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(value ?? string.Empty));
                var sb = new StringBuilder();
                for (int i = 0; i < 4; i++) sb.Append(bytes[i].ToString("x2"));
                return sb.ToString();
            }
        }

        public static bool IsUnderDirectory(string rootDir, string candidatePath, bool allowEqual)
        {
            if (string.IsNullOrEmpty(rootDir) || string.IsNullOrEmpty(candidatePath)) return false;
            string root, candidate;
            try
            {
                root = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                candidate = Path.GetFullPath(candidatePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch
            {
                return false;
            }
            if (string.Equals(root, candidate, StringComparison.OrdinalIgnoreCase)) return allowEqual;
            var prefix = root + Path.DirectorySeparatorChar;
            return candidate.Length > prefix.Length && candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        public static void AtomicReplace(string tempPath, string finalPath)
        {
            var dir = Path.GetDirectoryName(finalPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (File.Exists(finalPath))
            {
                try
                {
                    File.Replace(tempPath, finalPath, null);
                    return;
                }
                catch
                {
                    // Fall through to copy + delete when Replace is not supported (e.g. some network shares).
                }
                File.Copy(tempPath, finalPath, true);
                try { File.Delete(tempPath); } catch { }
                return;
            }
            File.Move(tempPath, finalPath);
        }

        public static void CopyFileAtomic(string sourcePath, string destinationPath)
        {
            var dir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var temp = destinationPath + ".stage-" + Guid.NewGuid().ToString("N");
            try
            {
                File.Copy(sourcePath, temp, true);
                AtomicReplace(temp, destinationPath);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }

        public static void WriteAllTextAtomic(string path, string text)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                AtomicReplace(temp, path);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }

        /// <summary>Checks whether a directory (or its nearest existing ancestor) can be written to. Does not leave files behind.</summary>
        public static bool CanWriteDirectory(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try
            {
                var current = Path.GetFullPath(dir);
                while (!string.IsNullOrEmpty(current) && !Directory.Exists(current))
                {
                    if (File.Exists(current)) return false;
                    var parent = Path.GetDirectoryName(current);
                    if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.OrdinalIgnoreCase)) return false;
                    current = parent;
                }
                if (string.IsNullOrEmpty(current) || !Directory.Exists(current)) return false;
                var probe = Path.Combine(current, ".mfg-write-test-" + Guid.NewGuid().ToString("N"));
                File.WriteAllBytes(probe, new byte[] { 0 });
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Recursive delete that never traverses reparse points (junctions / symlinks).</summary>
        public static void DeleteDirectory(string path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
            try
            {
                var attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                {
                    Directory.Delete(path, false);
                    return;
                }
            }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { throw; }

            foreach (var file in Directory.GetFiles(path))
            {
                var attrs = File.GetAttributes(file);
                if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(file, attrs & ~FileAttributes.ReadOnly);
                File.Delete(file);
            }
            foreach (var sub in Directory.GetDirectories(path))
            {
                DeleteDirectory(sub);
            }
            Directory.Delete(path, false);
        }

        public static void ClearDirectoryContents(string dir)
        {
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.GetFiles(dir)) File.Delete(file);
            foreach (var sub in Directory.GetDirectories(dir)) DeleteDirectory(sub);
        }

        public static IList<string> SafeEnumerateFiles(string dir, string pattern)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return new List<string>();
            try { return new List<string>(Directory.GetFiles(dir, pattern, SearchOption.TopDirectoryOnly)); }
            catch { return new List<string>(); }
        }

        public static IList<string> SafeEnumerateDirectories(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return new List<string>();
            try { return new List<string>(Directory.GetDirectories(dir, "*", SearchOption.TopDirectoryOnly)); }
            catch { return new List<string>(); }
        }

        public static bool IsReparsePoint(string path)
        {
            try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
            catch { return false; }
        }
    }
}
