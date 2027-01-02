using System;
using System.Collections.Generic;

namespace MFG.AutoUpgrade.Core
{
    /// <summary>
    /// Finds installed components that have a newer release on a scanned target.
    /// Only installed components are updated; uninstalled, manual and unlisted versions are left alone.
    /// </summary>
    public static class BatchUpdatePlanner
    {
        public static List<string> InstalledTags(TargetScan scan, string componentKey)
        {
            var tags = new List<string>();
            if (scan == null) return tags;
            if (componentKey == ComponentKeys.MfgUnlocker)
            {
                if (scan.MfgInstallations.Count != 1) return tags;
                var mfg = scan.MfgInstallations[0];
                if (mfg.Versioned && !string.IsNullOrEmpty(mfg.Tag)) tags.Add(mfg.Tag);
                return tags;
            }
            if (componentKey == ComponentKeys.OptiCompanion)
            {
                if (scan.Binary != null && scan.Binary.Kind == "companion" && !string.IsNullOrEmpty(scan.Binary.CompanionTag)) tags.Add(scan.Binary.CompanionTag);
                return tags;
            }
            foreach (var p in scan.ProvidersOf(componentKey))
            {
                if (!string.IsNullOrEmpty(p.Tag)) tags.Add(p.Tag);
            }
            return tags;
        }

        public static ReleaseInfo LatestRelease(string componentKey, IDictionary<string, List<ReleaseInfo>> releases)
        {
            if (releases == null) return null;
            List<ReleaseInfo> list;
            if (!releases.TryGetValue(componentKey, out list) || list == null) return null;
            var filtered = ComponentCatalog.FilterReleases(componentKey, list);
            return filtered.Count > 0 ? filtered[0] : null;
        }

        public static bool HasUpdate(TargetScan scan, string componentKey, IDictionary<string, List<ReleaseInfo>> releases, out ReleaseInfo latest)
        {
            latest = null;
            var newest = LatestRelease(componentKey, releases);
            if (newest == null) return false;
            var tags = InstalledTags(scan, componentKey);
            if (tags.Count == 0) return false;
            List<ReleaseInfo> list;
            if (!releases.TryGetValue(componentKey, out list) || list == null) return false;
            var filtered = ComponentCatalog.FilterReleases(componentKey, list);
            bool hasKnown = false;
            bool needsUpdate = false;
            foreach (var tag in tags)
            {
                bool known = false;
                foreach (var rel in filtered)
                {
                    if (string.Equals(rel.Tag, tag, StringComparison.OrdinalIgnoreCase)) { known = true; break; }
                }
                if (!known) continue;
                hasKnown = true;
                if (!string.Equals(tag, newest.Tag, StringComparison.OrdinalIgnoreCase)) needsUpdate = true;
            }
            if (!hasKnown || !needsUpdate) return false;
            latest = newest;
            return true;
        }

        /// <summary>Builds install requests for every installed component that has a newer release.</summary>
        public static List<InstallRequest> BuildRequests(TargetScan scan, IDictionary<string, List<ReleaseInfo>> releases, IList<string> droppedComponents = null)
        {
            var requests = new List<InstallRequest>();
            if (scan == null || releases == null) return requests;
            foreach (var def in ComponentCatalog.All)
            {
                ReleaseInfo latest;
                if (!HasUpdate(scan, def.Key, releases, out latest)) continue;
                var sel = ComponentCatalog.SelectAsset(def.Key, latest);
                if (!sel.Ok)
                {
                    if (droppedComponents != null) droppedComponents.Add(def.Key);
                    continue;
                }
                requests.Add(new InstallRequest
                {
                    ComponentKey = def.Key,
                    Release = latest,
                    Asset = sel.Asset,
                    Tag = sel.Tag,
                    TargetFileName = sel.FileName
                });
            }
            return requests;
        }
    }
}
