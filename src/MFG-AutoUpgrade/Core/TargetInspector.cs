using System;
using System.Collections.Generic;
using System.IO;

namespace MFG.AutoUpgrade.Core
{
    public class MfgInstallInfo
    {
        public string FileName = "";
        public string FullPath = "";
        public string Tag;
        public bool Versioned;
        public string PeVersion = "";
        public bool? TagListed;
    }

    public class ProviderInstallInfo
    {
        public string FolderName = "";
        public string FullPath = "";
        public string ComponentKey;
        public string Tag;
        public bool KnownPattern;
        public bool HasDll;
        public bool Incomplete { get { return KnownPattern && !HasDll; } }
        public bool Manual { get { return !KnownPattern && HasDll; } }
    }

    public class BinaryInfo
    {
        public string Path = "";
        public string Kind = "missing"; // missing | official | companion | unknown
        public string CompanionTag;
        public string Sha256 = "";
        public string PeVersion = "";
    }

    public class TargetScan
    {
        public List<MfgInstallInfo> MfgInstallations = new List<MfgInstallInfo>();
        public List<ProviderInstallInfo> Providers = new List<ProviderInstallInfo>();
        public BinaryInfo Binary = new BinaryInfo();
        public bool HasMultipleMfg { get { return MfgInstallations.Count > 1; } }

        public List<ProviderInstallInfo> ProvidersOf(string componentKey)
        {
            var list = new List<ProviderInstallInfo>();
            foreach (var p in Providers)
            {
                if (string.Equals(p.ComponentKey, componentKey, StringComparison.OrdinalIgnoreCase)) list.Add(p);
            }
            return list;
        }

        public List<ProviderInstallInfo> ManualProviders()
        {
            var list = new List<ProviderInstallInfo>();
            foreach (var p in Providers) if (p.Manual) list.Add(p);
            return list;
        }
    }

    public static class TargetInspector
    {
        class OfficialHashEntry
        {
            public DateTime LastWriteUtc;
            public HashSet<string> Hashes;
        }

        static readonly object OfficialHashGate = new object();
        static readonly Dictionary<string, OfficialHashEntry> OfficialHashCache = new Dictionary<string, OfficialHashEntry>(StringComparer.OrdinalIgnoreCase);

        static bool IsHex(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            for (int i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            }
            return true;
        }

