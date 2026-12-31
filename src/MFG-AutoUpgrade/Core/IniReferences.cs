using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MFG.AutoUpgrade.Core
{
    public class IniPluginRename
    {
        public string OldName = "";
        public string NewName = "";
    }

    /// <summary>Updates plugin name references in OptiScaler.ini after old plugin versions were replaced.</summary>
    public static class OptiScalerIniReferences
    {
        public static bool UpdatePluginReferences(string iniPath, IList<IniPluginRename> renames, AppLogger log)
        {
            if (string.IsNullOrEmpty(iniPath) || !File.Exists(iniPath) || renames == null || renames.Count == 0) return false;
            try
            {
                var raw = File.ReadAllBytes(iniPath);
                Encoding encoding = new UTF8Encoding(false);
                int offset = 0;
                if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
                {
                    encoding = new UTF8Encoding(true);
                    offset = 3;
                }
                else if (raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE)
                {
                    encoding = Encoding.Unicode;
                    offset = 2;
                }
                else if (raw.Length >= 2 && raw[0] == 0xFE && raw[1] == 0xFF)
                {
                    encoding = Encoding.BigEndianUnicode;
                    offset = 2;
                }

                var text = encoding.GetString(raw, offset, raw.Length - offset);
                var changed = false;
                var applied = new List<string>();
                foreach (var rename in renames)
                {
                    if (rename == null) continue;
                    if (string.IsNullOrEmpty(rename.OldName) || string.IsNullOrEmpty(rename.NewName)) continue;
                    if (string.Equals(rename.OldName, rename.NewName, StringComparison.OrdinalIgnoreCase)) continue;
                    int count = 0;
                    var updated = ReplaceToken(text, rename.OldName, rename.NewName, out count);
                    if (count <= 0) continue;
                    text = updated;
                    changed = true;
                    applied.Add(rename.OldName + " -> " + rename.NewName);
                }
                if (!changed) return false;

                var temp = iniPath + ".tmp-" + Guid.NewGuid().ToString("N");
                try
                {
                    File.WriteAllText(temp, text, encoding);
                    FileSystemUtil.AtomicReplace(temp, iniPath);
                }
                finally
                {
                    try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                }
                if (log != null) log.Info("Updated OptiScaler.ini plugin references: " + string.Join("; ", applied.ToArray()));
                return true;
            }
            catch (Exception ex)
            {
                if (log != null) log.Warn("OptiScaler.ini reference update skipped: " + ex.Message);
                return false;
            }
        }

        static bool IsTokenChar(char c)
        {
            return char.IsLetterOrDigit(c) || c == '_' || c == '-';
        }

        static string ReplaceToken(string text, string oldToken, string newToken, out int count)
        {
            count = 0;
            var sb = new StringBuilder(text.Length);
            int pos = 0;
            while (pos < text.Length)
            {
                int idx = text.IndexOf(oldToken, pos, StringComparison.OrdinalIgnoreCase);
                if (idx < 0)
                {
                    sb.Append(text, pos, text.Length - pos);
                    break;
                }
                bool leftOk = idx == 0 || !IsTokenChar(text[idx - 1]);
                int end = idx + oldToken.Length;
                bool rightOk = end >= text.Length || !IsTokenChar(text[end]);
                if (!leftOk || !rightOk)
                {
                    sb.Append(text, pos, idx - pos + 1);
                    pos = idx + 1;
                    continue;
                }
                sb.Append(text, pos, idx - pos);
                sb.Append(newToken);
                count++;
                pos = end;
            }
            return sb.ToString();
        }
    }
}
