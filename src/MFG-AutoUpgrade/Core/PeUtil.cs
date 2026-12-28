using System;
using System.Diagnostics;
using System.IO;

namespace MFG.AutoUpgrade.Core
{
    public static class PeUtil
    {
        public static bool HasMzHeader(string path)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var reader = new BinaryReader(stream))
                {
                    if (stream.Length < 2) return false;
                    return reader.ReadUInt16() == 0x5A4D;
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool TryReadMachine(string path, out ushort machine)
        {
            machine = 0;
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var reader = new BinaryReader(stream))
                {
                    if (stream.Length < 0x40 || reader.ReadUInt16() != 0x5A4D) return false;
                    stream.Position = 0x3C;
                    var offset = reader.ReadInt32();
                    if (offset < 0x40 || offset > stream.Length - 6) return false;
                    stream.Position = offset;
                    if (reader.ReadUInt32() != 0x00004550) return false;
                    machine = reader.ReadUInt16();
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Checks for a 64-bit (AMD64 / x64) PE image: MZ header, PE signature and machine 0x8664.</summary>
        public static bool IsValidPe64(string path)
        {
            ushort machine;
            if (!TryReadMachine(path, out machine)) return false;
            return machine == 0x8664;
        }

        public static string GetVersionString(string path)
        {
            try
            {
                if (!File.Exists(path)) return "";
                var info = FileVersionInfo.GetVersionInfo(path);
                if (info == null) return "";
                if (!string.IsNullOrWhiteSpace(info.ProductVersion)) return info.ProductVersion.Trim();
                if (!string.IsNullOrWhiteSpace(info.FileVersion)) return info.FileVersion.Trim();
                return "";
            }
            catch
            {
                return "";
            }
        }
    }
}
