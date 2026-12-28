using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace MFG.AutoUpgrade.Core
{
    public class ZipSafetyException : Exception
    {
        public string Key { get; private set; }
        public ZipSafetyException(string key, string message) : base(message) { Key = key; }
    }

    public class ZipEntryItem
    {
        public ZipArchiveEntry Entry;
        public string RelativePath;
    }

    public static class ZipUtil
    {
        public const long MaxTotalBytes = 200L * 1024 * 1024;
        public const long MaxEntryBytes = 200L * 1024 * 1024;
        public const int MaxEntries = 2000;

        /// <summary>Validates an entry name against path traversal and returns a normalized relative path using '/'.</summary>
        public static string ValidateEntryName(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) throw new ZipSafetyException("error.zip.unsafePath", "Empty entry name");
            var p = fullName.Replace('\\', '/');
            if (p.IndexOf('\0') >= 0) throw new ZipSafetyException("error.zip.unsafePath", fullName);
            if (p.StartsWith("/", StringComparison.Ordinal)) throw new ZipSafetyException("error.zip.unsafePath", fullName);
            if (p.IndexOf(':') >= 0) throw new ZipSafetyException("error.zip.unsafePath", fullName);
            var parts = p.Split('/');
            var clean = new List<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                var part = parts[i];
                if (part.Length == 0 || part == ".") continue;
                if (part == "..") throw new ZipSafetyException("error.zip.unsafePath", fullName);
                clean.Add(part);
            }
            if (clean.Count == 0) throw new ZipSafetyException("error.zip.unsafePath", fullName);
            return string.Join("/", clean.ToArray());
        }

        public static bool IsDirectoryEntry(ZipArchiveEntry entry)
        {
            var name = entry.FullName;
            return string.IsNullOrEmpty(entry.Name) || name.EndsWith("/", StringComparison.Ordinal) || name.EndsWith("\\", StringComparison.Ordinal);
        }

        /// <summary>Lists all file entries after validating every entry name and the archive size limits.</summary>
        public static List<ZipEntryItem> ReadSafeEntries(ZipArchive archive)
        {
            var items = new List<ZipEntryItem>();
            long total = 0;
            int count = 0;
            foreach (var entry in archive.Entries)
            {
                count++;
                if (count > MaxEntries) throw new ZipSafetyException("error.zip.tooLarge", "Too many archive entries");
                ValidateEntryName(entry.FullName);
                if (IsDirectoryEntry(entry)) continue;
                var len = entry.Length;
                if (len > MaxEntryBytes) throw new ZipSafetyException("error.zip.tooLarge", entry.FullName);
                total += len;
                if (total > MaxTotalBytes) throw new ZipSafetyException("error.zip.tooLarge", entry.FullName);
                items.Add(new ZipEntryItem { Entry = entry, RelativePath = ValidateEntryName(entry.FullName) });
            }
            return items;
        }

        public static void ExtractEntry(ZipArchiveEntry entry, string destinationPath, ref long totalBytes)
        {
            if (entry.Length > MaxEntryBytes) throw new ZipSafetyException("error.zip.tooLarge", entry.FullName);
            var dir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (var input = entry.Open())
            using (var output = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[81920];
                long written = 0;
                while (true)
                {
                    var read = input.Read(buffer, 0, buffer.Length);
                    if (read <= 0) break;
                    written += read;
                    totalBytes += read;
                    if (written > MaxEntryBytes || totalBytes > MaxTotalBytes)
                        throw new ZipSafetyException("error.zip.tooLarge", entry.FullName);
                    output.Write(buffer, 0, read);
                }
            }
        }

        public static void ExtractToRelative(string stageDir, string relativeSlashPath, ZipArchiveEntry entry, ref long totalBytes)
        {
            var relative = relativeSlashPath.Replace('/', Path.DirectorySeparatorChar);
            var dest = Path.GetFullPath(Path.Combine(stageDir, relative));
            var stageFull = Path.GetFullPath(stageDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!dest.StartsWith(stageFull, StringComparison.OrdinalIgnoreCase))
                throw new ZipSafetyException("error.zip.unsafePath", relativeSlashPath);
            ExtractEntry(entry, dest, ref totalBytes);
        }
    }
}
