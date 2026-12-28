using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace MFG.AutoUpgrade.Core
{
    public static class ComponentKeys
    {
        public const string MfgUnlocker = "mfg-unlocker";
        public const string DlssgToXefg = "dlssg-to-xefg";
        public const string XefgAco = "xefg-aco";
        public const string OptiCompanion = "opti-companion";

        public static readonly string[] Plugins = { MfgUnlocker, DlssgToXefg, XefgAco };
        public static readonly string[] All = { MfgUnlocker, DlssgToXefg, XefgAco, OptiCompanion };
    }

    public class ComponentDefinition
    {
        public string Key;
        public string DisplayName;
        public string Owner;
        public string Repo;
        public bool IsCompanion;
    }

    public class ReleaseAsset
    {
        public string Name = "";
        public string BrowserDownloadUrl = "";
        public string ApiUrl = "";
        public string Digest = "";
        public long Size;

        public string Sha256Hex
        {
            get
            {
                var d = (Digest ?? "").Trim();
                if (d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) return d.Substring(7).ToLowerInvariant();
                return "";
            }
        }
    }

    public class ReleaseInfo
    {
        public string Tag = "";
        public bool Prerelease;
        public bool Draft;
        public DateTimeOffset PublishedAt;
        public string HtmlUrl = "";
        public List<ReleaseAsset> Assets = new List<ReleaseAsset>();
    }

    public static class ComponentCatalog
    {
        public static readonly ComponentDefinition MfgUnlocker = new ComponentDefinition
        {
            Key = ComponentKeys.MfgUnlocker, DisplayName = "MFG Unlocker", Owner = "dashdogy", Repo = "MFG-Unlocker", IsCompanion = false
        };
        public static readonly ComponentDefinition DlssgToXefg = new ComponentDefinition
        {
            Key = ComponentKeys.DlssgToXefg, DisplayName = "dlssg-to-xefg", Owner = "FakeMichau", Repo = "dlssg-to-xefg", IsCompanion = false
        };
        public static readonly ComponentDefinition XefgAco = new ComponentDefinition
        {
            Key = ComponentKeys.XefgAco, DisplayName = "XeFG Native ACO", Owner = "Overclockers", Repo = "XeFG-Native-ACO", IsCompanion = false
        };
        public static readonly ComponentDefinition OptiCompanion = new ComponentDefinition
        {
            Key = ComponentKeys.OptiCompanion, DisplayName = "OptiScaler", Owner = "dashdogy", Repo = "OptiScaler", IsCompanion = true
        };

        public static readonly ComponentDefinition[] All = { MfgUnlocker, DlssgToXefg, XefgAco, OptiCompanion };

        public static ComponentDefinition Get(string key)
        {
            for (int i = 0; i < All.Length; i++) if (string.Equals(All[i].Key, key, StringComparison.OrdinalIgnoreCase)) return All[i];
            return null;
        }

        public static bool IsCompanionTag(string tag)
        {
            return !string.IsNullOrEmpty(tag) && tag.StartsWith("mfgunlocker-v", StringComparison.OrdinalIgnoreCase);
        }

        public static List<ReleaseInfo> FilterReleases(string componentKey, IEnumerable<ReleaseInfo> releases)
        {
            var list = new List<ReleaseInfo>();
            if (releases == null) return list;
            foreach (var r in releases)
            {
                if (r == null || r.Draft) continue;
                if (componentKey == ComponentKeys.OptiCompanion && !IsCompanionTag(r.Tag)) continue;
                list.Add(r);
            }
            list.Sort(CompareNewestFirst);
            return list;
        }

        public static int CompareNewestFirst(ReleaseInfo a, ReleaseInfo b)
        {
            var cmp = b.PublishedAt.CompareTo(a.PublishedAt);
            if (cmp != 0) return cmp;
            return string.Compare(b.Tag, a.Tag, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Picks the installable asset and derived target name for a release.</summary>
        public static AssetSelection SelectAsset(string componentKey, ReleaseInfo release)
        {
            var result = new AssetSelection { Release = release, Tag = release != null ? release.Tag : "" };
            if (release == null)
            {
                result.ErrorKey = "error.asset.missingRelease";
                return result;
            }
            var tag = (release.Tag ?? "").Trim();
            if (!FileSystemUtil.IsSafeFileName(tag))
            {
                result.ErrorKey = "error.asset.unsafeName";
                result.ErrorDetail = tag;
                return result;
            }
            if (componentKey == ComponentKeys.MfgUnlocker)
            {
                var preferred = "MFGUnlocker-" + tag + ".zip";
                ReleaseAsset asset = FindAsset(release, preferred);
                if (asset == null) asset = FirstZip(release, true);
                if (asset == null)
                {
                    result.ErrorKey = "error.asset.noZip";
                    return result;
                }
                if (!FileSystemUtil.IsSafeFileName(asset.Name))
                {
                    result.ErrorKey = "error.asset.unsafeName";
                    result.ErrorDetail = asset.Name;
                    return result;
                }
                result.Asset = asset;
                result.Tag = tag;
                result.FileName = "MFGUnlocker-" + tag + ".asi";
                return result;
            }
            if (componentKey == ComponentKeys.DlssgToXefg)
            {
                string preferred = null;
                if (tag.StartsWith("build-", StringComparison.OrdinalIgnoreCase))
                {
                    var n = tag.Substring("build-".Length);
                    if (n.Length > 0) preferred = "dlssg-to-xefg-" + n + ".zip";
                }
                ReleaseAsset asset = preferred != null ? FindAsset(release, preferred) : null;
                if (asset == null) asset = FirstZip(release, true);
                if (asset == null)
                {
                    result.ErrorKey = "error.asset.noZip";
                    return result;
                }
                if (!FileSystemUtil.IsSafeFileName(asset.Name))
                {
                    result.ErrorKey = "error.asset.unsafeName";
                    result.ErrorDetail = asset.Name;
                    return result;
                }
                var folder = AssetBase(asset.Name) + "-by-FakeMichau";
                if (!FileSystemUtil.IsSafeFileName(folder))
                {
                    result.ErrorKey = "error.asset.unsafeName";
                    result.ErrorDetail = folder;
                    return result;
                }
                result.Asset = asset;
                result.Tag = tag;
                result.FolderName = folder;
                result.FileName = folder;
                return result;
            }
            if (componentKey == ComponentKeys.XefgAco)
            {
                var preferred = new List<string> { "XeFG-ACO-" + tag + "-x64.zip", "dlssg-to-xefg-aco-unified-x64.zip" };
                ReleaseAsset asset = null;
                for (int i = 0; i < preferred.Count && asset == null; i++) asset = FindAsset(release, preferred[i]);
                if (asset == null)
                {
                    foreach (var candidate in release.Assets)
                    {
                        if (candidate == null || !IsZip(candidate.Name)) continue;
                        if (candidate.Name.IndexOf("-rollback-", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        asset = candidate;
                        break;
                    }
                }
                if (asset == null)
                {
                    result.ErrorKey = "error.asset.noZip";
                    return result;
                }
                if (!FileSystemUtil.IsSafeFileName(asset.Name) || !FileSystemUtil.IsSafeFileName(AssetBase(asset.Name)))
                {
                    result.ErrorKey = "error.asset.unsafeName";
                    result.ErrorDetail = asset.Name;
                    return result;
                }
                var folder = AssetBase(asset.Name) + "-by-Overclockers";
                if (!FileSystemUtil.IsSafeFileName(folder))
                {
                    result.ErrorKey = "error.asset.unsafeName";
                    result.ErrorDetail = folder;
                    return result;
                }
                result.Asset = asset;
                result.Tag = tag;
                result.FolderName = folder;
                result.FileName = folder;
                return result;
            }
            if (componentKey == ComponentKeys.OptiCompanion)
            {
                if (!IsCompanionTag(tag))
                {
                    result.ErrorKey = "error.companion.notCompanionRelease";
                    return result;
                }
                var asset = FindAsset(release, "OptiScaler.dll");
                if (asset == null)
                {
                    result.ErrorKey = "error.companion.noAsset";
                    return result;
                }
                result.Asset = asset;
                result.Tag = tag;
                result.FileName = "OptiScaler.dll";
                return result;
            }
            result.ErrorKey = "error.asset.unknownComponent";
            return result;
        }

        static string AssetBase(string assetName)
        {
            var name = assetName ?? "";
            if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return name.Substring(0, name.Length - 4);
            return name;
        }

        static bool IsZip(string name)
        {
            return !string.IsNullOrEmpty(name) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        }

        static ReleaseAsset FindAsset(ReleaseInfo release, string name)
        {
            if (release == null || release.Assets == null) return null;
            foreach (var asset in release.Assets)
            {
                if (asset != null && string.Equals(asset.Name, name, StringComparison.OrdinalIgnoreCase)) return asset;
            }
            return null;
        }

        static ReleaseAsset FirstZip(ReleaseInfo release, bool skipRollback)
        {
            if (release == null || release.Assets == null) return null;
            foreach (var asset in release.Assets)
            {
                if (asset == null || !IsZip(asset.Name)) continue;
                if (skipRollback && asset.Name.IndexOf("-rollback-", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                return asset;
            }
            return null;
        }
    }

    public class AssetSelection
    {
        public ReleaseInfo Release;
        public ReleaseAsset Asset;
        public string Tag = "";
        public string FileName = "";
        public string FolderName = "";
        public string ErrorKey;
        public string ErrorDetail;

        public bool Ok { get { return ErrorKey == null && Asset != null; } }
    }

    public class ProviderNameInfo
    {
        public string ComponentKey;
        public string Tag;
        public bool KnownPattern;
    }

    public static class ComponentNaming
    {
        static readonly Regex MfgVersioned = new Regex(@"^MFGUnlocker-(.+)\.asi$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        static readonly Regex FakeMichauFolder = new Regex(@"^dlssg-to-xefg-(\d+)-by-FakeMichau$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        static readonly Regex OverclockersFolder = new Regex(@"^XeFG-ACO-(.+)-x64-by-Overclockers$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        const string UnifiedOverclockersFolder = "dlssg-to-xefg-aco-unified-x64-by-Overclockers";
        public const string ProviderDllRelativePath = "dlssg\\dlssg_to_xefg_intel_is_better.dll";
        public const string ProviderDllFileName = "dlssg_to_xefg_intel_is_better.dll";

        public static bool IsMfgAsiFileName(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return false;
            return fileName.StartsWith("MFGUnlocker", StringComparison.OrdinalIgnoreCase)
                && fileName.EndsWith(".asi", StringComparison.OrdinalIgnoreCase);
        }

        public static bool TryParseMfgTag(string fileName, out string tag)
        {
            tag = null;
            if (string.IsNullOrEmpty(fileName)) return false;
            var m = MfgVersioned.Match(fileName);
            if (!m.Success) return false;
            tag = m.Groups[1].Value;
            return tag.Length > 0;
        }

        public static ProviderNameInfo ParseProviderFolder(string folderName)
        {
            var info = new ProviderNameInfo();
            if (string.IsNullOrEmpty(folderName)) return info;
            var fake = FakeMichauFolder.Match(folderName);
            if (fake.Success)
            {
                info.ComponentKey = ComponentKeys.DlssgToXefg;
                info.Tag = "build-" + fake.Groups[1].Value;
                info.KnownPattern = true;
                return info;
            }
            if (string.Equals(folderName, UnifiedOverclockersFolder, StringComparison.OrdinalIgnoreCase))
            {
                info.ComponentKey = ComponentKeys.XefgAco;
                info.Tag = "v4-preview";
                info.KnownPattern = true;
                return info;
            }
            var over = OverclockersFolder.Match(folderName);
            if (over.Success)
            {
                info.ComponentKey = ComponentKeys.XefgAco;
                info.Tag = over.Groups[1].Value;
                info.KnownPattern = true;
                return info;
            }
            return info;
        }

        public static bool FolderContainsProviderDll(string folderPath)
        {
            if (string.IsNullOrEmpty(folderPath) || !Directory.Exists(folderPath)) return false;
            return File.Exists(Path.Combine(Path.Combine(folderPath, "dlssg"), ProviderDllFileName));
        }
    }
}
