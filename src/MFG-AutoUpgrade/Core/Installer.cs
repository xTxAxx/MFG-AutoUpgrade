using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;

namespace MFG.AutoUpgrade.Core
{
    public class InstallRequest
    {
        public string ComponentKey = "";
        public ReleaseInfo Release;
        public ReleaseAsset Asset;
        public string Tag = "";
        public string TargetFileName = "";
    }

    public class ConflictItem
    {
        public string ComponentKey = "";
        public string Path = "";
        public bool IsDirectory;
        public bool Optional;
        public bool CheckedByDefault = true;
        public string Kind = ""; // old-asi | old-asi-manual | old-provider | manual-provider | replace-binary
        public string ExistingVersion = "";
        public bool ExistingManual;
        public string NewVersion = "";

        public string Key { get { return ComponentKey + "|" + Path; } }
    }

    public class PlannedComponent
    {
        public string ComponentKey = "";
        public ReleaseInfo Release;
        public ReleaseAsset Asset;
        public string Tag = "";
        public string Action = "install"; // install | skip-same
        public bool AlreadySame;
        public string TargetPath = "";
        public bool ExistingIsCompanion;
        public string ExistingVersion = "";
        public List<ConflictItem> Conflicts = new List<ConflictItem>();
        public string ErrorKey;
        public string ErrorDetail;
    }

    public class InstallPlan
    {
        public InstallTarget Target;
        public List<PlannedComponent> Components = new List<PlannedComponent>();
        public string BlockKey;
        public string BlockDetail;

        public bool HasWork
        {
            get
            {
                foreach (var c in Components) if (c.ErrorKey == null && c.Action == "install") return true;
                return false;
            }
        }

        public List<ConflictItem> AllConflicts()
        {
            var list = new List<ConflictItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in Components)
            {
                foreach (var conflict in c.Conflicts)
                {
                    if (seen.Add(conflict.Path)) list.Add(conflict);
                }
            }
            return list;
        }