        /// <summary>Reads SHA256SUMS.txt from the RedOtter folder and collects hashes of the bundled official OptiScaler.dll.</summary>
        static HashSet<string> LoadOfficialBinaryHashes(string redOtterDir)
        {
            if (string.IsNullOrWhiteSpace(redOtterDir)) return null;
            try
            {
                var manifest = Path.Combine(redOtterDir, "SHA256SUMS.txt");
                if (!File.Exists(manifest)) return null;
                var writeUtc = File.GetLastWriteTimeUtc(manifest);
                lock (OfficialHashGate)
                {
                    OfficialHashEntry cached;
                    if (OfficialHashCache.TryGetValue(manifest, out cached) && cached.LastWriteUtc == writeUtc) return cached.Hashes;
                }
                var hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var raw in File.ReadAllLines(manifest))
                {
                    var line = raw.Trim();
                    if (line.Length < 66) continue;
                    var hash = line.Substring(0, 64).Trim().ToLowerInvariant();
                    if (!IsHex(hash)) continue;
                    var rest = line.Substring(64).TrimStart();
                    if (rest.StartsWith("*", StringComparison.Ordinal)) rest = rest.Substring(1);
                    rest = rest.Replace('\\', '/').TrimStart('.', '/');
                    if (string.Equals(rest, "OptiScaler.dll", StringComparison.OrdinalIgnoreCase)) hashes.Add(hash);
                }
                lock (OfficialHashGate)
                {
                    OfficialHashCache[manifest] = new OfficialHashEntry { LastWriteUtc = writeUtc, Hashes = hashes };
                }
                return hashes;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Read-only scan of a target: plugin folder, custom provider folder and the OptiScaler binary.</summary>
        public static TargetScan Scan(InstallTarget target, StateData state, IDictionary<string, List<ReleaseInfo>> releases, string dataDir = null, string redOtterDir = null)
        {
            var scan = new TargetScan();
            if (target == null) return scan;

            // 1) MFG Unlocker ASI files in pluginDir (top level only)
            var pluginDir = target.PluginDir;
            foreach (var file in FileSystemUtil.SafeEnumerateFiles(pluginDir, "*.asi"))
            {
                var name = Path.GetFileName(file);
                if (!ComponentNaming.IsMfgAsiFileName(name)) continue;
                var info = new MfgInstallInfo { FileName = name, FullPath = file };
                string tag;
                if (ComponentNaming.TryParseMfgTag(name, out tag))
                {
                    info.Versioned = true;
                    info.Tag = tag;
                    List<ReleaseInfo> rels;
                    if (releases != null && releases.TryGetValue(ComponentKeys.MfgUnlocker, out rels) && rels != null && rels.Count > 0)
                    {
                        info.TagListed = false;
                        foreach (var rel in rels)
                        {
                            if (string.Equals(rel.Tag, tag, StringComparison.OrdinalIgnoreCase)) { info.TagListed = true; break; }
                        }
                    }
                }
                info.PeVersion = PeUtil.GetVersionString(file);
                scan.MfgInstallations.Add(info);
            }
            scan.MfgInstallations.Sort(delegate(MfgInstallInfo a, MfgInstallInfo b) { return string.Compare(a.FileName, b.FileName, StringComparison.OrdinalIgnoreCase); });

            // 2) custom providers in customDir (direct child folders)
            var folderMetadata = BuildFolderMetadata(releases);
            var customDir = target.CustomDir;
            foreach (var dir in FileSystemUtil.SafeEnumerateDirectories(customDir))
            {
                if (FileSystemUtil.IsReparsePoint(dir)) continue;
                var folderName = Path.GetFileName(dir);
                var hasDll = ComponentNaming.FolderContainsProviderDll(dir);
                var parsed = ComponentNaming.ParseProviderFolder(folderName);
                var provider = new ProviderInstallInfo { FolderName = folderName, FullPath = dir, HasDll = hasDll };
                FolderMeta meta;
                if (folderMetadata != null && folderMetadata.TryGetValue(folderName, out meta))
                {
                    provider.ComponentKey = meta.ComponentKey;
                    provider.Tag = meta.Tag;
                    provider.KnownPattern = true;
                }
                else if (parsed.KnownPattern)
                {
                    provider.ComponentKey = parsed.ComponentKey;
                    provider.Tag = parsed.Tag;
                    provider.KnownPattern = true;
                }
                if (!provider.KnownPattern && !hasDll) continue; // unrelated custom provider folder
                scan.Providers.Add(provider);
            }
            scan.Providers.Sort(delegate(ProviderInstallInfo a, ProviderInstallInfo b) { return string.Compare(a.FolderName, b.FolderName, StringComparison.OrdinalIgnoreCase); });

            // 3) OptiScaler binary
            var stateKey = target.Kind == "redotter" ? TargetResolver.RedOtterKey(target.Root) : target.Key;
            scan.Binary = InspectBinary(target, state, releases, stateKey, dataDir, redOtterDir);
            return scan;
        }

        class FolderMeta { public string ComponentKey; public string Tag; }

        static Dictionary<string, FolderMeta> BuildFolderMetadata(IDictionary<string, List<ReleaseInfo>> releases)
        {
            if (releases == null) return null;
            var map = new Dictionary<string, FolderMeta>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in ComponentKeys.Plugins)
            {
                List<ReleaseInfo> list;
                if (!releases.TryGetValue(key, out list) || list == null) continue;
                foreach (var rel in list)
                {
                    var sel = ComponentCatalog.SelectAsset(key, rel);
                    if (!sel.Ok || string.IsNullOrEmpty(sel.FolderName)) continue;
                    if (!map.ContainsKey(sel.FolderName))
                    {
                        map[sel.FolderName] = new FolderMeta { ComponentKey = key, Tag = sel.Tag };
                    }
                }
            }
            return map;
        }

