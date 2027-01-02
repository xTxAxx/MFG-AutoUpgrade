using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MFG.AutoUpgrade.Core;

namespace MFG.AutoUpgrade.Tests
{
    internal static class Program
    {
        static int _passed;
        static int _failed;
        static readonly List<string> Failures = new List<string>();

        static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            Run("Settings round-trip and corrupt recovery", TestSettings);
            Run("State round-trip and corrupt recovery", TestState);
            Run("RedOtter directory validation", TestRedOtterValidation);
            Run("Library parsing with nulls and missing fields", TestLibrary);
            Run("Install record parsing and game resolution", TestGameResolution);
            Run("Component naming and asset selection", TestNamingAndAssets);
            Run("Target inspection (read-only)", TestTargetInspection);
            Run("Zip safety (zip slip)", TestZipSafety);
            Run("GitHub client: fetch, retry, limit, download, cache", TestGitHubClient);
            Run("Batch update planner (installed outdated components only)", TestBatchUpdatePlanner);
            Run("Installer end-to-end for RedOtter directory + restore", TestInstallerRedOtter);
            Run("Installer keeps unticked manual MFG and provider conflicts", TestOptionalConflictsKept);
            Run("Installer end-to-end for game target + restore", TestInstallerGame);
            Run("Restore unknown binary with optional snapshot", TestRestoreUnknown);
            Run("Process detector path matching", TestProcessDetector);
            Run("OptiScaler.ini plugin reference update", TestIniReferences);
            Run("i18n resource completeness and key usage", TestI18n);

            Console.WriteLine();
            Console.WriteLine("Passed: " + _passed + ", Failed: " + _failed);
            if (_failed > 0)
            {
                Console.WriteLine("Failures:");
                foreach (var f in Failures) Console.WriteLine("  - " + f);
                return 1;
            }
            return 0;
        }