        public bool HasConflicts
        {
            get
            {
                foreach (var c in Components) if (c.Conflicts.Count > 0 && c.Action == "install" && c.ErrorKey == null) return true;
                return false;
            }
        }
    }

    public class InstallProgress
    {
        public string Stage = ""; // download | extract | write
        public string ComponentKey = "";
        public string AssetName = "";
        public long BytesReceived;
        public long? TotalBytes;
    }

    public class InstallResult
    {
        public string ComponentKey = "";
        public bool Success;
        public bool Skipped;
        public string MessageKey = "";
        public string Detail = "";
        public string Tag = "";
        public string TargetPath = "";
    }

    public class InstallOutcome
    {
        public List<InstallResult> Results = new List<InstallResult>();
        public bool AllSuccess
        {
            get
            {
                foreach (var r in Results) if (!r.Success) return false;
                return true;
            }
        }
    }

    public class Installer
    {
        readonly GitHubClient _client;
        readonly AppPaths _paths;
        readonly StateStore _state;
        readonly AppLogger _log;

        public Installer(GitHubClient client, AppPaths paths, StateStore state, AppLogger log)
        {
            _client = client;
            _paths = paths;
            _state = state;
            _log = log;
        }

        // ----------------------------------------------------------------- planning

        public InstallPlan BuildPlan(InstallTarget target, IList<InstallRequest> requests, TargetScan scan)
        {
            var plan = new InstallPlan { Target = target };
            if (target == null || string.IsNullOrEmpty(target.Root))
            {
                plan.BlockKey = "error.target.missing";
                return plan;
            }
            if (!Directory.Exists(target.Root))
            {
                plan.BlockKey = "error.target.rootMissing";
                plan.BlockDetail = target.Root;
                return plan;
            }
            if (requests == null || requests.Count == 0)
            {
                plan.BlockKey = "error.install.nothingSelected";
                return plan;
            }

            foreach (var request in requests)
            {
                var comp = new PlannedComponent
                {
                    ComponentKey = request.ComponentKey,
                    Release = request.Release,
                    Asset = request.Asset,
                    Tag = (request.Tag ?? "").Trim()
                };
                plan.Components.Add(comp);
                if (request.Asset == null || request.Release == null)
                {
                    comp.ErrorKey = "error.asset.missingRelease";
                    continue;
                }
                if (request.ComponentKey == ComponentKeys.MfgUnlocker) PlanMfg(target, comp, request);
                else if (request.ComponentKey == ComponentKeys.DlssgToXefg || request.ComponentKey == ComponentKeys.XefgAco) PlanProvider(target, comp, request);
                else if (request.ComponentKey == ComponentKeys.OptiCompanion) PlanCompanion(target, comp, request, scan);
                else comp.ErrorKey = "error.asset.unknownComponent";
            }

            foreach (var comp in plan.Components)
            {
                if (comp.ErrorKey != null)
                {
                    plan.BlockKey = comp.ErrorKey;
                    plan.BlockDetail = comp.ErrorDetail;
                    return plan;
                }
            }
            if (!plan.HasWork)
            {
                plan.BlockKey = "error.install.nothingToDo";
                return plan;
            }

            // Game must not be running while writing into its folder.
            if (target.Kind == "game")
            {
                var running = ProcessDetector.FindProcessesUnder(target.Root);
                if (running.Count > 0)
                {
                    plan.BlockKey = "error.gameRunning";
                    plan.BlockDetail = string.Join("\n", running.ToArray());
                    return plan;
                }
            }

            // Permission probe on every directory we are going to write into.
            var dirs = new List<string>();
            foreach (var comp in plan.Components)
            {
                if (comp.ErrorKey != null || comp.Action != "install") continue;
                string dir;
                if (comp.ComponentKey == ComponentKeys.MfgUnlocker) dir = target.PluginDir;
                else if (comp.ComponentKey == ComponentKeys.OptiCompanion) dir = Path.GetDirectoryName(comp.TargetPath);
                else dir = target.CustomDir;
                if (!string.IsNullOrEmpty(dir) && !ContainsIgnoreCase(dirs, dir)) dirs.Add(dir);
            }
            foreach (var dir in dirs)
            {
                if (!FileSystemUtil.CanWriteDirectory(dir))
                {
                    plan.BlockKey = "error.permission.denied";
                    plan.BlockDetail = dir;
                    return plan;
                }
            }
            return plan;
        }

        static bool ContainsIgnoreCase(List<string> list, string value)
        {
            foreach (var item in list) if (string.Equals(item, value, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        void PlanMfg(InstallTarget target, PlannedComponent comp, InstallRequest request)
        {
            var tag = comp.Tag;
            if (!FileSystemUtil.IsSafeFileName(tag))
            {
                comp.ErrorKey = "error.asset.unsafeName";
                comp.ErrorDetail = tag;
                return;
            }
            var fileName = "MFGUnlocker-" + tag + ".asi";
            comp.TargetPath = Path.Combine(target.PluginDir, fileName);
            var existing = new List<string>();
            foreach (var file in FileSystemUtil.SafeEnumerateFiles(target.PluginDir, "*.asi"))
            {
                if (string.Equals(Path.GetFileName(file), fileName, StringComparison.OrdinalIgnoreCase)) existing.Add(file);
                else if (ComponentNaming.IsMfgAsiFileName(Path.GetFileName(file))) existing.Add(file);
            }
            existing.Sort(StringComparer.OrdinalIgnoreCase);
            if (existing.Count == 1 && string.Equals(Path.GetFileName(existing[0]), fileName, StringComparison.OrdinalIgnoreCase) && File.Exists(existing[0]))
            {
                comp.Action = "skip-same";
                comp.AlreadySame = true;
                return;
            }
            comp.Action = "install";
            foreach (var file in existing)
            {
                var name = Path.GetFileName(file);
                string oldTag;
                bool versioned = ComponentNaming.TryParseMfgTag(name, out oldTag);
                comp.Conflicts.Add(new ConflictItem
                {
                    ComponentKey = comp.ComponentKey,
                    Path = file,
                    IsDirectory = false,
                    Optional = !versioned,
                    CheckedByDefault = false,
                    Kind = versioned ? "old-asi" : "old-asi-manual",
                    ExistingVersion = versioned ? oldTag : "",
                    ExistingManual = !versioned,
                    NewVersion = tag
                });
            }
        }

        void PlanProvider(InstallTarget target, PlannedComponent comp, InstallRequest request)
        {
            var folderName = (request.TargetFileName ?? "").Trim();
            if (!FileSystemUtil.IsSafeFileName(folderName))
            {
                comp.ErrorKey = "error.asset.unsafeName";
                comp.ErrorDetail = folderName;
                return;
            }
            comp.TargetPath = Path.Combine(target.CustomDir, folderName);
            if (ComponentNaming.FolderContainsProviderDll(comp.TargetPath))
            {
                comp.Action = "skip-same";
                comp.AlreadySame = true;
                return;
            }
            comp.Action = "install";
            if (Directory.Exists(comp.TargetPath))
            {
                comp.Conflicts.Add(new ConflictItem
                {
                    ComponentKey = comp.ComponentKey,
                    Path = comp.TargetPath,
                    IsDirectory = true,
                    Optional = false,
                    Kind = "old-provider",
                    NewVersion = comp.Tag
                });
            }
            foreach (var dir in FileSystemUtil.SafeEnumerateDirectories(target.CustomDir))
            {
                if (FileSystemUtil.IsReparsePoint(dir)) continue;
                var name = Path.GetFileName(dir);
                if (string.Equals(name, folderName, StringComparison.OrdinalIgnoreCase)) continue;
                var parsed = ComponentNaming.ParseProviderFolder(name);
                if (parsed.KnownPattern)
                {
                    if (!string.Equals(parsed.ComponentKey, comp.ComponentKey, StringComparison.OrdinalIgnoreCase)) continue;
                    comp.Conflicts.Add(new ConflictItem
                    {
                        ComponentKey = comp.ComponentKey,
                        Path = dir,
                        IsDirectory = true,
                        Optional = false,
                        Kind = "old-provider",
                        ExistingVersion = parsed.Tag,
                        NewVersion = comp.Tag
                    });
                }
                else if (ComponentNaming.FolderContainsProviderDll(dir))
                {
                    comp.Conflicts.Add(new ConflictItem
                    {
                        ComponentKey = comp.ComponentKey,
                        Path = dir,
                        IsDirectory = true,
                        Optional = true,
                        CheckedByDefault = false,
                        Kind = "manual-provider",
                        ExistingManual = true,
                        NewVersion = comp.Tag
                    });
                }
            }
        }

        void PlanCompanion(InstallTarget target, PlannedComponent comp, InstallRequest request, TargetScan scan)
        {
            if (string.IsNullOrEmpty(target.OptiBinaryPath))
            {
                comp.ErrorKey = "error.companion.proxyUnknown";
                return;
            }
            if (!File.Exists(target.OptiBinaryPath))
            {
                comp.ErrorKey = "error.companion.binaryMissing";
                comp.ErrorDetail = target.OptiBinaryPath;
                return;
            }
            comp.TargetPath = target.OptiBinaryPath;
            var currentSha = FileSystemUtil.Sha256File(comp.TargetPath);
            var expected = request.Asset.Sha256Hex;
            comp.ExistingIsCompanion = scan != null && scan.Binary != null && scan.Binary.Kind == "companion";
            if (scan != null && scan.Binary != null)
            {
                comp.ExistingVersion = scan.Binary.CompanionTag ?? scan.Binary.PeVersion ?? "";
            }
            if (expected.Length > 0 && string.Equals(currentSha, expected, StringComparison.OrdinalIgnoreCase))
            {
                comp.Action = "skip-same";
                comp.AlreadySame = true;
                return;
            }
            comp.Action = "install";
            comp.Conflicts.Add(new ConflictItem
            {
                ComponentKey = comp.ComponentKey,
                Path = comp.TargetPath,
                IsDirectory = false,
                Optional = false,
                Kind = "replace-binary",
                ExistingVersion = comp.ExistingVersion,
                NewVersion = comp.Tag
            });
        }

        // ----------------------------------------------------------------- execution

        public async Task<InstallOutcome> ExecuteAsync(InstallPlan plan, ICollection<string> approvedPaths, IProgress<InstallProgress> progress, CancellationToken ct, bool updateIniReferences = false)
        {
            var outcome = new InstallOutcome();
            var approved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (approvedPaths != null) foreach (var p in approvedPaths) approved.Add(p);

            foreach (var comp in plan.Components)
            {
                ct.ThrowIfCancellationRequested();
                var result = new InstallResult { ComponentKey = comp.ComponentKey, Tag = comp.Tag ?? "", TargetPath = comp.TargetPath ?? "" };
                if (comp.ErrorKey != null)
                {
                    result.Success = false;
                    result.MessageKey = comp.ErrorKey;
                    result.Detail = comp.ErrorDetail ?? "";
                    outcome.Results.Add(result);
                    continue;
                }
                if (comp.Action == "skip-same")
                {
                    result.Success = true;
                    result.Skipped = true;
                    result.MessageKey = "result.skippedSame";
                    outcome.Results.Add(result);
                    continue;
                }
                try
                {
                    if (plan.Target.Kind == "game")
                    {
                        var running = ProcessDetector.FindProcessesUnder(plan.Target.Root);
                        if (running.Count > 0) throw new GameRunningException(running);
                    }
                    var written = true;
                    if (comp.ComponentKey == ComponentKeys.MfgUnlocker)
                    {
                        await InstallMfgAsync(plan, comp, approved, progress, ct).ConfigureAwait(false);
                    }
                    else if (comp.ComponentKey == ComponentKeys.OptiCompanion)
                    {
                        written = await InstallCompanionAsync(plan, comp, approved, progress, ct).ConfigureAwait(false);
                    }
                    else
                    {
                        await InstallProviderAsync(plan, comp, approved, progress, ct).ConfigureAwait(false);
                    }
                    result.Success = true;
                    result.Skipped = !written;
                    result.MessageKey = written ? "result.installed" : "result.skippedSame";
                    if (_log != null) _log.Info("Installed component " + comp.ComponentKey + " " + comp.Tag + " -> " + comp.TargetPath);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    result.Success = false;
                    result.MessageKey = ErrorKeys.For(ex);
                    result.Detail = ex.Message;
                    if (_log != null) _log.Error("Install failed for " + comp.ComponentKey, ex);
                }
                outcome.Results.Add(result);
            }
            if (updateIniReferences)
            {
                try { UpdateIniPluginReferences(plan, approved, outcome); }
                catch (Exception ex)
                {
                    if (_log != null) _log.Warn("OptiScaler.ini reference update failed: " + ex.Message);
                }
            }
            return outcome;
        }

        void UpdateIniPluginReferences(InstallPlan plan, HashSet<string> approved, InstallOutcome outcome)
        {
            if (plan == null || plan.Target == null || string.IsNullOrEmpty(plan.Target.Root)) return;
            var renames = new List<IniPluginRename>();
            foreach (var comp in plan.Components)
            {
                if (comp.ErrorKey != null || comp.Action != "install") continue;
                if (comp.ComponentKey == ComponentKeys.OptiCompanion) continue;
                // OptiScaler always identifies MFG Unlocker by the fixed name "MFGUnlocker" regardless of the .asi filename,
                // so its ini references must never be renamed to a versioned filename.
                if (comp.ComponentKey == ComponentKeys.MfgUnlocker) continue;
                bool installed = false;
                foreach (var r in outcome.Results)
                {
                    if (r != null && r.Success && string.Equals(r.ComponentKey, comp.ComponentKey, StringComparison.OrdinalIgnoreCase)) { installed = true; break; }
                }
                if (!installed) continue;
                if (string.IsNullOrEmpty(comp.TargetPath)) continue;
                string newName = comp.ComponentKey == ComponentKeys.MfgUnlocker
                    ? Path.GetFileNameWithoutExtension(Path.GetFileName(comp.TargetPath))
                    : Path.GetFileName(comp.TargetPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (string.IsNullOrEmpty(newName)) continue;
                foreach (var conflict in comp.Conflicts)
                {
                    if (conflict == null || string.IsNullOrEmpty(conflict.Path)) continue;
                    if (!approved.Contains(conflict.Path)) continue;
                    string oldName = conflict.IsDirectory
                        ? Path.GetFileName(conflict.Path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                        : Path.GetFileNameWithoutExtension(Path.GetFileName(conflict.Path));
                    if (string.IsNullOrEmpty(oldName)) continue;
                    renames.Add(new IniPluginRename { OldName = oldName, NewName = newName });
                }
            }
            if (renames.Count == 0) return;
            var iniPath = Path.Combine(plan.Target.Root, "OptiScaler.ini");
            OptiScalerIniReferences.UpdatePluginReferences(iniPath, renames, _log);
        }

        async Task DownloadAndReportAsync(ComponentDefinition def, PlannedComponent comp, IProgress<InstallProgress> progress, CancellationToken ct)
        {
            if (progress != null)
            {
                progress.Report(new InstallProgress { Stage = "download", ComponentKey = comp.ComponentKey, AssetName = comp.Asset.Name, BytesReceived = 0, TotalBytes = comp.Asset.Size > 0 ? (long?)comp.Asset.Size : null });
            }
            IProgress<DownloadProgress> wrapper = null;
            if (progress != null)
            {
                wrapper = new Progress<DownloadProgress>(delegate(DownloadProgress p)
                {
                    progress.Report(new InstallProgress { Stage = "download", ComponentKey = comp.ComponentKey, AssetName = p.AssetName, BytesReceived = p.BytesReceived, TotalBytes = p.TotalBytes });
                });
            }
            await _client.EnsureAssetAsync(def.Owner, def.Repo, comp.Tag, comp.Asset, _paths.DownloadCacheDir, wrapper, ct).ConfigureAwait(false);
        }

        void ReportStage(IProgress<InstallProgress> progress, string stage, PlannedComponent comp)
        {
            if (progress == null) return;
            progress.Report(new InstallProgress { Stage = stage, ComponentKey = comp.ComponentKey, AssetName = comp.Asset != null ? comp.Asset.Name : "" });
        }

        async Task InstallMfgAsync(InstallPlan plan, PlannedComponent comp, HashSet<string> approved, IProgress<InstallProgress> progress, CancellationToken ct)
        {
            var def = ComponentCatalog.MfgUnlocker;
            var finalName = Path.GetFileName(comp.TargetPath);
            if (!FileSystemUtil.IsSafeFileName(finalName)) throw new InvalidDataException("Unsafe target file name");
            foreach (var c in comp.Conflicts)
            {
                // Optional conflicts (unknown-version MFGUnlocker plugins) are kept when the user unticks them.
                if (c.Optional) continue;
                if (!approved.Contains(c.Path)) throw new InvalidOperationException("Conflicts were not confirmed: " + c.Path);
            }

            await DownloadAndReportAsync(def, comp, progress, ct).ConfigureAwait(false);
            ReportStage(progress, "extract", comp);

            var stageRoot = Path.Combine(Path.Combine(_paths.DataDir, "cache"), "stage");
            Directory.CreateDirectory(stageRoot);
            var extracted = Path.Combine(stageRoot, Guid.NewGuid().ToString("N") + ".dll");
            string destTemp = null;
            try
            {
                EnsureCacheFile(def, comp);
                ExtractMfgDll(TempZipPath(def, comp), extracted);
                if (!PeUtil.IsValidPe64(extracted)) throw new InvalidDataException("MFGUnlocker.dll is not a valid x64 PE binary");
                ct.ThrowIfCancellationRequested();
                ReportStage(progress, "write", comp);
                var pluginDir = plan.Target.PluginDir;
                Directory.CreateDirectory(pluginDir);
                destTemp = Path.Combine(pluginDir, "." + finalName + ".stage-" + Guid.NewGuid().ToString("N"));
                File.Copy(extracted, destTemp, true);

                // Remove only the conflicting MFGUnlocker*.asi files that were confirmed; unticked optional ones are kept.
                ct.ThrowIfCancellationRequested();
                foreach (var c in comp.Conflicts)
                {
                    if (c.Optional && !approved.Contains(c.Path)) continue;
                    if (File.Exists(c.Path)) File.Delete(c.Path);
                }
                if (File.Exists(comp.TargetPath)) File.Delete(comp.TargetPath);
                File.Move(destTemp, comp.TargetPath);
                destTemp = null;
                RecordComponent(plan.Target, ComponentKeys.MfgUnlocker, new ComponentRecord
                {
                    Tag = comp.Tag,
                    Asset = comp.Asset.Name,
                    File = finalName,
                    Sha256 = FileSystemUtil.Sha256File(comp.TargetPath),
                    InstalledAt = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture)
                });
                _state.Save();
            }
            finally
            {
                try { if (destTemp != null && File.Exists(destTemp)) File.Delete(destTemp); } catch { }
                try { if (File.Exists(extracted)) File.Delete(extracted); } catch { }
            }
        }

        string TempZipPath(ComponentDefinition def, PlannedComponent comp)
        {
            var tagSegment = FileSystemUtil.SanitizeSegment(comp.Tag);
            return Path.Combine(Path.Combine(Path.Combine(Path.Combine(_paths.DownloadCacheDir, def.Owner), def.Repo), tagSegment), comp.Asset.Name);
        }

        void EnsureCacheFile(ComponentDefinition def, PlannedComponent comp)
        {
            var path = TempZipPath(def, comp);
            if (!File.Exists(path)) throw new FileNotFoundException("Downloaded asset missing from cache", path);
        }

        static void ExtractMfgDll(string zipPath, string destinationFile)
        {
            using (var fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
            {
                var entries = ZipUtil.ReadSafeEntries(zip);
                ZipEntryItem found = null;
                foreach (var item in entries)
                {
                    if (string.Equals(item.RelativePath, "MFGUnlocker.dll", StringComparison.OrdinalIgnoreCase)) { found = item; break; }
                }
                if (found == null) throw new FileNotFoundException("MFGUnlocker.dll was not found in the selected asset");
                long total = 0;
                ZipUtil.ExtractEntry(found.Entry, destinationFile, ref total);
            }
        }

        async Task InstallProviderAsync(InstallPlan plan, PlannedComponent comp, HashSet<string> approved, IProgress<InstallProgress> progress, CancellationToken ct)
        {
            var def = ComponentCatalog.Get(comp.ComponentKey);
            var folder = comp.TargetPath;
            var folderName = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (!FileSystemUtil.IsSafeFileName(folderName)) throw new InvalidDataException("Unsafe target folder name");
            foreach (var c in comp.Conflicts)
            {
                // Optional conflicts (manually installed providers) are simply kept when the user unticks them.
                if (c.Optional) continue;
                if (!approved.Contains(c.Path)) throw new InvalidOperationException("Conflicts were not confirmed: " + c.Path);
            }
            await DownloadAndReportAsync(def, comp, progress, ct).ConfigureAwait(false);
            ReportStage(progress, "extract", comp);
            EnsureCacheFile(def, comp);

            var customDir = plan.Target.CustomDir;
            Directory.CreateDirectory(customDir);
            var stage = Path.Combine(customDir, "." + folderName + ".stage-" + Guid.NewGuid().ToString("N"));
            try
            {
                ExtractProviderZip(comp.ComponentKey, TempZipPath(def, comp), stage);
                ct.ThrowIfCancellationRequested();
                ReportStage(progress, "write", comp);
                foreach (var c in comp.Conflicts)
                {
                    if (c.Optional && !approved.Contains(c.Path)) continue;
                    if (c.IsDirectory) FileSystemUtil.DeleteDirectory(c.Path);
                    else if (File.Exists(c.Path)) File.Delete(c.Path);
                }
                if (Directory.Exists(folder)) FileSystemUtil.DeleteDirectory(folder);
                Directory.Move(stage, folder);
                RecordComponent(plan.Target, comp.ComponentKey, new ComponentRecord
                {
                    Tag = comp.Tag,
                    Asset = comp.Asset.Name,
                    Folder = folderName,
                    InstalledAt = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture)
                });
                _state.Save();
            }
            finally
            {
                try { if (Directory.Exists(stage)) FileSystemUtil.DeleteDirectory(stage); } catch { }
            }
        }

        static void ExtractProviderZip(string componentKey, string zipPath, string stageDir)
        {
            Directory.CreateDirectory(stageDir);
            using (var fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
            {
                var entries = ZipUtil.ReadSafeEntries(zip);
                long total = 0;
                if (componentKey == ComponentKeys.DlssgToXefg) ExtractFakeMichau(entries, stageDir, ref total);
                else ExtractXefg(entries, stageDir, ref total);
            }
            var dll = Path.Combine(Path.Combine(stageDir, "dlssg"), ComponentNaming.ProviderDllFileName);
            if (!File.Exists(dll)) throw new InvalidDataException("Provider DLL missing after extraction");
            if (!PeUtil.HasMzHeader(dll)) throw new InvalidDataException("Provider DLL is not a valid PE binary");
        }

        static void ExtractFakeMichau(List<ZipEntryItem> entries, string stageDir, ref long total)
        {
            ZipEntryItem dllItem = null;
            string prefix = null;
            foreach (var item in entries)
            {
                var lower = item.RelativePath.ToLowerInvariant();
                if (lower == "dlssg/" + ComponentNaming.ProviderDllFileName.ToLowerInvariant())
                {
                    dllItem = item;
                    prefix = "";
                    break;
                }
                var suffix = "/dlssg/" + ComponentNaming.ProviderDllFileName.ToLowerInvariant();
                if (lower.EndsWith(suffix, StringComparison.Ordinal))
                {
                    dllItem = item;
                    prefix = item.RelativePath.Substring(0, item.RelativePath.Length - suffix.Length + 1);
                    break;
                }
            }
            if (dllItem == null) throw new FileNotFoundException("dlssg_to_xefg_intel_is_better.dll was not found in the selected asset");
            if (prefix != null)
            {
                var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in entries)
                {
                    if (item.RelativePath.Length <= prefix.Length) continue;
                    if (!item.RelativePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    var rel = item.RelativePath.Substring(prefix.Length);
                    if (rel.Length == 0) continue;
                    if (!written.Add(rel)) continue;
                    ZipUtil.ExtractToRelative(stageDir, rel, item.Entry, ref total);
                }
                return;
            }
            // Fallback when the archive has no dlssg/ folder layer.
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in entries)
            {
                var isDll = item.RelativePath.EndsWith("/" + ComponentNaming.ProviderDllFileName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(item.RelativePath, ComponentNaming.ProviderDllFileName, StringComparison.OrdinalIgnoreCase);
                var rel = isDll ? "dlssg/" + ComponentNaming.ProviderDllFileName : FileSystemUtil.SanitizeSegment(Path.GetFileName(item.RelativePath));
                if (!used.Add(rel)) continue;
                ZipUtil.ExtractToRelative(stageDir, rel, item.Entry, ref total);
            }
        }

        static void ExtractXefg(List<ZipEntryItem> entries, string stageDir, ref long total)
        {
            var hasDll = false;
            foreach (var item in entries)
            {
                if (string.Equals(Path.GetFileName(item.RelativePath), ComponentNaming.ProviderDllFileName, StringComparison.OrdinalIgnoreCase)) { hasDll = true; break; }
            }
            if (!hasDll) throw new FileNotFoundException("dlssg_to_xefg_intel_is_better.dll was not found in the selected asset");
            foreach (var item in entries)
            {
                var fileName = Path.GetFileName(item.RelativePath);
                string rel;
                if (string.Equals(fileName, ComponentNaming.ProviderDllFileName, StringComparison.OrdinalIgnoreCase))
                    rel = "dlssg/" + ComponentNaming.ProviderDllFileName;
                else
                    rel = "dlssg/" + item.RelativePath;
                ZipUtil.ExtractToRelative(stageDir, rel, item.Entry, ref total);
            }
        }

        async Task<bool> InstallCompanionAsync(InstallPlan plan, PlannedComponent comp, HashSet<string> approved, IProgress<InstallProgress> progress, CancellationToken ct)
        {
            var def = ComponentCatalog.OptiCompanion;
            var targetPath = comp.TargetPath;
            if (string.IsNullOrEmpty(targetPath)) throw new InvalidDataException("Missing OptiScaler binary path");
            if (!File.Exists(targetPath)) throw new FileNotFoundException("OptiScaler binary not found", targetPath);
            foreach (var c in comp.Conflicts)
            {
                if (!approved.Contains(c.Path)) throw new InvalidOperationException("Conflicts were not confirmed: " + c.Path);
            }
            await DownloadAndReportAsync(def, comp, progress, ct).ConfigureAwait(false);
            var cachePath = TempZipPath(def, comp);
            if (!File.Exists(cachePath)) throw new FileNotFoundException("Downloaded asset missing from cache", cachePath);
            if (!PeUtil.HasMzHeader(cachePath)) throw new InvalidDataException("Downloaded OptiScaler.dll is not a valid PE file");
            var downloadedSha = FileSystemUtil.Sha256File(cachePath);
            var currentSha = FileSystemUtil.Sha256File(targetPath);

            var record = _state.Data.GetOrCreateTarget(plan.Target.Key, plan.Target.Kind);
            if (plan.Target.Kind == "game")
            {
                record.GameRoot = plan.Target.Root;
                record.Proxy = plan.Target.ProxyName ?? "";
            }

            if (string.Equals(currentSha, downloadedSha, StringComparison.OrdinalIgnoreCase))
            {
                // Same build already in place: remember it but do not rewrite.
                RecordComponent(plan.Target, ComponentKeys.OptiCompanion, new ComponentRecord
                {
                    Tag = comp.Tag,
                    Asset = comp.Asset.Name,
                    Target = Path.GetFileName(targetPath),
                    Sha256 = downloadedSha,
                    InstalledAt = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture)
                });
                _state.Data.KnownCompanionDigests[comp.Tag] = downloadedSha;
                _state.Save();
                return false;
            }

            bool currentIsCompanion = comp.ExistingIsCompanion || IsKnownCompanionHash(currentSha);
            if (!currentIsCompanion)
            {
                var existingSnapshot = record.OfficialSnapshot;
                bool snapshotUsable = existingSnapshot != null && !string.IsNullOrEmpty(existingSnapshot.RelativePath)
                    && !string.IsNullOrEmpty(existingSnapshot.Sha256)
                    && string.Equals(existingSnapshot.Sha256, currentSha, StringComparison.OrdinalIgnoreCase)
                    && File.Exists(SnapshotFullPath(existingSnapshot.RelativePath));
                if (!snapshotUsable)
                {
                    string rel;
                    if (plan.Target.Kind == "redotter")
                    {
                        rel = "redotter/" + currentSha + "/OptiScaler.dll";
                    }
                    else
                    {
                        var gameDir = FileSystemUtil.SanitizeSegment(plan.Target.Key.StartsWith("game:", StringComparison.OrdinalIgnoreCase) ? plan.Target.Key.Substring(5) : plan.Target.Key);
                        var hashPart = currentSha.Length >= 12 ? currentSha.Substring(0, 12) : currentSha;
                        rel = "games/" + gameDir + "/" + hashPart + "/" + Path.GetFileName(targetPath);
                    }
                    var full = SnapshotFullPath(rel);
                    if (!File.Exists(full))
                    {
                        FileSystemUtil.CopyFileAtomic(targetPath, full);
                        var snapSha = FileSystemUtil.Sha256File(full);
                        if (!string.Equals(snapSha, currentSha, StringComparison.OrdinalIgnoreCase))
                        {
                            try { File.Delete(full); } catch { }
                            throw new IOException("Official OptiScaler snapshot verification failed");
                        }
                    }
                    record.OfficialSnapshot = new SnapshotRecord { RelativePath = rel, Sha256 = currentSha };
                    _state.Save();
                }
            }

            ct.ThrowIfCancellationRequested();
            ReportStage(progress, "write", comp);
            var dir = Path.GetDirectoryName(targetPath);
            var temp = Path.Combine(dir, "." + Path.GetFileName(targetPath) + ".stage-" + Guid.NewGuid().ToString("N"));
            try
            {
                File.Copy(cachePath, temp, true);
                FileSystemUtil.AtomicReplace(temp, targetPath);
                temp = null;
            }
            finally
            {
                try { if (temp != null && File.Exists(temp)) File.Delete(temp); } catch { }
            }

            RecordComponent(plan.Target, ComponentKeys.OptiCompanion, new ComponentRecord
            {
                Tag = comp.Tag,
                Asset = comp.Asset.Name,
                Target = Path.GetFileName(targetPath),
                Sha256 = downloadedSha,
                InstalledAt = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture)
            });
            _state.Data.KnownCompanionDigests[comp.Tag] = downloadedSha;
            _state.Save();
            return true;
        }

        bool IsKnownCompanionHash(string sha)
        {
            if (string.IsNullOrEmpty(sha)) return false;
            foreach (var pair in _state.Data.KnownCompanionDigests)
            {
                if (string.Equals(pair.Value, sha, StringComparison.OrdinalIgnoreCase)) return true;
            }
            foreach (var target in _state.Data.Targets.Values)
            {
                if (target == null || target.Components == null) continue;
                ComponentRecord comp;
                if (target.Components.TryGetValue(ComponentKeys.OptiCompanion, out comp) && comp != null
                    && string.Equals(comp.Sha256, sha, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        string SnapshotFullPath(string relativePath)
        {
            return Path.Combine(_paths.OfficialDir, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        void RecordComponent(InstallTarget target, string componentKey, ComponentRecord record)
        {
            var targetRecord = _state.Data.GetOrCreateTarget(target.Key, target.Kind);
            if (target.Kind == "game")
            {
                targetRecord.GameRoot = target.Root;
                targetRecord.Proxy = target.ProxyName ?? "";
            }
            targetRecord.Components[componentKey] = record;
        }
    }
}