        public static BinaryInfo InspectBinary(InstallTarget target, StateData state, IDictionary<string, List<ReleaseInfo>> releases, string stateKey, string dataDir = null, string redOtterDir = null)
        {
            var info = new BinaryInfo();
            var path = target != null ? target.OptiBinaryPath : null;
            info.Path = path ?? "";
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                info.Kind = "missing";
                return info;
            }
            info.Sha256 = FileSystemUtil.Sha256File(path);
            info.PeVersion = PeUtil.GetVersionString(path);

            // Known companion builds: release asset digests (live/cached metadata) and state records.
            var companions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            List<ReleaseInfo> compReleases;
            if (releases != null && releases.TryGetValue(ComponentKeys.OptiCompanion, out compReleases) && compReleases != null)
            {
                foreach (var rel in compReleases)
                {
                    if (!ComponentCatalog.IsCompanionTag(rel.Tag)) continue;
                    var sel = ComponentCatalog.SelectAsset(ComponentKeys.OptiCompanion, rel);
                    if (sel.Ok && sel.Asset.Sha256Hex.Length > 0) companions[sel.Tag] = sel.Asset.Sha256Hex;
                }
            }
            if (state != null)
            {
                foreach (var pair in state.KnownCompanionDigests)
                {
                    if (!string.IsNullOrEmpty(pair.Value) && !companions.ContainsKey(pair.Key)) companions[pair.Key] = pair.Value;
                }
                var record = state.FindTarget(stateKey);
                if (record != null)
                {
                    ComponentRecord comp;
                    if (record.Components != null && record.Components.TryGetValue(ComponentKeys.OptiCompanion, out comp) && comp != null && !string.IsNullOrEmpty(comp.Sha256))
                    {
                        if (!companions.ContainsKey(comp.Tag ?? "")) companions[comp.Tag ?? ""] = comp.Sha256;
                    }
                }
            }
            foreach (var pair in companions)
            {
                if (string.Equals(pair.Value, info.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    info.Kind = "companion";
                    info.CompanionTag = pair.Key;
                    return info;
                }
            }

            // Official snapshot recorded for this target.
            var targetRecord = state != null ? state.FindTarget(stateKey) : null;
            if (targetRecord != null && targetRecord.OfficialSnapshot != null
                && string.Equals(targetRecord.OfficialSnapshot.Sha256, info.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                info.Kind = "official";
                return info;
            }
            // For the RedOtter folder the snapshot content itself also identifies the official binary.
            if (target != null && target.Kind == "redotter" && !string.IsNullOrEmpty(dataDir))
            {
                try
                {
                    var snap = Path.Combine(Path.Combine(Path.Combine(Path.Combine(dataDir, "official"), "redotter"), info.Sha256), "OptiScaler.dll");
                    if (File.Exists(snap))
                    {
                        info.Kind = "official";
                        return info;
                    }
                }
                catch { }
            }
            // Recognize the official binary shipped with RedOtter via its SHA256SUMS.txt (works for both RedOtter and game copies).
            var officialDir = !string.IsNullOrWhiteSpace(redOtterDir) ? redOtterDir : (target != null && target.Kind == "redotter" ? target.Root : null);
            var officialHashes = LoadOfficialBinaryHashes(officialDir);
            if (officialHashes != null && officialHashes.Contains(info.Sha256))
            {
                info.Kind = "official";
                return info;
            }
            info.Kind = "unknown";
            return info;
        }
    }
}
