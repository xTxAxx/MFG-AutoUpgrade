using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace MFG.AutoUpgrade.Core
{
    public class ReleaseCacheEntry
    {
        public DateTimeOffset FetchedAt;
        public List<ReleaseInfo> Releases = new List<ReleaseInfo>();
    }

    public static class ReleaseCache
    {
        public static string CachePath(string releaseCacheDir, string owner, string repo)
        {
            return Path.Combine(releaseCacheDir, owner + "__" + repo + ".json");
        }

        public static ReleaseCacheEntry Load(string releaseCacheDir, string owner, string repo, AppLogger log)
        {
            var path = CachePath(releaseCacheDir, owner, repo);
            if (!File.Exists(path)) return null;
            try
            {
                var obj = Json.AsObject(Json.Parse(File.ReadAllText(path, Encoding.UTF8)));
                if (obj == null) return null;
                var entry = new ReleaseCacheEntry();
                DateTimeOffset fetched;
                if (DateTimeOffset.TryParse(Json.GetString(obj, "fetchedAt"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out fetched))
                    entry.FetchedAt = fetched;
                var arr = Json.AsArray(obj.ContainsKey("releases") ? obj["releases"] : null);
                if (arr != null)
                {
                    foreach (var item in arr)
                    {
                        var rel = FromCacheObject(Json.AsObject(item));
                        if (rel != null) entry.Releases.Add(rel);
                    }
                }
                entry.Releases.Sort(ComponentCatalog.CompareNewestFirst);
                return entry;
            }
            catch (Exception ex)
            {
                if (log != null) log.Warn("Failed to read release cache " + path + ": " + ex.Message);
                return null;
            }
        }

        public static void Save(string releaseCacheDir, string owner, string repo, IEnumerable<ReleaseInfo> releases, AppLogger log)
        {
            try
            {
                var arr = new List<object>();
                if (releases != null)
                {
                    foreach (var rel in releases)
                    {
                        if (rel == null) continue;
                        var assets = new List<object>();
                        foreach (var asset in rel.Assets)
                        {
                            if (asset == null) continue;
                            assets.Add(new Dictionary<string, object>
                            {
                                { "name", asset.Name },
                                { "browser_download_url", asset.BrowserDownloadUrl },
                                { "url", asset.ApiUrl },
                                { "digest", asset.Digest },
                                { "size", asset.Size }
                            });
                        }
                        arr.Add(new Dictionary<string, object>
                        {
                            { "tag_name", rel.Tag },
                            { "prerelease", rel.Prerelease },
                            { "draft", rel.Draft },
                            { "published_at", rel.PublishedAt.ToString("o", CultureInfo.InvariantCulture) },
                            { "html_url", rel.HtmlUrl },
                            { "assets", assets }
                        });
                    }
                }
                var root = new Dictionary<string, object>
                {
                    { "fetchedAt", DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture) },
                    { "releases", arr }
                };
                var path = CachePath(releaseCacheDir, owner, repo);
                Directory.CreateDirectory(releaseCacheDir);
                FileSystemUtil.WriteAllTextAtomic(path, Json.Serialize(root));
            }
            catch (Exception ex)
            {
                if (log != null) log.Warn("Failed to write release cache: " + ex.Message);
            }
        }

        /// <summary>Parses a GitHub release API object (live or cached). Drafts are skipped. Prereleases are kept.</summary>
        public static ReleaseInfo FromGitHubObject(Dictionary<string, object> obj)
        {
            if (obj == null) return null;
            if (Json.GetBool(obj, "draft", false)) return null;
            var rel = new ReleaseInfo();
            rel.Tag = Json.GetString(obj, "tag_name") ?? "";
            rel.Prerelease = Json.GetBool(obj, "prerelease", false);
            rel.Draft = false;
            rel.HtmlUrl = Json.GetString(obj, "html_url") ?? "";
            DateTimeOffset date;
            var published = Json.GetString(obj, "published_at");
            var created = Json.GetString(obj, "created_at");
            if (DateTimeOffset.TryParse(published, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out date)) rel.PublishedAt = date;
            else if (DateTimeOffset.TryParse(created, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out date)) rel.PublishedAt = date;
            else rel.PublishedAt = DateTimeOffset.MinValue;
            var assets = Json.AsArray(obj.ContainsKey("assets") ? obj["assets"] : null);
            if (assets != null)
            {
                foreach (var item in assets)
                {
                    var aObj = Json.AsObject(item);
                    if (aObj == null) continue;
                    var digest = "";
                    object digestRaw;
                    if (aObj.TryGetValue("digest", out digestRaw) && digestRaw != null)
                    {
                        var digestStr = digestRaw as string;
                        if (digestStr != null)
                        {
                            digest = digestStr;
                        }
                        else
                        {
                            // Some API versions embed digest as { "algorithm": "sha256", "value": "..." }; accept both forms.
                            var dObj = digestRaw as Dictionary<string, object>;
                            if (dObj != null)
                            {
                                var alg = Json.GetString(dObj, "algorithm") ?? "sha256";
                                var val = Json.GetString(dObj, "value");
                                if (!string.IsNullOrEmpty(val)) digest = alg + ":" + val;
                            }
                        }
                    }
                    rel.Assets.Add(new ReleaseAsset
                    {
                        Name = Json.GetString(aObj, "name") ?? "",
                        BrowserDownloadUrl = Json.GetString(aObj, "browser_download_url") ?? "",
                        ApiUrl = Json.GetString(aObj, "url") ?? "",
                        Digest = digest,
                        Size = Json.GetLong(aObj, "size", 0)
                    });
                }
            }
            return rel;
        }

        static ReleaseInfo FromCacheObject(Dictionary<string, object> obj)
        {
            if (obj == null) return null;
            var rel = new ReleaseInfo();
            rel.Tag = Json.GetString(obj, "tag_name") ?? "";
            rel.Prerelease = Json.GetBool(obj, "prerelease", false);
            rel.Draft = false;
            rel.HtmlUrl = Json.GetString(obj, "html_url") ?? "";
            DateTimeOffset date;
            if (DateTimeOffset.TryParse(Json.GetString(obj, "published_at"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out date))
                rel.PublishedAt = date;
            var assets = Json.AsArray(obj.ContainsKey("assets") ? obj["assets"] : null);
            if (assets != null)
            {
                foreach (var item in assets)
                {
                    var aObj = Json.AsObject(item);
                    if (aObj == null) continue;
                    rel.Assets.Add(new ReleaseAsset
                    {
                        Name = Json.GetString(aObj, "name") ?? "",
                        BrowserDownloadUrl = Json.GetString(aObj, "browser_download_url") ?? "",
                        ApiUrl = Json.GetString(aObj, "url") ?? "",
                        Digest = Json.GetString(aObj, "digest") ?? "",
                        Size = Json.GetLong(aObj, "size", 0)
                    });
                }
            }
            return rel;
        }
    }
}
