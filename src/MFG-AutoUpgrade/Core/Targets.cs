using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MFG.AutoUpgrade.Core
{
    public class RedOtterValidation
    {
        public string Dir = "";
        public bool Valid;
        public List<string> MissingItems = new List<string>();

        public string MissingSummary { get { return string.Join(", ", MissingItems.ToArray()); } }
    }

    public static class RedOtterValidator
    {
        public static readonly string[] RequiredFiles = { "RedOtter.exe", "Setup.ps1", "OptiScaler.dll" };

        public static RedOtterValidation Validate(string dir)
        {
            var result = new RedOtterValidation();
            if (string.IsNullOrWhiteSpace(dir))
            {
                result.MissingItems.Add("RedOtter.exe");
                return result;
            }
            try { result.Dir = Path.GetFullPath(dir.Trim()); }
            catch { result.MissingItems.Add("RedOtter.exe"); return result; }
            if (!Directory.Exists(result.Dir))
            {
                for (int i = 0; i < RequiredFiles.Length; i++) result.MissingItems.Add(RequiredFiles[i]);
                return result;
            }
            for (int i = 0; i < RequiredFiles.Length; i++)
            {
                if (!File.Exists(Path.Combine(result.Dir, RequiredFiles[i]))) result.MissingItems.Add(RequiredFiles[i]);
            }
            result.Valid = result.MissingItems.Count == 0;
            return result;
        }

        public static bool IsRedOtterExePath(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return false;
            if (!string.Equals(Path.GetFileName(filePath.Trim()), "RedOtter.exe", StringComparison.OrdinalIgnoreCase)) return false;
            return File.Exists(filePath);
        }
    }

    public class GameEntry
    {
        public string Id = "";
        public string Name = "";
        public string RootPath = "";
        public string ExePath = "";
        public string Source = "";
        public bool? LibraryInstalled;
        public string InternalKey = "";
        public string CoverPath = "";
        public string CustomCoverPath = "";
    }

    public class LibraryResult
    {
        public bool Loaded;
        public List<GameEntry> Games = new List<GameEntry>();
        public string ErrorKey;
        public string ErrorDetail;
        public string Path = "";
    }

    public static class LibraryReader
    {
        public static string DefaultLibraryPath(string localAppData)
        {
            return Path.Combine(Path.Combine(Path.Combine(localAppData, "OptScalerNR"), "Launcher"), "library.json");
        }

        public static string ComputeGameKey(GameEntry game)
        {
            if (game == null) return "unknown";
            if (!string.IsNullOrEmpty(game.Id)) return game.Id.Trim();
            var basis = !string.IsNullOrEmpty(game.RootPath) ? game.RootPath : (game.Name ?? "");
            return "path-" + FileSystemUtil.Sha1Short(basis);
        }

        public static LibraryResult Load(string path)
        {
            var result = new LibraryResult { Path = path ?? "" };
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                result.ErrorKey = "error.library.missing";
                return result;
            }
            try
            {
                var text = File.ReadAllText(path, Encoding.UTF8);
                var root = Json.AsObject(Json.Parse(text));
                if (root == null)
                {
                    result.ErrorKey = "error.library.invalid";
                    return result;
                }
                var arr = Json.AsArray(root.ContainsKey("Games") ? root["Games"] : null);
                if (arr == null)
                {
                    result.ErrorKey = "error.library.invalid";
                    return result;
                }
                var index = 0;
                foreach (var item in arr)
                {
                    index++;
                    var obj = Json.AsObject(item);
                    if (obj == null) continue;
                    var game = new GameEntry();
                    game.Id = (Json.GetString(obj, "id") ?? "").Trim();
                    game.Name = (Json.GetString(obj, "name") ?? "").Trim();
                    game.Source = (Json.GetString(obj, "source") ?? "").Trim();
                    game.CoverPath = (Json.GetString(obj, "cover") ?? "").Trim();
                    game.CustomCoverPath = (Json.GetString(obj, "customCover") ?? "").Trim();
                    var rootField = (Json.GetString(obj, "root") ?? "").Trim();
                    game.ExePath = (Json.GetString(obj, "exe") ?? "").Trim();
                    game.LibraryInstalled = Json.GetNullableBool(obj, "installed");
                    if (rootField.Length > 0)
                    {
                        game.RootPath = rootField;
                    }
                    else if (game.ExePath.Length > 0)
                    {
                        try { game.RootPath = Path.GetDirectoryName(game.ExePath) ?? ""; }
                        catch { game.RootPath = ""; }
                    }
                    if (game.RootPath.Length > 0)
                    {
                        try { game.RootPath = Path.GetFullPath(game.RootPath); } catch { }
                    }
                    if (game.Id.Length == 0) game.Id = "game:" + index + ":" + FileSystemUtil.Sha1Short(game.RootPath + "|" + game.Name);
                    game.InternalKey = ComputeGameKey(game);
                    result.Games.Add(game);
                }
                result.Loaded = true;
                return result;
            }
            catch (Exception ex)
            {
                result.ErrorKey = "error.library.invalid";
                result.ErrorDetail = ex.Message;
                return result;
            }
        }
    }

    public static class InstallRecord
    {
        public const string RecordFileName = "amd-presr-install.txt";

        public static Dictionary<string, string> Read(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try { return ParseText(File.ReadAllText(path, Encoding.UTF8)); }
            catch { return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); }
        }

        public static Dictionary<string, string> ParseText(string text)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(text)) return dict;
            if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
            var lines = text.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;
                var idx = line.IndexOf('=');
                if (idx <= 0) continue;
                var key = line.Substring(0, idx).Trim().ToLowerInvariant();
                var value = line.Substring(idx + 1).Trim();
                if (key.Length > 0) dict[key] = value;
            }
            return dict;
        }

        public static string Get(Dictionary<string, string> record, string key)
        {
            if (record == null) return "";
            string value;
            return record.TryGetValue(key, out value) ? (value ?? "") : "";
        }
    }

    public class InstallTarget
    {
        public string Kind = ""; // "redotter" | "game"
        public string Key = "";
        public string Root = "";
        public string PluginDir = "";
        public string CustomDir = "";
        public string OptiBinaryPath;
        public string ProxyName;
        public string GameId = "";
        public string GameName = "";
        public string GameSource = "";
    }

    public class GameResolution
    {
        public GameEntry Game;
        public string GameRoot = "";
        public bool RootExists;
        public bool RecordExists;
        public string InstallMode = "";
        public string ProxyName;
        public string PluginDir = "";
        public string CustomDir = "";
        public string OptiBinaryPath;
        public string Status = ""; // missing-root | no-record | inapplicable | installed | incomplete
        public bool Eligible;
        public string IneligibleReasonKey;
        public bool PluginDirFromRecord;

        public InstallTarget ToTarget()
        {
            var target = new InstallTarget
            {
                Kind = "game",
                Key = "game:" + (Game != null ? Game.InternalKey : "unknown"),
                Root = GameRoot,
                PluginDir = PluginDir,
                CustomDir = CustomDir,
                OptiBinaryPath = OptiBinaryPath,
                ProxyName = ProxyName,
                GameId = Game != null ? Game.Id : "",
                GameName = Game != null ? Game.Name : "",
                GameSource = Game != null ? Game.Source : ""
            };
            return target;
        }
    }

    public static class TargetResolver
    {
        public static InstallTarget ResolveRedOtter(string dir)
        {
            var full = Path.GetFullPath(dir);
            return new InstallTarget
            {
                Kind = "redotter",
                Key = RedOtterKey(full),
                Root = full,
                PluginDir = Path.Combine(Path.Combine(full, "OptiScaler"), "plugins"),
                CustomDir = Path.Combine(Path.Combine(full, "OptiScaler"), "custom"),
                OptiBinaryPath = Path.Combine(full, "OptiScaler.dll")
            };
        }

        public static string RedOtterKey(string dir)
        {
            string full;
            try { full = Path.GetFullPath(dir); } catch { full = dir ?? ""; }
            return "redotter:" + full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();
        }

        public static GameResolution ResolveGame(GameEntry game)
        {
            var res = new GameResolution();
            res.Game = game;
            if (game == null)
            {
                res.Status = "missing-root";
                res.IneligibleReasonKey = "reason.pathMissing";
                return res;
            }
            var rootRaw = game.RootPath;
            if (string.IsNullOrWhiteSpace(rootRaw)) rootRaw = game.ExePath;
            if (string.IsNullOrWhiteSpace(rootRaw))
            {
                res.Status = "missing-root";
                res.IneligibleReasonKey = "reason.pathMissing";
                return res;
            }
            try { res.GameRoot = Path.GetFullPath(rootRaw); }
            catch
            {
                res.Status = "missing-root";
                res.IneligibleReasonKey = "reason.pathMissing";
                return res;
            }
            res.PluginDir = Path.Combine(res.GameRoot, "OptiScaler", "plugins");
            res.CustomDir = Path.Combine(res.GameRoot, "OptiScaler", "custom");
            if (!Directory.Exists(res.GameRoot))
            {
                res.Status = "missing-root";
                res.RootExists = false;
                res.IneligibleReasonKey = "reason.pathMissing";
                return res;
            }
            res.RootExists = true;
            var recordPath = Path.Combine(res.GameRoot, InstallRecord.RecordFileName);
            if (!File.Exists(recordPath) && !string.IsNullOrWhiteSpace(game.ExePath))
            {
                // Some games (for example Unreal titles) keep the executable and the RedOtter install record in a subfolder of the library root.
                try
                {
                    var exeDir = Path.GetDirectoryName(Path.GetFullPath(game.ExePath));
                    if (!string.IsNullOrEmpty(exeDir) && Directory.Exists(exeDir)
                        && !string.Equals(exeDir, res.GameRoot, StringComparison.OrdinalIgnoreCase)
                        && File.Exists(Path.Combine(exeDir, InstallRecord.RecordFileName)))
                    {
                        res.GameRoot = exeDir;
                        res.PluginDir = Path.Combine(res.GameRoot, "OptiScaler", "plugins");
                        res.CustomDir = Path.Combine(res.GameRoot, "OptiScaler", "custom");
                        recordPath = Path.Combine(res.GameRoot, InstallRecord.RecordFileName);
                    }
                }
                catch { }
            }
            if (!File.Exists(recordPath))
            {
                res.Status = "no-record";
                res.IneligibleReasonKey = "reason.notInstalled";
                return res;
            }
            res.RecordExists = true;
            var record = InstallRecord.Read(recordPath);
            res.InstallMode = (InstallRecord.Get(record, "installMode") ?? "").Trim();
            if (!string.Equals(res.InstallMode, "optiscaler", StringComparison.OrdinalIgnoreCase))
            {
                res.Status = "inapplicable";
                res.IneligibleReasonKey = "reason.inapplicable";
                return res;
            }

            // proxy= is only a file name inside the game root; invalid values only disable companion OptiScaler handling.
            var proxyRaw = (InstallRecord.Get(record, "proxy") ?? "").Trim();
            if (proxyRaw.Length > 0)
            {
                string proxyName;
                try { proxyName = Path.GetFileName(proxyRaw); }
                catch { proxyName = ""; }
                if (FileSystemUtil.IsSafeFileName(proxyName))
                {
                    res.ProxyName = proxyName;
                    res.OptiBinaryPath = Path.Combine(res.GameRoot, proxyName);
                }
            }

            // pluginDir= from the install record; must stay inside the game root, otherwise fall back to the default layout.
            var pluginDirRaw = (InstallRecord.Get(record, "pluginDir") ?? "").Trim();
            if (pluginDirRaw.Length > 0)
            {
                try
                {
                    var combined = Path.IsPathRooted(pluginDirRaw) ? pluginDirRaw : Path.Combine(res.GameRoot, pluginDirRaw);
                    var candidate = Path.GetFullPath(combined);
                    if (FileSystemUtil.IsUnderDirectory(res.GameRoot, candidate, false) && !File.Exists(candidate))
                    {
                        res.PluginDir = candidate;
                        res.PluginDirFromRecord = true;
                    }
                }
                catch { }
            }

            if (res.ProxyName == null || res.OptiBinaryPath == null || !File.Exists(res.OptiBinaryPath))
            {
                res.Status = "incomplete";
            }
            else
            {
                res.Status = "installed";
            }
            res.Eligible = true;
            return res;
        }
    }
}