        static void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("PASS  " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                var message = name + ": " + ex.GetType().Name + ": " + ex.Message;
                Failures.Add(message);
                Console.WriteLine("FAIL  " + message);
                Console.WriteLine(ex.StackTrace);
            }
        }

        static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception("Assertion failed: " + message);
        }

        static void AssertEqual<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new Exception("Assertion failed: " + message + " (expected '" + expected + "', got '" + actual + "')");
        }

        static byte[] B(string text) { return Encoding.UTF8.GetBytes(text); }

        static byte[] MakePe(ushort machine, int seed)
        {
            var b = new byte[1024];
            b[0] = 0x4D; b[1] = 0x5A;
            const int peOff = 0x80;
            BitConverter.GetBytes(peOff).CopyTo(b, 0x3C);
            b[peOff] = 0x50; b[peOff + 1] = 0x45; b[peOff + 2] = 0; b[peOff + 3] = 0;
            BitConverter.GetBytes(machine).CopyTo(b, peOff + 4);
            b[500] = (byte)(seed & 0xFF);
            b[501] = (byte)((seed >> 8) & 0xFF);
            b[502] = 0x77;
            return b;
        }

        static void BuildZip(string path, IEnumerable<KeyValuePair<string, byte[]>> entries)
        {
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (var e in entries)
                {
                    var entry = zip.CreateEntry(e.Key);
                    using (var s = entry.Open()) s.Write(e.Value, 0, e.Value.Length);
                }
            }
        }

        static void WriteFile(string path, string content)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, content, new UTF8Encoding(false));
        }

        static void WriteBytes(string path, byte[] content)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllBytes(path, content);
        }

        static void Unused() { }

        // ---------------------------------------------------------------- settings / state

        static void TestSettings()
        {
            var dir = Path.Combine(Path.GetTempPath(), "mfg-test-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var file = Path.Combine(dir, "settings.json");
                var data = new SettingsData
                {
                    Language = "en-US",
                    Theme = "midnight",
                    RedOtterDir = @"C:\RedOtter",
                    LibraryPath = @"D:\lib.json",
                    ProxyMode = "manual",
                    ProxyScope = "download",
                    ManualProxy = "http://127.0.0.1:7890",
                    AutoCheckUpdates = false,
                    HideOpenSourceNotice = true,
                    Window = new WindowPlacement { Left = 10, Top = 20, Width = 1240, Height = 800, Maximized = false }
                };
                SettingsStore.Save(file, data, null);
                var loaded = SettingsStore.Load(file, null);
                AssertEqual("en-US", loaded.Language, "language");
                AssertEqual("midnight", loaded.Theme, "theme");
                AssertEqual(@"C:\RedOtter", loaded.RedOtterDir, "redotter dir");
                AssertEqual("manual", loaded.ProxyMode, "proxy mode");
                AssertEqual("download", loaded.ProxyScope, "proxy scope round-trip");
                Assert(!loaded.AutoCheckUpdates, "auto check updates round-trip");
                Assert(loaded.HideOpenSourceNotice, "hide open-source notice round-trip");
                Assert(loaded.Window != null && loaded.Window.Width == 1240, "window placement");
                Assert(!File.ReadAllBytes(file).Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }), "no BOM");

                File.WriteAllText(file, "{not json");
                var fallback = SettingsStore.Load(file, null);
                AssertEqual("auto", fallback.Language, "corrupt fallback");
                AssertEqual("all", fallback.ProxyScope, "proxy scope defaults to all");
                Assert(fallback.AutoCheckUpdates, "auto check updates defaults to true");
                AssertEqual("all", SettingsStore.NormalizeProxyScope("bogus"), "invalid proxy scope falls back to all");
                Assert(!fallback.HideOpenSourceNotice, "open-source notice shows by default after corrupt fallback");
                Assert(Directory.GetFiles(dir, "settings.json.corrupt-*").Length == 1, "corrupt backup created");

                Assert(SettingsStore.IsValidManualProxy("http://127.0.0.1:7890"), "valid manual proxy");
                Assert(!SettingsStore.IsValidManualProxy("127.0.0.1:7890"), "manual proxy requires scheme");
                AssertEqual(SettingsStore.DefaultManualProxy, SettingsStore.NormalizeManualProxy(""), "default manual proxy");
            }
            finally
            {
                try { FileSystemUtil.DeleteDirectory(dir); } catch { }
            }
        }

        static void TestState()
        {
            var dir = Path.Combine(Path.GetTempPath(), "mfg-test-state-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var file = Path.Combine(dir, "state.json");
                var store = new StateStore(file, null);
                var rec = store.Data.GetOrCreateTarget("redotter:c:\\redotter", "redotter");
                rec.Components[ComponentKeys.MfgUnlocker] = new ComponentRecord { Tag = "v1.8.2", File = "MFGUnlocker-v1.8.2.asi", Sha256 = "abc", InstalledAt = "now" };
                rec.OfficialSnapshot = new SnapshotRecord { RelativePath = "redotter/abc/OptiScaler.dll", Sha256 = "abc" };
                store.Data.KnownCompanionDigests["mfgunlocker-v1.8.2"] = "def";
                store.Save();

                var reloaded = new StateStore(file, null);
                AssertEqual("v1.8.2", reloaded.Data.FindTarget("redotter:c:\\redotter").Components[ComponentKeys.MfgUnlocker].Tag, "component tag");
                AssertEqual("redotter/abc/OptiScaler.dll", reloaded.Data.FindTarget("redotter:c:\\redotter").OfficialSnapshot.RelativePath, "snapshot path");
                AssertEqual("def", reloaded.Data.KnownCompanionDigests["mfgunlocker-v1.8.2"], "digest");

                File.WriteAllText(file, "garbage");
                var broken = new StateStore(file, null);
                Assert(broken.Data.Targets.Count == 0, "corrupt state rebuild");
                Assert(Directory.GetFiles(dir, "state.json.corrupt-*").Length == 1, "state corrupt backup");
            }
            finally
            {
                try { FileSystemUtil.DeleteDirectory(dir); } catch { }
            }
        }

        // ---------------------------------------------------------------- targets / library

        static void TestRedOtterValidation()
        {
            var dir = Path.Combine(Path.GetTempPath(), "mfg-test-red-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                WriteFile(Path.Combine(dir, "RedOtter.exe"), "x");
                WriteFile(Path.Combine(dir, "Setup.ps1"), "x");
                WriteFile(Path.Combine(dir, "OptiScaler.dll"), "x");
                var ok = RedOtterValidator.Validate(dir);
                Assert(ok.Valid, "valid redotter dir");

                File.Delete(Path.Combine(dir, "Setup.ps1"));
                var bad = RedOtterValidator.Validate(dir);
                Assert(!bad.Valid, "missing Setup.ps1 invalid");
                Assert(bad.MissingItems.Contains("Setup.ps1"), "reports missing Setup.ps1");

                var other = Path.Combine(dir, "SourceTree");
                Directory.CreateDirectory(other);
                WriteFile(Path.Combine(other, "OptiScaler.ini"), "x");
                var invalid = RedOtterValidator.Validate(other);
                Assert(!invalid.Valid && invalid.MissingItems.Count == 3, "source-like dir invalid");

                Assert(RedOtterValidator.IsRedOtterExePath(Path.Combine(dir, "RedOtter.exe")), "exe filename accepted");
                Assert(!RedOtterValidator.IsRedOtterExePath(Path.Combine(dir, "Other.exe")), "other filename rejected");

                var target = TargetResolver.ResolveRedOtter(dir);
                AssertEqual(Path.Combine(dir, "OptiScaler", "plugins"), target.PluginDir, "default pluginDir");
                AssertEqual(Path.Combine(dir, "OptiScaler", "custom"), target.CustomDir, "default customDir");
                Assert(target.Key.StartsWith("redotter:"), "redotter key prefix");
            }
            finally
            {
                try { FileSystemUtil.DeleteDirectory(dir); } catch { }
            }
        }

        static void TestLibrary()
        {
            var dir = Path.Combine(Path.GetTempPath(), "mfg-test-lib-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var file = Path.Combine(dir, "library.json");
                var json = "{\"Games\":[" +
                    "{\"id\":\"epic:abc\",\"name\":\"Red Dead Redemption 2\",\"root\":\"D:\\\\Game\\\\RDR2\",\"exe\":\"D:\\\\Game\\\\RDR2\\\\PlayRDR2.exe\",\"source\":\"Epic\",\"installed\":true}," +
                    "{\"id\":null,\"name\":null,\"root\":null,\"exe\":\"C:\\\\OnlyExe\\\\game.exe\",\"source\":\"Steam\",\"installed\":null}," +
                    "{\"name\":\"No Paths\",\"source\":\"Manual\"}," +
                    "{\"id\":\"steam:1\",\"name\":\"Existing\",\"root\":\"C:\\\\Exists\",\"exe\":null,\"installed\":false}" +
                    "]}";
                WriteFile(file, json);
                var res = LibraryReader.Load(file);
                Assert(res.Loaded, "library loaded: " + res.ErrorKey);
                AssertEqual(4, res.Games.Count, "game count");
                AssertEqual("epic:abc", res.Games[0].InternalKey, "id key");
                AssertEqual("D:\\Game\\RDR2", res.Games[0].RootPath, "root");
                Assert(res.Games[1].RootPath == "C:\\OnlyExe" || res.Games[1].RootPath.EndsWith("OnlyExe", StringComparison.OrdinalIgnoreCase), "root from exe dir");
                Assert(res.Games[1].InternalKey.StartsWith("game:") || res.Games[1].InternalKey.StartsWith("path-"), "fallback key");
                AssertEqual("", res.Games[2].RootPath, "no root/exe -> empty root");

                var missing = LibraryReader.Load(Path.Combine(dir, "nope.json"));
                Assert(!missing.Loaded && missing.ErrorKey == "error.library.missing", "missing library error");
                File.WriteAllText(file, "{broken");
                var invalid = LibraryReader.Load(file);
                Assert(!invalid.Loaded && invalid.ErrorKey == "error.library.invalid", "invalid library error");
            }
            finally
            {
                try { FileSystemUtil.DeleteDirectory(dir); } catch { }
            }
        }

        static void TestGameResolution()
        {
            var record = InstallRecord.ParseText("\uFEFFproject=OptScaler(NR)\r\ninstallMode=optiscaler\r\nproxy=winmm.dll\r\npluginDir=C:\\Game\\OptiScaler\\plugins\r\nuninstallFirst=false\r\n");
            AssertEqual("optiscaler", record["installMode"], "installMode parse");

            var dir = Path.Combine(Path.GetTempPath(), "mfg-test-game-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var gameRoot = Path.Combine(dir, "Game");
                var plugins = Path.Combine(gameRoot, "OptiScaler", "plugins");
                Directory.CreateDirectory(plugins);
                WriteBytes(Path.Combine(gameRoot, "PlayGame.exe"), B("MZ"));
                WriteBytes(Path.Combine(gameRoot, "winmm.dll"), MakePe(0x8664, 3));
                // Conflicting OptiScaler.ini that must be ignored completely.
                WriteFile(Path.Combine(gameRoot, "OptiScaler.ini"), "[Plugins]\nPath=D:\\Elsewhere\nLoadAsiPlugins=false\n[Libraries]\nOptiDllPath=D:\\Other\n[FrameGen]\nEnabled=false\n");
                var recordText = "project=OptScaler(NR)\r\ninstallMode=optiscaler\r\nproxy=winmm.dll\r\npluginDir=C:\\Game\\OptiScaler\\plugins\r\npluginDir=" + plugins + "\r\ngame=" + gameRoot + "\r\n";
                WriteFile(Path.Combine(gameRoot, "amd-presr-install.txt"), recordText);

                var game = new GameEntry { Id = "epic:test", Name = "Test Game", RootPath = gameRoot };
                var res = TargetResolver.ResolveGame(game);
                Assert(res.Eligible, "optiscaler game eligible");
                AssertEqual("installed", res.Status, "installed status");
                AssertEqual(plugins, res.PluginDir, "pluginDir from record");
                Assert(res.PluginDirFromRecord, "pluginDir flag");
                AssertEqual("winmm.dll", res.ProxyName, "proxy name");
                AssertEqual(Path.Combine(gameRoot, "winmm.dll"), res.OptiBinaryPath, "binary path");
                AssertEqual(Path.Combine(gameRoot, "OptiScaler", "custom"), res.CustomDir, "customDir fixed");

                // Relative pluginDir inside the root
                WriteFile(Path.Combine(gameRoot, "amd-presr-install.txt"), "installMode=optiscaler\r\nproxy=winmm.dll\r\npluginDir=CustomPlugins\r\n");
                res = TargetResolver.ResolveGame(game);
                AssertEqual(Path.Combine(gameRoot, "CustomPlugins"), res.PluginDir, "relative pluginDir resolved");

                // pluginDir escaping the game root falls back to default
                WriteFile(Path.Combine(gameRoot, "amd-presr-install.txt"), "installMode=optiscaler\r\nproxy=winmm.dll\r\npluginDir=..\\Outside\r\n");
                res = TargetResolver.ResolveGame(game);
                AssertEqual(Path.Combine(gameRoot, "OptiScaler", "plugins"), res.PluginDir, "escaping pluginDir fallback");

                // pluginDir pointing at a file falls back
                WriteFile(Path.Combine(gameRoot, "afile.txt"), "x");
                WriteFile(Path.Combine(gameRoot, "amd-presr-install.txt"), "installMode=optiscaler\r\nproxy=winmm.dll\r\npluginDir=afile.txt\r\n");
                res = TargetResolver.ResolveGame(game);
                AssertEqual(Path.Combine(gameRoot, "OptiScaler", "plugins"), res.PluginDir, "file pluginDir fallback");

                // none optiscaler mode -> inapplicable
                WriteFile(Path.Combine(gameRoot, "amd-presr-install.txt"), "installMode=standalone\r\nproxy=dxgi.dll\r\n");
                res = TargetResolver.ResolveGame(game);
                Assert(!res.Eligible, "standalone not eligible");
                AssertEqual("inapplicable", res.Status, "inapplicable status");
                AssertEqual("standalone", res.InstallMode, "mode value");

                // missing record -> not installed
                File.Delete(Path.Combine(gameRoot, "amd-presr-install.txt"));
                res = TargetResolver.ResolveGame(game);
                Assert(!res.Eligible && res.Status == "no-record", "missing record not installed");

                // proxy empty -> proxy unknown, companion disabled, plugins still allowed
                WriteFile(Path.Combine(gameRoot, "amd-presr-install.txt"), "installMode=optiscaler\r\n");
                res = TargetResolver.ResolveGame(game);
                Assert(res.Eligible, "eligible without proxy");
                Assert(res.ProxyName == null && res.OptiBinaryPath == null, "proxy unknown");
                AssertEqual("incomplete", res.Status, "incomplete without proxy");

                // record in an exe subfolder (library root is the game folder, RedOtter install lives next to the executable)
                var subRoot = Path.Combine(dir, "SubGame");
                var binDir = Path.Combine(Path.Combine(Path.Combine(subRoot, "FSD"), "Binaries"), "Win64");
                Directory.CreateDirectory(Path.Combine(Path.Combine(binDir, "OptiScaler"), "plugins"));
                WriteBytes(Path.Combine(binDir, "Game-Win64-Shipping.exe"), B("MZ"));
                WriteBytes(Path.Combine(binDir, "dxgi.dll"), MakePe(0x8664, 4));
                WriteFile(Path.Combine(binDir, "amd-presr-install.txt"), "installMode=optiscaler\r\nproxy=dxgi.dll\r\npluginDir=" + Path.Combine(Path.Combine(binDir, "OptiScaler"), "plugins") + "\r\n");
                var subGame = new GameEntry { Id = "steam:sub", Name = "Sub Game", RootPath = subRoot, ExePath = Path.Combine(binDir, "Game-Win64-Shipping.exe") };
                var subRes = TargetResolver.ResolveGame(subGame);
                Assert(subRes.Eligible, "exe-subdir game eligible");
                AssertEqual("installed", subRes.Status, "exe-subdir status");
                AssertEqual(binDir, subRes.GameRoot, "exe-subdir game root");
                AssertEqual(Path.Combine(binDir, "dxgi.dll"), subRes.OptiBinaryPath, "exe-subdir binary path");

                // missing root
                var missingGame = new GameEntry { Id = "epic:missing", Name = "Missing", RootPath = Path.Combine(dir, "NoSuchGame") };
                var missingRes = TargetResolver.ResolveGame(missingGame);
                Assert(!missingRes.Eligible && missingRes.Status == "missing-root", "missing root");
            }
            finally
            {
                try { FileSystemUtil.DeleteDirectory(dir); } catch { }
            }
        }

        // ---------------------------------------------------------------- naming / assets

        static void TestNamingAndAssets()
        {
            string tag;
            Assert(ComponentNaming.TryParseMfgTag("MFGUnlocker-v1.8.2.asi", out tag) && tag == "v1.8.2", "mfg tag parse");
            Assert(ComponentNaming.TryParseMfgTag("mfgUnlocker-v1.5.0-hotfix.1.ASI", out tag) && tag == "v1.5.0-hotfix.1", "mfg hotfix tag");
            Assert(!ComponentNaming.TryParseMfgTag("MFGUnlocker.asi", out tag), "manual mfg no tag");
            Assert(ComponentNaming.IsMfgAsiFileName("MFGUnlocker.asi"), "manual mfg recognized");
            Assert(!ComponentNaming.IsMfgAsiFileName("XeFGUnlock.asi"), "XeFGUnlock not ours");
            Assert(!ComponentNaming.IsMfgAsiFileName("CameraFilters.asi"), "other asi ignored");

            var p = ComponentNaming.ParseProviderFolder("dlssg-to-xefg-30-by-FakeMichau");
            Assert(p.KnownPattern && p.ComponentKey == ComponentKeys.DlssgToXefg && p.Tag == "build-30", "fake michau folder");
            p = ComponentNaming.ParseProviderFolder("XeFG-ACO-v11-preview-x64-by-Overclockers");
            Assert(p.KnownPattern && p.ComponentKey == ComponentKeys.XefgAco && p.Tag == "v11-preview", "xefg folder");
            p = ComponentNaming.ParseProviderFolder("dlssg-to-xefg-aco-unified-x64-by-Overclockers");
            Assert(p.KnownPattern && p.ComponentKey == ComponentKeys.XefgAco && p.Tag == "v4-preview", "xefg unified folder");
            p = ComponentNaming.ParseProviderFolder("dlssg-to-xefg");
            Assert(!p.KnownPattern, "manual folder not pattern");

            var mfgRelease = MakeRelease("v1.8.2", false, new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero),
                MakeAsset("MFGUnlocker-v1.8.2.zip", B("zip")),
                MakeAsset("SHA256SUMS.txt", B("sums")));
            var mfgSel = ComponentCatalog.SelectAsset(ComponentKeys.MfgUnlocker, mfgRelease);
            Assert(mfgSel.Ok && mfgSel.FileName == "MFGUnlocker-v1.8.2.asi", "mfg file name");

            // fallback to first zip when preferred name is missing
            var mfgRelease2 = MakeRelease("v9.9.9", false, DateTimeOffset.UtcNow, MakeAsset("Other.zip", B("zip")));
            var mfgSel2 = ComponentCatalog.SelectAsset(ComponentKeys.MfgUnlocker, mfgRelease2);
            Assert(mfgSel2.Ok && mfgSel2.FileName == "MFGUnlocker-v9.9.9.asi", "mfg fallback zip name");

            var fmRelease = MakeRelease("build-31", false, DateTimeOffset.UtcNow, MakeAsset("dlssg-to-xefg-31.zip", B("zip")));
            var fmSel = ComponentCatalog.SelectAsset(ComponentKeys.DlssgToXefg, fmRelease);
            Assert(fmSel.Ok && fmSel.FolderName == "dlssg-to-xefg-31-by-FakeMichau", "fake michau folder name");

            // XeFG: rollback assets are always ignored
            var xefgRelease = MakeRelease("v11-preview", true, DateTimeOffset.UtcNow,
                MakeAsset("XeFG-ACO-v11-preview-x64-rollback.zip", B("rollback")),
                MakeAsset("XeFG-ACO-v11-preview-x64.zip", B("zip")),
                MakeAsset("SHA256SUMS.txt", B("sums")));
            var xefgSel = ComponentCatalog.SelectAsset(ComponentKeys.XefgAco, xefgRelease);
            Assert(xefgSel.Ok && xefgSel.Asset.Name == "XeFG-ACO-v11-preview-x64.zip", "xefg standard asset");
            AssertEqual("XeFG-ACO-v11-preview-x64-by-Overclockers", xefgSel.FolderName, "xefg folder name");

            var xefgV4 = MakeRelease("v4-preview", true, DateTimeOffset.UtcNow, MakeAsset("dlssg-to-xefg-aco-unified-x64.zip", B("zip")));
            var xefgV4Sel = ComponentCatalog.SelectAsset(ComponentKeys.XefgAco, xefgV4);
            Assert(xefgV4Sel.Ok && xefgV4Sel.FolderName == "dlssg-to-xefg-aco-unified-x64-by-Overclockers", "xefg v4 unified asset");

            var xefgOnlyRollback = MakeRelease("v12", true, DateTimeOffset.UtcNow, MakeAsset("XeFG-ACO-v12-x64-rollback.zip", B("rollback")));
            var xefgBadSel = ComponentCatalog.SelectAsset(ComponentKeys.XefgAco, xefgOnlyRollback);
            Assert(!xefgBadSel.Ok && xefgBadSel.ErrorKey == "error.asset.noZip", "xefg no standard asset -> error");

            var unsafeRelease = MakeRelease("../evil", false, DateTimeOffset.UtcNow, MakeAsset("x.zip", B("zip")));
            var unsafeSel = ComponentCatalog.SelectAsset(ComponentKeys.MfgUnlocker, unsafeRelease);
            Assert(!unsafeSel.Ok && unsafeSel.ErrorKey == "error.asset.unsafeName", "unsafe tag rejected");

            var compRelease = MakeRelease("mfgunlocker-v1.8.2", false, DateTimeOffset.UtcNow, MakeAsset("OptiScaler.dll", B("dll")), MakeAsset("LICENSE", B("l")));
            var compSel = ComponentCatalog.SelectAsset(ComponentKeys.OptiCompanion, compRelease);
            Assert(compSel.Ok && compSel.Asset.Name == "OptiScaler.dll", "companion asset");
            var nonComp = MakeRelease("v1.0", false, DateTimeOffset.UtcNow, MakeAsset("OptiScaler.dll", B("dll")));
            Assert(!ComponentCatalog.SelectAsset(ComponentKeys.OptiCompanion, nonComp).Ok, "non-companion tag rejected");
            AssertEqual(0, ComponentCatalog.FilterReleases(ComponentKeys.OptiCompanion, new[] { nonComp, compRelease }).Count >= 1 ? 0 : 1, "companion filter");

            // Sorting: newest first
            var older = MakeRelease("a", false, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
            var newer = MakeRelease("b", true, new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
            var sorted = ComponentCatalog.FilterReleases(ComponentKeys.MfgUnlocker, new[] { older, newer });
            AssertEqual("b", sorted[0].Tag, "newest first");
        }

        static ReleaseAsset MakeAsset(string name, byte[] content)
        {
            return new ReleaseAsset
            {
                Name = name,
                BrowserDownloadUrl = "https://example.test/" + name,
                Digest = "sha256:" + FileSystemUtil.Sha256Bytes(content),
                Size = content.Length
            };
        }

        static ReleaseInfo MakeRelease(string tag, bool prerelease, DateTimeOffset published, params ReleaseAsset[] assets)
        {
            var rel = new ReleaseInfo { Tag = tag, Prerelease = prerelease, PublishedAt = published };
            if (assets != null) rel.Assets.AddRange(assets);
            return rel;
        }

        static ReleaseInfo MakeRelease(string tag, bool prerelease, params ReleaseAsset[] assets)
        {
            return MakeRelease(tag, prerelease, new DateTimeOffset(2026, 12, 28, 0, 0, 0, TimeSpan.Zero), assets);
        }

        // ---------------------------------------------------------------- inspection

        static void TestTargetInspection()
        {
            var dir = Path.Combine(Path.GetTempPath(), "mfg-test-scan-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var root = Path.Combine(dir, "RedOtter");
                var plugins = Path.Combine(root, "OptiScaler", "plugins");
                var custom = Path.Combine(root, "OptiScaler", "custom");
                Directory.CreateDirectory(plugins);
                var dll = MakePe(0x8664, 1);
                WriteBytes(Path.Combine(root, "OptiScaler.dll"), dll);
                WriteBytes(Path.Combine(root, "RedOtter.exe"), dll);
                WriteBytes(Path.Combine(root, "Setup.ps1"), dll);
                WriteBytes(Path.Combine(plugins, "MFGUnlocker-v1.8.2.asi"), dll);
                WriteBytes(Path.Combine(plugins, "CameraFilters.asi"), dll);
                WriteBytes(Path.Combine(plugins, "XeFGUnlock.asi"), dll);
                WriteBytes(Path.Combine(custom, "dlssg-to-xefg-30-by-FakeMichau", "dlssg", ComponentNaming.ProviderDllFileName), dll);
                WriteBytes(Path.Combine(custom, "XeFG-ACO-v11-preview-x64-by-Overclockers", "dlssg", ComponentNaming.ProviderDllFileName), dll);
                WriteBytes(Path.Combine(custom, "custom-manual", "dlssg", ComponentNaming.ProviderDllFileName), dll);
                Directory.CreateDirectory(Path.Combine(custom, "dlssg-to-xefg-31-by-FakeMichau")); // incomplete: pattern but no dll
                Directory.CreateDirectory(Path.Combine(custom, "UnrelatedPlugin"));
                WriteFile(Path.Combine(custom, "UnrelatedPlugin", "readme.txt"), "x");

                var releases = new Dictionary<string, List<ReleaseInfo>>(StringComparer.OrdinalIgnoreCase);
                releases[ComponentKeys.MfgUnlocker] = new List<ReleaseInfo> { MakeRelease("v1.8.2", false, MakeAsset("MFGUnlocker-v1.8.2.zip", B("z"))) };
                releases[ComponentKeys.OptiCompanion] = new List<ReleaseInfo>
                {
                    MakeRelease("mfgunlocker-v1.8.2", false, MakeAsset("OptiScaler.dll", dll))
                };
                releases[ComponentKeys.DlssgToXefg] = new List<ReleaseInfo> { MakeRelease("build-30", false, MakeAsset("dlssg-to-xefg-30.zip", B("z"))) };

                var target = TargetResolver.ResolveRedOtter(root);
                var state = new StateData();
                var scan = TargetInspector.Scan(target, state, releases, null);

                AssertEqual(1, scan.MfgInstallations.Count, "mfg count");
                AssertEqual("v1.8.2", scan.MfgInstallations[0].Tag, "mfg tag");
                Assert(scan.MfgInstallations[0].TagListed == true, "mfg tag listed");

                var providers = scan.Providers;
                Assert(providers.Count == 4, "provider count = " + providers.Count);
                var fm = providers.First(x => x.FolderName == "dlssg-to-xefg-30-by-FakeMichau");
                Assert(fm.KnownPattern && fm.Tag == "build-30" && fm.HasDll, "fake michau detection");
                var xefg = providers.First(x => x.FolderName == "XeFG-ACO-v11-preview-x64-by-Overclockers");
                Assert(xefg.KnownPattern && xefg.Tag == "v11-preview" && xefg.HasDll, "xefg detection");
                var manual = providers.First(x => x.FolderName == "custom-manual");
                Assert(!manual.KnownPattern && manual.HasDll && manual.Manual, "manual provider detection");
                var incomplete = providers.First(x => x.FolderName == "dlssg-to-xefg-31-by-FakeMichau");
                Assert(incomplete.KnownPattern && !incomplete.HasDll && incomplete.Incomplete, "incomplete provider detection");
                Assert(!providers.Any(x => x.FolderName == "UnrelatedPlugin"), "unrelated provider ignored");

                // Since the release digest matches OptiScaler.dll, it is identified as a companion build.
                AssertEqual("companion", scan.Binary.Kind, "binary kind companion");
                AssertEqual("mfgunlocker-v1.8.2", scan.Binary.CompanionTag, "companion tag");

                // Without release metadata the result is unknown (no digest info).
                var scanNoMeta = TargetInspector.Scan(target, state, null, null);
                AssertEqual("unknown", scanNoMeta.Binary.Kind, "binary unknown without metadata");
                Assert(scanNoMeta.MfgInstallations[0].TagListed == null, "tag listed unknown without metadata");

                // Official binary detection through RedOtter SHA256SUMS.txt.
                var officialBytes = MakePe(0x8664, 77);
                WriteBytes(Path.Combine(root, "OptiScaler.dll"), officialBytes);
                WriteFile(Path.Combine(root, "SHA256SUMS.txt"), FileSystemUtil.Sha256Bytes(officialBytes).ToUpperInvariant() + " *OptiScaler.dll\r\n" + new string('A', 64) + " *other.dll\r\n");
                var scanOfficial = TargetInspector.Scan(target, state, releases, null);
                AssertEqual("official", scanOfficial.Binary.Kind, "official binary recognized by SHA256SUMS");
                var gameRoot = Path.Combine(dir, "OfficialGame");
                Directory.CreateDirectory(gameRoot);
                WriteBytes(Path.Combine(gameRoot, "winmm.dll"), officialBytes);
                var gameTarget = new InstallTarget { Kind = "game", Key = "game:epic:official", Root = gameRoot, OptiBinaryPath = Path.Combine(gameRoot, "winmm.dll"), ProxyName = "winmm.dll" };
                var gameScanNoDir = TargetInspector.Scan(gameTarget, state, null, root);
                AssertEqual("unknown", gameScanNoDir.Binary.Kind, "game binary unknown without RedOtterDir");
                var gameScanWithDir = TargetInspector.Scan(gameTarget, state, null, root, root);
                AssertEqual("official", gameScanWithDir.Binary.Kind, "game binary official via RedOtterDir SHA256SUMS");
            }
            finally
            {
                try { FileSystemUtil.DeleteDirectory(dir); } catch { }
            }
        }

        static void TestZipSafety()
        {
            var dir = Path.Combine(Path.GetTempPath(), "mfg-test-zip-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var zipPath = Path.Combine(dir, "evil.zip");
                BuildZip(zipPath, new[]
                {
                    new KeyValuePair<string, byte[]>("ok/file.txt", B("ok")),
                    new KeyValuePair<string, byte[]>("../evil.txt", B("evil"))
                });
                bool threw = false;
                try
                {
                    using (var fs = File.OpenRead(zipPath))
                    using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
                    {
                        ZipUtil.ReadSafeEntries(zip);
                    }
                }
                catch (ZipSafetyException ex)
                {
                    threw = true;
                    AssertEqual("error.zip.unsafePath", ex.Key, "zip slip key");
                }
                Assert(threw, "zip slip rejected");

                var absZip = Path.Combine(dir, "abs.zip");
                BuildZip(absZip, new[] { new KeyValuePair<string, byte[]>("C:/windows/evil.dll", B("evil")) });
                threw = false;
                try
                {
                    using (var fs = File.OpenRead(absZip))
                    using (var zip = new ZipArchive(fs, ZipArchiveMode.Read)) { ZipUtil.ReadSafeEntries(zip); }
                }
                catch (ZipSafetyException) { threw = true; }
                Assert(threw, "absolute path entry rejected");

                var goodZip = Path.Combine(dir, "good.zip");
                BuildZip(goodZip, new[] { new KeyValuePair<string, byte[]>("a/b.txt", B("hello")) });
                using (var fs = File.OpenRead(goodZip))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
                {
                    var entries = ZipUtil.ReadSafeEntries(zip);
                    AssertEqual(1, entries.Count, "good entry count");
                    AssertEqual("a/b.txt", entries[0].RelativePath, "normalized path");
                    var stage = Path.Combine(dir, "stage");
                    long total = 0;
                    ZipUtil.ExtractToRelative(stage, entries[0].RelativePath, entries[0].Entry, ref total);
                    AssertEqual("hello", File.ReadAllText(Path.Combine(stage, "a", "b.txt")), "extracted content");
                }
            }
            finally
            {
                try { FileSystemUtil.DeleteDirectory(dir); } catch { }
            }
        }

        // ---------------------------------------------------------------- github client

        class MockHandler : HttpMessageHandler
        {
            public int Calls;
            public readonly List<string> Requests = new List<string>();
            public Func<HttpRequestMessage, int, HttpResponseMessage> Responder;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                Calls++;
                Requests.Add((request.Headers.Accept.Count > 0 ? request.Headers.Accept.ToString() + " " : "") + request.RequestUri);
                var response = Responder(request, Calls);
                if (response.Content != null && response.Content.Headers.ContentLength == null && response.Content is ByteArrayContent)
                {
                    var bytes = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                    response.Content.Headers.ContentLength = bytes.Length;
                }
                return Task.FromResult(response);
            }
        }

        static HttpResponseMessage HttpText(string text, HttpStatusCode code)
        {
            return new HttpResponseMessage(code) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(text)), ReasonPhrase = code == HttpStatusCode.Forbidden ? "Forbidden" : (code == HttpStatusCode.OK ? "OK" : "Error") };
        }

        static string ApiReleasesJson(params ReleaseInfo[] releases)
        {
            var arr = new List<object>();
            foreach (var r in releases)
            {
                var assets = new List<object>();
                foreach (var a in r.Assets)
                {
                    assets.Add(new Dictionary<string, object>
                    {
                        { "name", a.Name },
                        { "browser_download_url", a.BrowserDownloadUrl },
                        { "url", a.ApiUrl },
                        { "digest", a.Digest },
                        { "size", a.Size }
                    });
                }
                arr.Add(new Dictionary<string, object>
                {
                    { "tag_name", r.Tag },
                    { "prerelease", r.Prerelease },
                    { "draft", r.Draft },
                    { "published_at", r.PublishedAt.ToString("o", CultureInfo.InvariantCulture) },
                    { "html_url", r.HtmlUrl },
                    { "assets", assets }
                });
            }
            return Json.Serialize(arr);
        }

        static void TestGitHubClient()
        {
            var dir = Path.Combine(Path.GetTempPath(), "mfg-test-gh-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                // Handler creation per proxy mode
                using (var direct = GitHubClient.CreateHandler("direct", ""))
                    Assert(!direct.UseProxy, "direct disables proxy");
                using (var system = GitHubClient.CreateHandler("system", ""))
                    Assert(system.UseProxy && system.Proxy == null, "system proxy uses default");
                using (var manual = GitHubClient.CreateHandler("manual", "http://127.0.0.1:7890"))
                {
                    var wp = manual.Proxy as WebProxy;
                    Assert(manual.UseProxy && wp != null && wp.Address == new Uri("http://127.0.0.1:7890"), "manual proxy configured");
                }

                // Proxy scope routing between metadata checks and downloads
                AssertEqual("manual", GitHubClient.EffectiveProxyMode("manual", "all", false), "all scope check uses proxy");
                AssertEqual("manual", GitHubClient.EffectiveProxyMode("manual", "all", true), "all scope download uses proxy");
                AssertEqual("manual", GitHubClient.EffectiveProxyMode("manual", "check", false), "check scope check uses proxy");
                AssertEqual("direct", GitHubClient.EffectiveProxyMode("manual", "check", true), "check scope download bypasses proxy");
                AssertEqual("direct", GitHubClient.EffectiveProxyMode("manual", "download", false), "download scope check bypasses proxy");
                AssertEqual("manual", GitHubClient.EffectiveProxyMode("manual", "download", true), "download scope download uses proxy");
                AssertEqual("direct", GitHubClient.EffectiveProxyMode("direct", "check", false), "direct mode ignores check scope");
                AssertEqual("direct", GitHubClient.EffectiveProxyMode("direct", "download", true), "direct mode ignores download scope");

                var older = MakeRelease("v1.0", false, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
                var draft = MakeRelease("v9.9-draft", false, new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero));
                draft.Draft = true;
                var pre = MakeRelease("v2.0-pre", true, new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
                var apiJson = ApiReleasesJson(older, draft, pre);

                var handler = new MockHandler
                {
                    Responder = delegate(HttpRequestMessage req, int call)
                    {
                        if (req.RequestUri.Host == "api.github.com")
                        {
                            Assert(req.RequestUri.Query.Contains("per_page=30"), "per_page param");
                            Assert(req.RequestUri.Query.Contains("page=1"), "page param");
                            return HttpText(apiJson, HttpStatusCode.OK);
                        }
                        return HttpText("404", HttpStatusCode.NotFound);
                    }
                };
                using (var client = new GitHubClient(handler, "direct", "MFG-AutoUpgrade/test"))
                {
                    var rels = client.FetchReleasesAsync("dashdogy", "MFG-Unlocker", CancellationToken.None).GetAwaiter().GetResult();
                    AssertEqual(2, rels.Count, "draft filtered, prerelease kept");
                    AssertEqual("v2.0-pre", rels[0].Tag, "newest first");
                    Assert(rels[0].Prerelease, "prerelease flag kept");
                    AssertEqual("v1.0", rels[1].Tag, "second release");
                }
                AssertEqual(1, handler.Calls, "releases fetched in a single page request");

                // Retry on 5xx then success
                var retryHandler = new MockHandler
                {
                    Responder = delegate(HttpRequestMessage req, int call)
                    {
                        if (call < 3) return HttpText("boom", HttpStatusCode.InternalServerError);
                        return HttpText(ApiReleasesJson(older), HttpStatusCode.OK);
                    }
                };
                using (var client = new GitHubClient(retryHandler, "direct", "test"))
                {
                    var rels = client.FetchReleasesAsync("a", "b", CancellationToken.None).GetAwaiter().GetResult();
                    AssertEqual(1, rels.Count, "retry eventually succeeded");
                    AssertEqual(3, retryHandler.Calls, "retried twice");
                }

                // 403 -> rate limit, no retry
                var limitHandler = new MockHandler
                {
                    Responder = delegate(HttpRequestMessage req, int call) { return HttpText("{\"message\":\"rate limit\"}", HttpStatusCode.Forbidden); }
                };
                using (var client = new GitHubClient(limitHandler, "direct", "test"))
                {
                    bool threw = false;
                    try { client.FetchReleasesAsync("a", "b", CancellationToken.None).GetAwaiter().GetResult(); }
                    catch (GitHubException ex)
                    {
                        threw = true;
                        Assert(ex.IsRateLimit, "403 flagged as rate limit");
                        AssertEqual("error.github.rateLimit", ex.Key, "rate limit key");
                    }
                    Assert(threw, "403 throws");
                    AssertEqual(1, limitHandler.Calls, "403 not retried");
                }

                // 403 with x-ratelimit-reset -> cooldown short-circuits follow-up calls without network
                var cooldownHandler = new MockHandler
                {
                    Responder = delegate(HttpRequestMessage req, int call)
                    {
                        var resp = HttpText("{\"message\":\"rate limit\"}", HttpStatusCode.Forbidden);
                        resp.Headers.TryAddWithoutValidation("x-ratelimit-reset",
                            DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
                        return resp;
                    }
                };
                using (var client = new GitHubClient(cooldownHandler, "direct", "test"))
                {
                    bool firstLimited = false;
                    try { client.FetchReleasesAsync("a", "b", CancellationToken.None).GetAwaiter().GetResult(); }
                    catch (GitHubException ex) { firstLimited = ex.IsRateLimit; }
                    Assert(firstLimited, "first 403 is rate limit");
                    bool secondLimited = false;
                    try { client.FetchReleasesAsync("a", "b", CancellationToken.None).GetAwaiter().GetResult(); }
                    catch (GitHubException ex) { secondLimited = ex.IsRateLimit; }
                    Assert(secondLimited, "cooldown keeps reporting rate limit");
                    AssertEqual(1, cooldownHandler.Calls, "cooldown skips network request");
                }

                // Download with digest validation + cache reuse
                var payload = MakePe(0x8664, 42);
                var asset = MakeAsset("MFGUnlocker-v1.8.2.zip", payload);
                asset.BrowserDownloadUrl = "https://download.test/mfg.zip";
                int downloadCalls = 0;
                var dlHandler = new MockHandler
                {
                    Responder = delegate(HttpRequestMessage req, int call)
                    {
                        if (req.RequestUri.Host == "download.test")
                        {
                            downloadCalls++;
                            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
                        }
                        return HttpText("404", HttpStatusCode.NotFound);
                    }
                };
                var cacheDir = Path.Combine(dir, "cache");
                using (var client = new GitHubClient(dlHandler, "direct", "test"))
                {
                    var first = client.EnsureAssetAsync("dashdogy", "MFG-Unlocker", "v1.8.2", asset, cacheDir, null, CancellationToken.None).GetAwaiter().GetResult();
                    AssertEqual(1, downloadCalls, "downloaded once");
                    Assert(File.Exists(first.FilePath), "cache file exists");
                    AssertEqual(FileSystemUtil.Sha256Bytes(payload), first.Sha256, "sha matches");
                    Assert(first.FilePath.Contains("dashdogy") && first.FilePath.Contains("MFG-Unlocker") && first.FilePath.Contains("v1.8.2"), "cache path layout");

                    var second = client.EnsureAssetAsync("dashdogy", "MFG-Unlocker", "v1.8.2", asset, cacheDir, null, CancellationToken.None).GetAwaiter().GetResult();
                    AssertEqual(1, downloadCalls, "cache reused without download");
                    AssertEqual(first.Sha256, second.Sha256, "cached sha");

                    // Same size but corrupted content -> digest mismatch triggers re-download
                    var corrupted = (byte[])payload.Clone();
                    corrupted[10] ^= 0xFF;
                    File.WriteAllBytes(first.FilePath, corrupted);
                    var third = client.EnsureAssetAsync("dashdogy", "MFG-Unlocker", "v1.8.2", asset, cacheDir, null, CancellationToken.None).GetAwaiter().GetResult();
                    AssertEqual(2, downloadCalls, "corrupted cache re-downloaded");
                    AssertEqual(FileSystemUtil.Sha256Bytes(payload), third.Sha256, "re-downloaded content valid");
                }

                // Digest mismatch from server -> error and no cache file left behind
                var badAsset = MakeAsset("bad.zip", B("expected"));
                badAsset.BrowserDownloadUrl = "https://download.test/bad.zip";
                badAsset.Digest = "sha256:" + new string('0', 64);
                var badHandler = new MockHandler
                {
                    Responder = delegate(HttpRequestMessage req, int call) { return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(B("different")) }; }
                };
                using (var client = new GitHubClient(badHandler, "direct", "test"))
                {
                    bool threw = false;
                    try { client.EnsureAssetAsync("o", "r", "t", badAsset, Path.Combine(dir, "cache2"), null, CancellationToken.None).GetAwaiter().GetResult(); }
                    catch (IOException) { threw = true; }
                    Assert(threw, "digest mismatch rejected");
                    var cached = Path.Combine(Path.Combine(Path.Combine(Path.Combine(dir, "cache2"), "o"), "r"), "t");
                    if (Directory.Exists(cached))
                        Assert(Directory.GetFiles(cached).Length == 0, "no partial/cached file after digest mismatch");
                }

                // Release cache round trip
                var cacheStoreDir = Path.Combine(dir, "release-cache");
                var list = new List<ReleaseInfo> { MakeRelease("v1.0", false, MakeAsset("a.zip", B("z"))) };
                list[0].Assets[0].Digest = "sha256:abcd";
                ReleaseCache.Save(cacheStoreDir, "own", "repo", list, null);
                var loadedCache = ReleaseCache.Load(cacheStoreDir, "own", "repo", null);
                Assert(loadedCache != null && loadedCache.Releases.Count == 1, "release cache loaded");
                AssertEqual("v1.0", loadedCache.Releases[0].Tag, "cached tag");
                AssertEqual("sha256:abcd", loadedCache.Releases[0].Assets[0].Digest, "cached digest");
                Assert(loadedCache.FetchedAt > DateTimeOffset.UtcNow.AddMinutes(-5), "fetchedAt recent");
            }
            finally
            {
                try { FileSystemUtil.DeleteDirectory(dir); } catch { }
            }
        }

        // ---------------------------------------------------------------- installer

        class Sandbox : IDisposable
        {
            public string Root;
            public AppPaths Paths;
            public AppLogger Log;
            public StateStore State;

            public Sandbox()
            {
                Root = Path.Combine(Path.GetTempPath(), "mfg-test-sandbox-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Root);
                Paths = AppPaths.Resolve(Path.Combine(Root, "app"), Path.Combine(Root, "local"));
                Assert(!Paths.UsedFallback, "sandbox data dir writable");
                Log = new AppLogger(Paths.DataDir);
                State = new StateStore(Paths.StateFile, Log);
            }

            public void Dispose()
            {
                try { FileSystemUtil.DeleteDirectory(Root); } catch { }
            }
        }

        class FakeAssets
        {
            public byte[] MfgDll, FmDll, XefgDll, CompanionDll;
            public Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();
            public MockHandler Handler = new MockHandler();
            public GitHubClient Client;

            public FakeAssets()
            {
                MfgDll = MakePe(0x8664, 11);
                FmDll = MakePe(0x8664, 12);
                XefgDll = MakePe(0x8664, 13);
                CompanionDll = MakePe(0x8664, 14);
                var zipDir = Path.Combine(Path.GetTempPath(), "mfg-test-zips-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(zipDir);
                try
                {
                    var mfgZip = Path.Combine(zipDir, "mfg.zip");
                    BuildZip(mfgZip, new[]
                    {
                        new KeyValuePair<string, byte[]>("MFGUnlocker.dll", MfgDll),
                        new KeyValuePair<string, byte[]>("Only for games without DLSS/RTXMFG-Streamline/sl.interposer.dll", B("rtx-only"))
                    });
                    var fmZip = Path.Combine(zipDir, "fm.zip");
                    BuildZip(fmZip, new[]
                    {
                        new KeyValuePair<string, byte[]>("custom/dlssg-to-xefg/LICENSE", B("fm-license")),
                        new KeyValuePair<string, byte[]>("custom/dlssg-to-xefg/README.md", B("fm-readme")),
                        new KeyValuePair<string, byte[]>("custom/dlssg-to-xefg/dlssg/dlssg_to_xefg_intel_is_better.dll", FmDll)
                    });
                    var xefgZip = Path.Combine(zipDir, "xefg.zip");
                    BuildZip(xefgZip, new[]
                    {
                        new KeyValuePair<string, byte[]>("dlssg_to_xefg_intel_is_better.dll", XefgDll),
                        new KeyValuePair<string, byte[]>("LICENSE", B("xefg-license")),
                        new KeyValuePair<string, byte[]>("NOTICE.md", B("xefg-notice")),
                        new KeyValuePair<string, byte[]>("README.txt", B("xefg-readme"))
                    });
                    Register("https://dl.test/mfg.zip", File.ReadAllBytes(mfgZip), "MFGUnlocker-v1.8.2.zip", "MFGUnlocker-v1.8.2.zip", "sha256:" + FileSystemUtil.Sha256Bytes(File.ReadAllBytes(mfgZip)));
                    Register("https://dl.test/fm.zip", File.ReadAllBytes(fmZip), "dlssg-to-xefg-31.zip", "dlssg-to-xefg-31.zip", "sha256:" + FileSystemUtil.Sha256Bytes(File.ReadAllBytes(fmZip)));
                    Register("https://dl.test/xefg.zip", File.ReadAllBytes(xefgZip), "XeFG-ACO-v11-preview-x64.zip", "XeFG-ACO-v11-preview-x64.zip", "sha256:" + FileSystemUtil.Sha256Bytes(File.ReadAllBytes(xefgZip)));
                    Register("https://dl.test/opti.zip", CompanionDll, "OptiScaler.dll", "OptiScaler.dll", "sha256:" + FileSystemUtil.Sha256Bytes(CompanionDll));
                }
                finally
                {
                    try { FileSystemUtil.DeleteDirectory(zipDir); } catch { }
                }
            }

            readonly Dictionary<string, byte[]> _urls = new Dictionary<string, byte[]>();
            readonly Dictionary<string, KeyValuePair<string, string>> _assets = new Dictionary<string, KeyValuePair<string, string>>();

            void Register(string url, byte[] bytes, string assetName, string tag, string digest)
            {
                _urls[url] = bytes;
                _assets[assetName] = new KeyValuePair<string, string>(url, digest);
            }

            public ReleaseAsset Asset(string assetName, string tag)
            {
                var info = _assets[assetName];
                return new ReleaseAsset
                {
                    Name = assetName,
                    BrowserDownloadUrl = info.Key,
                    Digest = info.Value,
                    Size = _urls[info.Key].Length
                };
            }

            public GitHubClient MakeClient()
            {
                Handler.Responder = delegate(HttpRequestMessage req, int call)
                {
                    byte[] bytes;
                    if (_urls.TryGetValue(req.RequestUri.ToString(), out bytes))
                    {
                        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
                    }
                    return HttpText("not found", HttpStatusCode.NotFound);
                };
                Client = new GitHubClient(Handler, "direct", "MFG-AutoUpgrade/test");
                return Client;
            }

            public InstallRequest Request(string key, ReleaseInfo rel)
            {
                var sel = ComponentCatalog.SelectAsset(key, rel);
                Assert(sel.Ok, "select asset for " + key + ": " + sel.ErrorKey);
                return new InstallRequest { ComponentKey = key, Release = rel, Asset = sel.Asset, Tag = sel.Tag, TargetFileName = sel.FileName };
            }
        }

        static ReleaseInfo MakeFullReleases(FakeAssets fa, string prefix, out Dictionary<string, List<ReleaseInfo>> map)
        {
            var mfg = MakeRelease("v1.8.2", false, fa.Asset("MFGUnlocker-v1.8.2.zip", "v1.8.2"));
            var fm = MakeRelease("build-31", false, fa.Asset("dlssg-to-xefg-31.zip", "build-31"));
            var xefg = MakeRelease("v11-preview", true, fa.Asset("XeFG-ACO-v11-preview-x64.zip", "v11-preview"));
            var comp = MakeRelease("mfgunlocker-v1.8.2", false, fa.Asset("OptiScaler.dll", "mfgunlocker-v1.8.2"));
            map = new Dictionary<string, List<ReleaseInfo>>(StringComparer.OrdinalIgnoreCase);
            map[ComponentKeys.MfgUnlocker] = new List<ReleaseInfo> { mfg };
            map[ComponentKeys.DlssgToXefg] = new List<ReleaseInfo> { fm };
            map[ComponentKeys.XefgAco] = new List<ReleaseInfo> { xefg };
            map[ComponentKeys.OptiCompanion] = new List<ReleaseInfo> { comp };
            return mfg;
        }

        static void TestBatchUpdatePlanner()
        {
            var releases = new Dictionary<string, List<ReleaseInfo>>(StringComparer.OrdinalIgnoreCase);
            var mfgLatest = MakeRelease("v1.8.2", false, new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero), MakeAsset("MFGUnlocker-v1.8.2.zip", B("mfg")));
            var mfgOld = MakeRelease("v1.8.1", false, new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), MakeAsset("MFGUnlocker-v1.8.1.zip", B("mfg-old")));
            releases[ComponentKeys.MfgUnlocker] = new List<ReleaseInfo> { mfgOld, mfgLatest };
            var fmLatest = MakeRelease("build-31", false, new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero), MakeAsset("dlssg-to-xefg-31.zip", B("fm")));
            var fmOld = MakeRelease("build-30", false, new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), MakeAsset("dlssg-to-xefg-30.zip", B("fm-old")));
            releases[ComponentKeys.DlssgToXefg] = new List<ReleaseInfo> { fmOld, fmLatest };
            var xefgLatest = MakeRelease("v11-preview", true, new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero), MakeAsset("XeFG-ACO-v11-preview-x64.zip", B("xefg")));
            releases[ComponentKeys.XefgAco] = new List<ReleaseInfo> { xefgLatest };
            var compLatest = MakeRelease("mfgunlocker-v1.8.2", false, new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero), MakeAsset("OptiScaler.dll", B("opti")));
            var compOld = MakeRelease("mfgunlocker-v1.8.1", false, new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), MakeAsset("OptiScaler-old.dll", B("opti-old")));
            releases[ComponentKeys.OptiCompanion] = new List<ReleaseInfo> { compOld, compLatest };

            // MFG Unlocker, dlssg-to-xefg and the companion are installed and outdated; XeFG-ACO is not installed.
            var scan = new TargetScan();
            scan.MfgInstallations.Add(new MfgInstallInfo { FileName = "MFGUnlocker-v1.8.1.asi", Tag = "v1.8.1", Versioned = true });
            scan.Providers.Add(new ProviderInstallInfo { FolderName = "dlssg-to-xefg-30-by-FakeMichau", ComponentKey = ComponentKeys.DlssgToXefg, Tag = "build-30", KnownPattern = true, HasDll = true });
            scan.Binary = new BinaryInfo { Kind = "companion", CompanionTag = "mfgunlocker-v1.8.1" };

            ReleaseInfo latest;
            Assert(BatchUpdatePlanner.HasUpdate(scan, ComponentKeys.MfgUnlocker, releases, out latest), "mfg has update");
            AssertEqual("v1.8.2", latest.Tag, "mfg latest tag");
            Assert(BatchUpdatePlanner.HasUpdate(scan, ComponentKeys.DlssgToXefg, releases, out latest), "fm has update");
            AssertEqual("build-31", latest.Tag, "fm latest tag");
            Assert(BatchUpdatePlanner.HasUpdate(scan, ComponentKeys.OptiCompanion, releases, out latest), "companion has update");
            AssertEqual("mfgunlocker-v1.8.2", latest.Tag, "companion latest tag");
            Assert(!BatchUpdatePlanner.HasUpdate(scan, ComponentKeys.XefgAco, releases, out latest), "uninstalled component is not updated");

            var dropped = new List<string>();
            var requests = BatchUpdatePlanner.BuildRequests(scan, releases, dropped);
            AssertEqual(3, requests.Count, "requests only for installed outdated components: " + string.Join(",", requests.Select(r => r.ComponentKey).ToArray()));
            Assert(dropped.Count == 0, "nothing dropped");
            var mfgReq = requests.First(r => r.ComponentKey == ComponentKeys.MfgUnlocker);
            AssertEqual("v1.8.2", mfgReq.Tag, "mfg request tag");
            AssertEqual("MFGUnlocker-v1.8.2.asi", mfgReq.TargetFileName, "mfg target file name");
            Assert(requests.All(r => r.Asset != null && r.Release != null), "requests carry asset and release");
            Assert(!requests.Any(r => r.ComponentKey == ComponentKeys.XefgAco), "uninstalled xefg excluded");

            // Manual (untagged) MFG files are not updated; multiple MFG files are skipped.
            var manual = new TargetScan();
            manual.MfgInstallations.Add(new MfgInstallInfo { FileName = "MFGUnlocker.asi", Versioned = false });
            manual.Binary = new BinaryInfo { Kind = "official" };
            AssertEqual(0, BatchUpdatePlanner.BuildRequests(manual, releases, null).Count, "manual versions are not updated");
            var multi = new TargetScan();
            multi.MfgInstallations.Add(new MfgInstallInfo { FileName = "MFGUnlocker-v1.8.0.asi", Tag = "v1.8.1", Versioned = true });
            multi.MfgInstallations.Add(new MfgInstallInfo { FileName = "MFGUnlocker-v1.8.2.asi", Tag = "v1.8.2", Versioned = true });
            Assert(!BatchUpdatePlanner.HasUpdate(multi, ComponentKeys.MfgUnlocker, releases, out latest), "multiple MFG files skipped");

            // Already up to date: nothing to do.
            var current = new TargetScan();
            current.MfgInstallations.Add(new MfgInstallInfo { FileName = "MFGUnlocker-v1.8.2.asi", Tag = "v1.8.2", Versioned = true });
            current.Providers.Add(new ProviderInstallInfo { FolderName = "dlssg-to-xefg-31-by-FakeMichau", ComponentKey = ComponentKeys.DlssgToXefg, Tag = "build-31", KnownPattern = true, HasDll = true });
            AssertEqual(0, BatchUpdatePlanner.BuildRequests(current, releases, null).Count, "up-to-date target has no requests");

            // Installed tag missing from the release list is left alone.
            var unlisted = new TargetScan();
            unlisted.MfgInstallations.Add(new MfgInstallInfo { FileName = "MFGUnlocker-v9.9.9.asi", Tag = "v9.9.9", Versioned = true });
            Assert(!BatchUpdatePlanner.HasUpdate(unlisted, ComponentKeys.MfgUnlocker, releases, out latest), "unlisted version left alone");

            // Latest release without a usable asset is dropped; other components still get requests.
            var noAsset = new Dictionary<string, List<ReleaseInfo>>(StringComparer.OrdinalIgnoreCase);
            var badMfg = MakeRelease("v2.0.0", false, new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), MakeAsset("notes.txt", B("no zip")));
            noAsset[ComponentKeys.MfgUnlocker] = new List<ReleaseInfo> { mfgOld, mfgLatest, badMfg };
            noAsset[ComponentKeys.DlssgToXefg] = releases[ComponentKeys.DlssgToXefg];
            var dropped2 = new List<string>();
            var requests2 = BatchUpdatePlanner.BuildRequests(scan, noAsset, dropped2);
            Assert(dropped2.Count == 1 && dropped2[0] == ComponentKeys.MfgUnlocker, "component without usable asset dropped");
            Assert(requests2.Count == 1 && requests2[0].ComponentKey == ComponentKeys.DlssgToXefg, "other components still requested");
        }

        static void TestInstallerRedOtter()
        {
            using (var sb = new Sandbox())
            {
                var fa = new FakeAssets();
                Dictionary<string, List<ReleaseInfo>> releases;
                var mfgRel = MakeFullReleases(fa, "r", out releases);
                var client = fa.MakeClient();
                var installer = new Installer(client, sb.Paths, sb.State, sb.Log);

                var red = Path.Combine(sb.Root, "RedOtterPkg");
                var pluginDir = Path.Combine(red, "OptiScaler", "plugins");
                var customDir = Path.Combine(red, "OptiScaler", "custom");
                Directory.CreateDirectory(pluginDir);
                Directory.CreateDirectory(customDir);
                var officialBytes = MakePe(0x8664, 1);
                WriteBytes(Path.Combine(red, "OptiScaler.dll"), officialBytes);
                WriteBytes(Path.Combine(red, "RedOtter.exe"), officialBytes);
                WriteBytes(Path.Combine(red, "Setup.ps1"), officialBytes);
                WriteBytes(Path.Combine(pluginDir, "CameraFilters.asi"), B("camera"));
                WriteBytes(Path.Combine(pluginDir, "MFGUnlocker.asi"), B("old-manual"));
                WriteBytes(Path.Combine(customDir, "dlssg-to-xefg-30-by-FakeMichau", "dlssg", ComponentNaming.ProviderDllFileName), B("old-fm"));
                WriteBytes(Path.Combine(customDir, "dlssg-to-xefg", "dlssg", ComponentNaming.ProviderDllFileName), B("manual-provider"));
                WriteFile(Path.Combine(customDir, "UnrelatedPlugin", "readme.txt"), "keep");

                var target = TargetResolver.ResolveRedOtter(red);
                var scan = TargetInspector.Scan(target, sb.State.Data, releases, sb.Paths.DataDir);
                AssertEqual("unknown", scan.Binary.Kind, "initial binary unknown");

                var requests = new List<InstallRequest>
                {
                    fa.Request(ComponentKeys.MfgUnlocker, mfgRel),
                    fa.Request(ComponentKeys.DlssgToXefg, releases[ComponentKeys.DlssgToXefg][0]),
                    fa.Request(ComponentKeys.XefgAco, releases[ComponentKeys.XefgAco][0]),
                    fa.Request(ComponentKeys.OptiCompanion, releases[ComponentKeys.OptiCompanion][0])
                };
                var plan = installer.BuildPlan(target, requests, scan);
                Assert(plan.BlockKey == null, "plan not blocked: " + plan.BlockKey + " " + plan.BlockDetail);
                Assert(plan.HasConflicts, "conflicts present");
                Assert(plan.HasWork, "plan has work");

                var mfgPlan = plan.Components.First(c => c.ComponentKey == ComponentKeys.MfgUnlocker);
                AssertEqual(Path.Combine(pluginDir, "MFGUnlocker-v1.8.2.asi"), mfgPlan.TargetPath, "mfg target path");
                Assert(mfgPlan.Conflicts.Any(c => c.Path.EndsWith("MFGUnlocker.asi", StringComparison.OrdinalIgnoreCase)), "manual mfg conflict");
                var fmPlan = plan.Components.First(c => c.ComponentKey == ComponentKeys.DlssgToXefg);
                Assert(fmPlan.Conflicts.Any(c => c.Optional && c.Path.EndsWith("dlssg-to-xefg", StringComparison.OrdinalIgnoreCase)), "manual provider optional conflict");
                Assert(fmPlan.Conflicts.Any(c => !c.Optional && c.Path.EndsWith("dlssg-to-xefg-30-by-FakeMichau", StringComparison.OrdinalIgnoreCase)), "old provider conflict");
                var compPlan = plan.Components.First(c => c.ComponentKey == ComponentKeys.OptiCompanion);
                Assert(compPlan.Conflicts.Count == 1 && compPlan.Conflicts[0].Kind == "replace-binary", "companion conflict");

                var approved = plan.AllConflicts().Select(c => c.Path).ToList();
                var progress = new List<InstallProgress>();
                var outcome = installer.ExecuteAsync(plan, approved, new SyncProgress<InstallProgress>(progress.Add), CancellationToken.None).GetAwaiter().GetResult();
                Assert(outcome.AllSuccess, "all 4 succeeded: " + string.Join("; ", outcome.Results.Select(r => r.ComponentKey + "=" + r.MessageKey + " " + r.Detail).ToArray()));
                AssertEqual(4, outcome.Results.Count, "4 results");
                Assert(progress.Any(p => p.Stage == "download"), "download progress reported");
                Assert(progress.Any(p => p.Stage == "write"), "write progress reported");

                // MFG Unlocker: single ASI, unrelated files untouched
                Assert(File.Exists(Path.Combine(pluginDir, "MFGUnlocker-v1.8.2.asi")), "mfg asi installed");
                Assert(!File.Exists(Path.Combine(pluginDir, "MFGUnlocker.asi")), "manual mfg removed");
                Assert(File.Exists(Path.Combine(pluginDir, "CameraFilters.asi")), "camera filters untouched");
                Assert(File.ReadAllBytes(Path.Combine(pluginDir, "MFGUnlocker-v1.8.2.asi")).SequenceEqual(fa.MfgDll), "mfg dll content");
                Assert(!Directory.GetFiles(pluginDir).Any(f => f.IndexOf("rtx", StringComparison.OrdinalIgnoreCase) >= 0), "no RTX-only files installed");

                // Providers
                var fmFolder = Path.Combine(customDir, "dlssg-to-xefg-31-by-FakeMichau");
                Assert(File.ReadAllBytes(Path.Combine(fmFolder, "dlssg", ComponentNaming.ProviderDllFileName)).SequenceEqual(fa.FmDll), "fm dll installed");
                Assert(File.Exists(Path.Combine(fmFolder, "LICENSE")), "fm license installed");
                Assert(!Directory.Exists(Path.Combine(customDir, "dlssg-to-xefg-30-by-FakeMichau")), "old fm removed");
                Assert(!Directory.Exists(Path.Combine(customDir, "dlssg-to-xefg")), "manual provider removed");
                var xefgFolder = Path.Combine(customDir, "XeFG-ACO-v11-preview-x64-by-Overclockers");
                Assert(File.ReadAllBytes(Path.Combine(xefgFolder, "dlssg", ComponentNaming.ProviderDllFileName)).SequenceEqual(fa.XefgDll), "xefg dll installed");
                Assert(File.Exists(Path.Combine(xefgFolder, "dlssg", "LICENSE")), "xefg license in dlssg");
                Assert(File.Exists(Path.Combine(xefgFolder, "dlssg", "NOTICE.md")), "xefg notice in dlssg");
                Assert(File.Exists(Path.Combine(xefgFolder, "dlssg", "README.txt")), "xefg readme in dlssg");
                Assert(File.Exists(Path.Combine(customDir, "UnrelatedPlugin", "readme.txt")), "unrelated provider kept");

                // Companion binary + snapshot
                Assert(File.ReadAllBytes(Path.Combine(red, "OptiScaler.dll")).SequenceEqual(fa.CompanionDll), "companion binary installed");
                var officialSha = FileSystemUtil.Sha256Bytes(officialBytes);
                var snap = Path.Combine(sb.Paths.OfficialDir, "redotter", officialSha, "OptiScaler.dll");
                Assert(File.Exists(snap), "official snapshot saved");
                Assert(File.ReadAllBytes(snap).SequenceEqual(officialBytes), "snapshot content");
                var record = sb.State.Data.FindTarget(target.Key);
                Assert(record != null && record.OfficialSnapshot != null && record.OfficialSnapshot.Sha256 == officialSha, "state snapshot record");
                AssertEqual(FileSystemUtil.Sha256Bytes(fa.CompanionDll), sb.State.Data.KnownCompanionDigests["mfgunlocker-v1.8.2"], "known companion digest");
                AssertEqual("v1.8.2", record.Components[ComponentKeys.MfgUnlocker].Tag, "state mfg tag");
                AssertEqual("dlssg-to-xefg-31-by-FakeMichau", record.Components[ComponentKeys.DlssgToXefg].Folder, "state fm folder");
                AssertEqual("v11-preview", record.Components[ComponentKeys.XefgAco].Tag, "state xefg tag");

                // Reload state from disk
                var persisted = new StateStore(sb.Paths.StateFile, sb.Log);
                Assert(persisted.Data.FindTarget(target.Key).Components.Count == 4, "state persisted");

                // Scan after install
                var scanAfter = TargetInspector.Scan(target, sb.State.Data, releases, sb.Paths.DataDir);
                AssertEqual("v1.8.2", scanAfter.MfgInstallations[0].Tag, "scan mfg tag");
                AssertEqual("companion", scanAfter.Binary.Kind, "scan binary companion");
                AssertEqual("mfgunlocker-v1.8.2", scanAfter.Binary.CompanionTag, "scan companion tag");

                // Second identical plan: nothing to do
                var plan2 = installer.BuildPlan(target, requests, scanAfter);
                AssertEqual("error.install.nothingToDo", plan2.BlockKey, "second plan nothing to do");
                Assert(!plan2.HasWork, "no work in second plan");

                // Restore
                var restorePlan = RestoreService.BuildPlan(target, sb.State.Data, sb.Paths.DataDir, red, scanAfter);
                AssertEqual("restore-snapshot", restorePlan.BinaryAction, "restore action");
                AssertEqual(3, restorePlan.Items.Count, "restore item count");
                var outcome2 = RestoreService.Execute(restorePlan, restorePlan.Items.Select(i => i.Path).ToList(), false, sb.State, sb.Log);
                Assert(outcome2.AllSuccess, "restore success: " + string.Join("; ", outcome2.Results.Select(r => r.MessageKey + " " + r.Detail).ToArray()));
                Assert(File.ReadAllBytes(Path.Combine(red, "OptiScaler.dll")).SequenceEqual(officialBytes), "official binary restored");
                Assert(!File.Exists(Path.Combine(pluginDir, "MFGUnlocker-v1.8.2.asi")), "mfg removed by restore");
                Assert(!Directory.Exists(fmFolder), "fm folder removed by restore");
                Assert(!Directory.Exists(xefgFolder), "xefg folder removed by restore");
                Assert(File.Exists(Path.Combine(pluginDir, "CameraFilters.asi")), "camera filters kept by restore");
                Assert(File.Exists(Path.Combine(customDir, "UnrelatedPlugin", "readme.txt")), "unrelated provider kept by restore");
                Assert(File.Exists(snap), "snapshot kept after restore");
                Assert(sb.State.Data.FindTarget(target.Key).Components.Count == 0, "state components cleared");

                var scanRestored = TargetInspector.Scan(target, sb.State.Data, releases, sb.Paths.DataDir);
                AssertEqual("official", scanRestored.Binary.Kind, "binary detected official after restore");
                AssertEqual(0, scanRestored.MfgInstallations.Count, "no mfg after restore");
                Assert(scanRestored.Providers.Count == 0, "no providers after restore");
            }
        }

        static void TestOptionalConflictsKept()
        {
            using (var sb = new Sandbox())
            {
                var fa = new FakeAssets();
                Dictionary<string, List<ReleaseInfo>> releases;
                var mfgRel = MakeFullReleases(fa, "k", out releases);
                var client = fa.MakeClient();
                var installer = new Installer(client, sb.Paths, sb.State, sb.Log);

                var red = Path.Combine(sb.Root, "RedOtterKeep");
                var pluginDir = Path.Combine(red, "OptiScaler", "plugins");
                var customDir = Path.Combine(red, "OptiScaler", "custom");
                Directory.CreateDirectory(pluginDir);
                Directory.CreateDirectory(customDir);
                var officialBytes = MakePe(0x8664, 31);
                WriteBytes(Path.Combine(red, "OptiScaler.dll"), officialBytes);
                WriteBytes(Path.Combine(red, "RedOtter.exe"), officialBytes);
                WriteBytes(Path.Combine(red, "Setup.ps1"), officialBytes);
                WriteBytes(Path.Combine(pluginDir, "MFGUnlocker.asi"), B("old-manual"));
                var manualProviderDll = Path.Combine(customDir, "dlssg-to-xefg", "dlssg", ComponentNaming.ProviderDllFileName);
                WriteBytes(manualProviderDll, B("manual-provider"));

                var target = TargetResolver.ResolveRedOtter(red);
                var scan = TargetInspector.Scan(target, sb.State.Data, releases, sb.Paths.DataDir);
                var requests = new List<InstallRequest>
                {
                    fa.Request(ComponentKeys.MfgUnlocker, mfgRel),
                    fa.Request(ComponentKeys.DlssgToXefg, releases[ComponentKeys.DlssgToXefg][0])
                };
                var plan = installer.BuildPlan(target, requests, scan);
                Assert(plan.BlockKey == null, "keep plan ok: " + plan.BlockKey + " " + plan.BlockDetail);
                Assert(plan.HasConflicts, "keep plan has optional conflicts");

                var mfgPlan = plan.Components.First(c => c.ComponentKey == ComponentKeys.MfgUnlocker);
                var manualMfgConflict = mfgPlan.Conflicts.First(c => c.Path.EndsWith("MFGUnlocker.asi", StringComparison.OrdinalIgnoreCase));
                Assert(manualMfgConflict.Optional, "manual mfg conflict is optional");
                Assert(!manualMfgConflict.CheckedByDefault, "manual mfg conflict unticked by default");
                var fmPlan = plan.Components.First(c => c.ComponentKey == ComponentKeys.DlssgToXefg);
                var manualProviderConflict = fmPlan.Conflicts.First(c => c.Kind == "manual-provider");
                Assert(manualProviderConflict.Optional, "manual provider conflict is optional");
                Assert(!manualProviderConflict.CheckedByDefault, "manual provider conflict unticked by default");

                // Approve nothing (simulating all optional boxes unticked): both manual items must be preserved.
                var progress = new List<InstallProgress>();
                var outcome = installer.ExecuteAsync(plan, new List<string>(), new SyncProgress<InstallProgress>(progress.Add), CancellationToken.None).GetAwaiter().GetResult();
                Assert(outcome.AllSuccess, "keep install succeeded: " + string.Join("; ", outcome.Results.Select(r => r.ComponentKey + "=" + r.MessageKey + " " + r.Detail).ToArray()));
                Assert(File.Exists(Path.Combine(pluginDir, "MFGUnlocker-v1.8.2.asi")), "new mfg installed");
                Assert(File.Exists(Path.Combine(pluginDir, "MFGUnlocker.asi")), "manual mfg kept");
                Assert(File.Exists(manualProviderDll), "manual provider kept");
                Assert(File.Exists(Path.Combine(customDir, "dlssg-to-xefg-31-by-FakeMichau", "dlssg", ComponentNaming.ProviderDllFileName)), "new provider installed");
            }
        }

        static void TestInstallerGame()
        {
            using (var sb = new Sandbox())
            {
                var fa = new FakeAssets();
                Dictionary<string, List<ReleaseInfo>> releases;
                var mfgRel = MakeFullReleases(fa, "g", out releases);
                var client = fa.MakeClient();
                var installer = new Installer(client, sb.Paths, sb.State, sb.Log);

                var gameRoot = Path.Combine(sb.Root, "Game");
                var plugins = Path.Combine(gameRoot, "OptiScaler", "plugins");
                Directory.CreateDirectory(plugins);
                var officialBytes = MakePe(0x8664, 5);
                WriteBytes(Path.Combine(gameRoot, "PlayGame.exe"), officialBytes);
                WriteBytes(Path.Combine(gameRoot, "winmm.dll"), officialBytes);
                WriteFile(Path.Combine(gameRoot, "OptiScaler.ini"), "[Plugins]\nPath=D:\\Nope\nLoadAsiPlugins=false\n");
                WriteFile(Path.Combine(gameRoot, "amd-presr-install.txt"), "installMode=optiscaler\r\nproxy=winmm.dll\r\npluginDir=" + plugins + "\r\n");
                WriteBytes(Path.Combine(plugins, "OptiPatcher.asi"), B("optipatcher"));

                var game = new GameEntry { Id = "epic:game1", Name = "Test Game", RootPath = gameRoot, Source = "Epic" };
                var res = TargetResolver.ResolveGame(game);
                Assert(res.Eligible, "game eligible");
                var target = res.ToTarget();
                var scan = TargetInspector.Scan(target, sb.State.Data, releases, sb.Paths.DataDir);
                AssertEqual("unknown", scan.Binary.Kind, "game binary unknown");

                var requests = new List<InstallRequest>
                {
                    fa.Request(ComponentKeys.MfgUnlocker, mfgRel),
                    fa.Request(ComponentKeys.OptiCompanion, releases[ComponentKeys.OptiCompanion][0])
                };
                var plan = installer.BuildPlan(target, requests, scan);
                Assert(plan.BlockKey == null, "game plan ok: " + plan.BlockKey + " " + plan.BlockDetail);
                var approved = plan.AllConflicts().Select(c => c.Path).ToList();
                var outcome = installer.ExecuteAsync(plan, approved, null, CancellationToken.None).GetAwaiter().GetResult();
                Assert(outcome.AllSuccess, "game install success: " + string.Join("; ", outcome.Results.Select(r => r.MessageKey + " " + r.Detail).ToArray()));

                Assert(File.Exists(Path.Combine(plugins, "MFGUnlocker-v1.8.2.asi")), "game mfg installed");
                Assert(File.Exists(Path.Combine(plugins, "OptiPatcher.asi")), "game other plugin kept");
                Assert(File.ReadAllBytes(Path.Combine(gameRoot, "winmm.dll")).SequenceEqual(fa.CompanionDll), "game proxy replaced");
                Assert(!File.Exists(Path.Combine(gameRoot, "OptiScaler.dll")), "proxy keeps its own name");
                var officialSha = FileSystemUtil.Sha256Bytes(officialBytes);
                var expectedSnap = Path.Combine(sb.Paths.OfficialDir, "games", FileSystemUtil.SanitizeSegment(target.Key.Substring(5)), officialSha.Substring(0, 12), "winmm.dll");
                Assert(File.Exists(expectedSnap), "game snapshot saved at " + expectedSnap);
                Assert(File.ReadAllBytes(expectedSnap).SequenceEqual(officialBytes), "game snapshot content");
                AssertEqual("winmm.dll", sb.State.Data.FindTarget(target.Key).Proxy, "state proxy name");

                var scanAfter = TargetInspector.Scan(target, sb.State.Data, releases, sb.Paths.DataDir);
                AssertEqual("companion", scanAfter.Binary.Kind, "game binary companion after install");
                AssertEqual("mfgunlocker-v1.8.2", scanAfter.Binary.CompanionTag, "game companion tag");

                var restorePlan = RestoreService.BuildPlan(target, sb.State.Data, sb.Paths.DataDir, null, scanAfter);
                AssertEqual("restore-snapshot", restorePlan.BinaryAction, "game restore action");
                AssertEqual("winmm.dll", Path.GetFileName(restorePlan.TargetBinaryPath), "game restore keeps proxy name");
                var outcome2 = RestoreService.Execute(restorePlan, restorePlan.Items.Select(i => i.Path).ToList(), false, sb.State, sb.Log);
                Assert(outcome2.AllSuccess, "game restore success");
                Assert(File.ReadAllBytes(Path.Combine(gameRoot, "winmm.dll")).SequenceEqual(officialBytes), "game proxy restored");
                Assert(!File.Exists(Path.Combine(plugins, "MFGUnlocker-v1.8.2.asi")), "game mfg removed");
                Assert(File.Exists(Path.Combine(plugins, "OptiPatcher.asi")), "game other plugin still there");
                Assert(File.Exists(Path.Combine(gameRoot, "OptiScaler.ini")), "ini untouched");
            }
        }

        static void TestRestoreUnknown()
        {
            using (var sb = new Sandbox())
            {
                var fa = new FakeAssets();
                Dictionary<string, List<ReleaseInfo>> releases;
                var mfgRel = MakeFullReleases(fa, "u", out releases);
                var client = fa.MakeClient();
                var installer = new Installer(client, sb.Paths, sb.State, sb.Log);

                var red = Path.Combine(sb.Root, "RedOtterUnknown");
                var pluginDir = Path.Combine(red, "OptiScaler", "plugins");
                Directory.CreateDirectory(pluginDir);
                var officialBytes = MakePe(0x8664, 21);
                var companionBytes = MakePe(0x8664, 22);
                WriteBytes(Path.Combine(red, "OptiScaler.dll"), officialBytes);
                WriteBytes(Path.Combine(red, "RedOtter.exe"), officialBytes);
                WriteBytes(Path.Combine(red, "Setup.ps1"), officialBytes);
                var target = TargetResolver.ResolveRedOtter(red);

                // Install companion, then put back an "unknown" binary (simulate manual replacement)
                var scan = TargetInspector.Scan(target, sb.State.Data, releases, sb.Paths.DataDir);
                var request = fa.Request(ComponentKeys.OptiCompanion, releases[ComponentKeys.OptiCompanion][0]);
                var plan = installer.BuildPlan(target, new List<InstallRequest> { request }, scan);
                Assert(plan.BlockKey == null, "companion plan ok: " + plan.BlockKey);
                installer.ExecuteAsync(plan, plan.AllConflicts().Select(c => c.Path).ToList(), null, CancellationToken.None).GetAwaiter().GetResult();
                Assert(File.ReadAllBytes(Path.Combine(red, "OptiScaler.dll")).SequenceEqual(fa.CompanionDll), "companion installed");

                var unknownBytes = MakePe(0x8664, 99);
                WriteBytes(Path.Combine(red, "OptiScaler.dll"), unknownBytes);
                var scanUnknown = TargetInspector.Scan(target, sb.State.Data, releases, sb.Paths.DataDir);
                AssertEqual("unknown", scanUnknown.Binary.Kind, "manual binary is unknown");
                var rp = RestoreService.BuildPlan(target, sb.State.Data, sb.Paths.DataDir, red, scanUnknown);
                AssertEqual("skip-unknown", rp.BinaryAction, "unknown not overwritten automatically");
                Assert(rp.OfferOptionalSnapshot && rp.SnapshotPath != null, "optional snapshot offered");

                // Without optional snapshot: binary unchanged
                RestoreService.Execute(rp, new List<string>(), false, sb.State, sb.Log);
                Assert(File.ReadAllBytes(Path.Combine(red, "OptiScaler.dll")).SequenceEqual(unknownBytes), "unknown binary untouched");

                // With optional snapshot: binary restored from snapshot
                var rp2 = RestoreService.BuildPlan(target, sb.State.Data, sb.Paths.DataDir, red, TargetInspector.Scan(target, sb.State.Data, releases, sb.Paths.DataDir));
                RestoreService.Execute(rp2, new List<string>(), true, sb.State, sb.Log);
                Assert(File.ReadAllBytes(Path.Combine(red, "OptiScaler.dll")).SequenceEqual(officialBytes), "optional snapshot restored binary");
            }
        }

        static void TestProcessDetector()
        {
            var root = Path.Combine(Path.GetTempPath(), "mfg-proc-root");
            Assert(ProcessDetector.IsPathUnder(root, Path.Combine(root, "sub", "game.exe")), "path under root");
            Assert(ProcessDetector.IsPathUnder(root, Path.Combine(root, "game.exe")), "direct child under root");
            Assert(!ProcessDetector.IsPathUnder(root, root + "Extra\\game.exe"), "sibling prefix not matched");
            Assert(!ProcessDetector.IsPathUnder(root, Path.Combine(root, "..", "other", "game.exe")), "parent escape not matched");
            Assert(!ProcessDetector.IsPathUnder(root, root), "root itself not matched");

            // Real process check: the current test executable lives inside its own directory.
            var exe = Process.GetCurrentProcess().MainModule.FileName;
            var exeDir = Path.GetDirectoryName(exe);
            var found = ProcessDetector.FindProcessesUnder(exeDir);
            Assert(found.Any(p => string.Equals(p, exe, StringComparison.OrdinalIgnoreCase)), "current test process detected under its folder");
        }

        // ---------------------------------------------------------------- i18n

        static string FindRepoRoot()
        {
            var candidates = new List<string>();
            candidates.Add(Directory.GetCurrentDirectory());
            candidates.Add(AppDomain.CurrentDomain.BaseDirectory);
            foreach (var start in candidates)
            {
                var dir = start;
                for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
                {
                    if (File.Exists(Path.Combine(dir, "src", "MFG-AutoUpgrade", "i18n", "zh-CN.json"))) return dir;
                    var parent = Path.GetDirectoryName(dir);
                    if (parent == dir) break;
                    dir = parent;
                }
            }
            throw new Exception("Repository root with src/MFG-AutoUpgrade/i18n not found");
        }

        static void TestIniReferences()
        {
            var dir = Path.Combine(Path.GetTempPath(), "mfg-test-ini-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var ini = Path.Combine(dir, "OptiScaler.ini");
                WriteFile(ini,
                    "[FrameGen]\r\nFGOutput=FlipMeter\r\nFGNvngxReplacement=dlssg-to-xefg-36-by-FakeMichau\r\n" +
                    "[Plugin.dlssg-to-xefg-36-by-FakeMichau]\r\nKey=1\r\n" +
                    "[Plugin.MFGUnlocker-v1.8.1]\r\nFoo=bar\r\nNote=MFGUnlocker-v1.8.10\r\n");
                var renames = new List<IniPluginRename>
                {
                    new IniPluginRename { OldName = "dlssg-to-xefg-36-by-FakeMichau", NewName = "dlssg-to-xefg-37-by-FakeMichau" },
                    new IniPluginRename { OldName = "MFGUnlocker-v1.8.1", NewName = "MFGUnlocker-v1.8.2" }
                };
                Assert(OptiScalerIniReferences.UpdatePluginReferences(ini, renames, null), "ini references updated");
                var text = File.ReadAllText(ini);
                Assert(text.Contains("FGNvngxReplacement=dlssg-to-xefg-37-by-FakeMichau"), "value reference updated");
                Assert(text.Contains("[Plugin.dlssg-to-xefg-37-by-FakeMichau]"), "provider section renamed");
                Assert(text.Contains("[Plugin.MFGUnlocker-v1.8.2]"), "mfg section renamed");
                Assert(text.Contains("MFGUnlocker-v1.8.10"), "similar longer name untouched");
                Assert(!text.Contains("dlssg-to-xefg-36-by-FakeMichau"), "old provider name gone");
                Assert(!OptiScalerIniReferences.UpdatePluginReferences(ini, renames, null), "second update has nothing to change");
                Assert(!OptiScalerIniReferences.UpdatePluginReferences(Path.Combine(dir, "missing.ini"), renames, null), "missing ini ignored");

                // Downgrade: references to the newer installed version also move to the older newly installed version.
                var downgradeIni = Path.Combine(dir, "OptiScaler-down.ini");
                WriteFile(downgradeIni, "[Plugin.MFGUnlocker-v1.8.2]\r\nFGNvngxReplacement=dlssg-to-xefg-37-by-FakeMichau\r\n");
                var downgrades = new List<IniPluginRename>
                {
                    new IniPluginRename { OldName = "MFGUnlocker-v1.8.2", NewName = "MFGUnlocker-v1.8.1" },
                    new IniPluginRename { OldName = "dlssg-to-xefg-37-by-FakeMichau", NewName = "dlssg-to-xefg-36-by-FakeMichau" }
                };
                Assert(OptiScalerIniReferences.UpdatePluginReferences(downgradeIni, downgrades, null), "downgrade references updated");
                var downText = File.ReadAllText(downgradeIni);
                Assert(downText.Contains("[Plugin.MFGUnlocker-v1.8.1]"), "mfg downgrade section renamed");
                Assert(downText.Contains("FGNvngxReplacement=dlssg-to-xefg-36-by-FakeMichau"), "provider downgrade value updated");
            }
            finally
            {
                try { FileSystemUtil.DeleteDirectory(dir); } catch { }
            }
        }

        static void TestI18n()
        {
            var root = FindRepoRoot();
            var zhPath = Path.Combine(root, "src", "MFG-AutoUpgrade", "i18n", "zh-CN.json");
            var enPath = Path.Combine(root, "src", "MFG-AutoUpgrade", "i18n", "en-US.json");
            var zh = Json.AsObject(Json.Parse(File.ReadAllText(zhPath, Encoding.UTF8)));
            var en = Json.AsObject(Json.Parse(File.ReadAllText(enPath, Encoding.UTF8)));
            Assert(zh != null && en != null, "language files parse");
            Assert(zh.Count > 50, "zh has keys");
            foreach (var kv in zh)
            {
                var val = kv.Value as string;
                Assert(!string.IsNullOrEmpty(val), "zh empty value for " + kv.Key);
                Assert(en.ContainsKey(kv.Key), "en-US missing key " + kv.Key);
                var enVal = en[kv.Key] as string;
                Assert(!string.IsNullOrEmpty(enVal), "en empty value for " + kv.Key);
                // Placeholder count must match between languages.
                var zhCount = Regex.Matches(val, @"\{\d+\}").Count;
                var enCount = Regex.Matches(enVal, @"\{\d+\}").Count;
                AssertEqual(zhCount, enCount, "placeholder count mismatch for " + kv.Key);
            }
            foreach (var kv in en)
            {
                Assert(zh.ContainsKey(kv.Key), "zh-CN missing key " + kv.Key);
            }

            // Every key referenced from code / XAML must exist in both language files.
            var srcDir = Path.Combine(root, "src", "MFG-AutoUpgrade");
            var missing = new SortedSet<string>();
            var literalKeyRegex = new Regex("\"(error|result|restore|reason|component)\\.[A-Za-z0-9_.]+\"");
            var tCallRegex = new Regex("\\bT\\(\\s*\"([A-Za-z0-9_.\\-]+)\"");
            var xamlBindingRegex = new Regex("\\{Binding\\s+\\[([A-Za-z0-9_.\\-]+)\\]");
            foreach (var file in Directory.GetFiles(srcDir, "*.*", SearchOption.AllDirectories))
            {
                var ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext != ".cs" && ext != ".xaml") continue;
                var full = Path.GetFullPath(file);
                if (full.IndexOf(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (full.IndexOf(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) >= 0) continue;
                var text = File.ReadAllText(file, Encoding.UTF8);
                foreach (Match m in literalKeyRegex.Matches(text))
                {
                    var key = m.Value.Trim('"');
                    if (!zh.ContainsKey(key)) missing.Add(key + " (" + Path.GetFileName(file) + ")");
                }
                if (ext == ".cs")
                {
                    foreach (Match m in tCallRegex.Matches(text))
                    {
                        var key = m.Groups[1].Value;
                        if (key.Contains(" ") || key.EndsWith(".", StringComparison.Ordinal)) continue;
                        if (!zh.ContainsKey(key)) missing.Add(key + " (" + Path.GetFileName(file) + ")");
                    }
                }
                else
                {
                    foreach (Match m in xamlBindingRegex.Matches(text))
                    {
                        var key = m.Groups[1].Value;
                        if (!zh.ContainsKey(key)) missing.Add(key + " (" + Path.GetFileName(file) + ")");
                    }
                }
            }
            Assert(missing.Count == 0, "missing i18n keys referenced by source: " + string.Join(", ", missing.ToArray()));

            // Language detection
            AssertEqual("zh-CN", I18n.Detect("zh-CN"), "zh detection");
            AssertEqual("zh-CN", I18n.Detect("zh-TW"), "zh-TW maps to simplified");
            AssertEqual("en-US", I18n.Detect("en-GB"), "en detection");
            AssertEqual("en-US", I18n.Detect("ja-JP"), "other languages -> English");
        }
    }

    /// <summary>Synchronous IProgress implementation for deterministic tests.</summary>
    internal sealed class SyncProgress<T> : IProgress<T>
    {
        readonly Action<T> _handler;
        public SyncProgress(Action<T> handler) { _handler = handler; }
        public void Report(T value) { _handler(value); }
    }
}
