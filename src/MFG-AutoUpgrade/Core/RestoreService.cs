using System;
using System.Collections.Generic;
using System.IO;

namespace MFG.AutoUpgrade.Core
{
    public class RestoreItem
    {
        public string Path = "";
        public bool IsDirectory;
        public string Kind = ""; // mfg-asi | mfg-asi-manual | provider | manual-provider
        public string Version = "";
        public bool IsManual;
    }

    public class RestorePlan
    {
        public InstallTarget Target;
        public string BlockKey;
        public string BlockDetail;
        public string BinaryKind = "missing";
        public string BinaryAction = ""; // restore-snapshot | copy-from-redotter | skip-official | no-snapshot | skip-unknown | skip-missing
        public string BinarySourcePath;
        public string SnapshotPath;
        public string TargetBinaryPath;
        public bool OfferOptionalSnapshot;
        public string BinaryMessageKey = "";
        public string BinaryExistingVersion = "";
        public List<RestoreItem> Items = new List<RestoreItem>();
    }

    public class RestoreResultItem
    {
        public string MessageKey = "";
        public string Detail = "";
        public bool Success = true;
    }

    public class RestoreOutcome
    {
        public List<RestoreResultItem> Results = new List<RestoreResultItem>();
        public bool AllSuccess
        {
            get
            {
                foreach (var r in Results) if (!r.Success) return false;
                return true;
            }
        }
    }

    public static class RestoreService
    {
        public static RestorePlan BuildPlan(InstallTarget target, StateData state, string dataDir, string redOtterDir, TargetScan scan)
        {
            var plan = new RestorePlan { Target = target };
            if (target == null || string.IsNullOrEmpty(target.Root) || !Directory.Exists(target.Root))
            {
                plan.BlockKey = "error.target.rootMissing";
                plan.BlockDetail = target != null ? target.Root : "";
                return plan;
            }
            if (scan == null) scan = TargetInspector.Scan(target, state, null, dataDir, redOtterDir);

            // Removable MFG files and folders
            foreach (var mfg in scan.MfgInstallations)
            {
                plan.Items.Add(new RestoreItem
                {
                    Path = mfg.FullPath,
                    IsDirectory = false,
                    Kind = mfg.Versioned ? "mfg-asi" : "mfg-asi-manual",
                    Version = mfg.Tag ?? "",
                    IsManual = !mfg.Versioned
                });
            }
            foreach (var provider in scan.Providers)
            {
                if (provider.KnownPattern)
                {
                    plan.Items.Add(new RestoreItem
                    {
                        Path = provider.FullPath,
                        IsDirectory = true,
                        Kind = "provider",
                        Version = provider.Tag ?? ""
                    });
                }
                else if (provider.HasDll)
                {
                    plan.Items.Add(new RestoreItem
                    {
                        Path = provider.FullPath,
                        IsDirectory = true,
                        Kind = "manual-provider",
                        IsManual = true
                    });
                }
            }

            // Binary state
            plan.TargetBinaryPath = target.OptiBinaryPath ?? "";
            var record = state != null ? state.FindTarget(target.Key) : null;
            string snapshotFull = null;
            if (record != null && record.OfficialSnapshot != null && !string.IsNullOrEmpty(record.OfficialSnapshot.RelativePath)
                && !string.IsNullOrEmpty(dataDir))
            {
                var candidate = Path.Combine(Path.Combine(dataDir, "official"), record.OfficialSnapshot.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate)) snapshotFull = candidate;
            }
            plan.SnapshotPath = snapshotFull;
            plan.BinaryKind = scan.Binary != null ? scan.Binary.Kind : "missing";
            plan.BinaryExistingVersion = scan.Binary != null
                ? (!string.IsNullOrEmpty(scan.Binary.CompanionTag) ? scan.Binary.CompanionTag : scan.Binary.PeVersion)
                : "";

            if (plan.BinaryKind == "missing" || string.IsNullOrEmpty(plan.TargetBinaryPath))
            {
                plan.BinaryAction = "skip-missing";
                plan.BinaryMessageKey = "restore.binary.missing";
            }
            else if (plan.BinaryKind == "official")
            {
                plan.BinaryAction = "skip-official";
                plan.BinaryMessageKey = "restore.binary.official";
            }
            else if (plan.BinaryKind == "companion")
            {
                if (snapshotFull != null)
                {
                    plan.BinaryAction = "restore-snapshot";
                    plan.BinarySourcePath = snapshotFull;
                    plan.BinaryMessageKey = "restore.binary.restoreSnapshot";
                }
                else
                {
                    var fallback = FindOfficialRedOtterBinary(state, dataDir, redOtterDir, target);
                    if (fallback != null)
                    {
                        plan.BinaryAction = "copy-from-redotter";
                        plan.BinarySourcePath = fallback;
                        plan.BinaryMessageKey = "restore.binary.copyFromRedOtter";
                    }
                    else
                    {
                        plan.BinaryAction = "no-snapshot";
                        plan.BinaryMessageKey = "restore.binary.noSnapshot";
                    }
                }
            }
            else
            {
                plan.BinaryAction = "skip-unknown";
                if (snapshotFull != null)
                {
                    plan.BinaryMessageKey = "restore.binary.unknownWithSnapshot";
                    plan.OfferOptionalSnapshot = true;
                }
                else
                {
                    plan.BinaryMessageKey = "restore.binary.unknownWithoutSnapshot";
                }
            }

            if (target.Kind == "game")
            {
                var running = ProcessDetector.FindProcessesUnder(target.Root);
                if (running.Count > 0)
                {
                    plan.BlockKey = "error.gameRunning";
                    plan.BlockDetail = string.Join("\n", running.ToArray());
                }
            }
            return plan;
        }

        static string FindOfficialRedOtterBinary(StateData state, string dataDir, string redOtterDir, InstallTarget gameTarget)
        {
            if (gameTarget.Kind != "game" || string.IsNullOrWhiteSpace(redOtterDir)) return null;
            if (!Directory.Exists(redOtterDir)) return null;
            var redotterTarget = TargetResolver.ResolveRedOtter(redOtterDir);
            if (!File.Exists(redotterTarget.OptiBinaryPath)) return null;
            var info = TargetInspector.InspectBinary(redotterTarget, state, null, redotterTarget.Key, dataDir);
            return info.Kind == "official" ? redotterTarget.OptiBinaryPath : null;
        }

        public static RestoreOutcome Execute(RestorePlan plan, ICollection<string> selectedPaths, bool useOptionalSnapshot, StateStore state, AppLogger log)
        {
            var outcome = new RestoreOutcome();
            if (plan == null || plan.Target == null) return outcome;
            if (plan.BlockKey != null) throw new InvalidOperationException(plan.BlockKey);
            var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (selectedPaths != null) foreach (var p in selectedPaths) selected.Add(p);

            if (plan.Target.Kind == "game")
            {
                var running = ProcessDetector.FindProcessesUnder(plan.Target.Root);
                if (running.Count > 0) throw new GameRunningException(running);
            }

            // 1) Binary restore
            var source = (string)null;
            if (useOptionalSnapshot && plan.OfferOptionalSnapshot && !string.IsNullOrEmpty(plan.SnapshotPath)) source = plan.SnapshotPath;
            else if (plan.BinaryAction == "restore-snapshot" || plan.BinaryAction == "copy-from-redotter") source = plan.BinarySourcePath;

            if (source != null)
            {
                try
                {
                    if (!File.Exists(source))
                    {
                        outcome.Results.Add(new RestoreResultItem { Success = false, MessageKey = "restore.error.sourceMissing", Detail = source });
                    }
                    else
                    {
                        FileSystemUtil.CopyFileAtomic(source, plan.TargetBinaryPath);
                        outcome.Results.Add(new RestoreResultItem { Success = true, MessageKey = "restore.result.binaryRestored", Detail = plan.TargetBinaryPath });
                        if (log != null) log.Info("Restored OptiScaler binary: " + plan.TargetBinaryPath + " <- " + source);
                    }
                }
                catch (Exception ex)
                {
                    outcome.Results.Add(new RestoreResultItem { Success = false, MessageKey = ErrorKeys.For(ex), Detail = plan.TargetBinaryPath + " (" + ex.Message + ")" });
                    if (log != null) log.Error("Failed to restore binary " + plan.TargetBinaryPath, ex);
                }
            }

            // 2) Remove selected MFG files and provider folders
            foreach (var item in plan.Items)
            {
                if (!selected.Contains(item.Path)) continue;
                try
                {
                    if (item.IsDirectory)
                    {
                        if (Directory.Exists(item.Path))
                        {
                            FileSystemUtil.DeleteDirectory(item.Path);
                            outcome.Results.Add(new RestoreResultItem { Success = true, MessageKey = "restore.result.removedFolder", Detail = item.Path });
                        }
                    }
                    else
                    {
                        if (File.Exists(item.Path))
                        {
                            File.Delete(item.Path);
                            outcome.Results.Add(new RestoreResultItem { Success = true, MessageKey = "restore.result.removedFile", Detail = item.Path });
                        }
                    }
                }
                catch (Exception ex)
                {
                    outcome.Results.Add(new RestoreResultItem { Success = false, MessageKey = ErrorKeys.For(ex), Detail = item.Path + " (" + ex.Message + ")" });
                    if (log != null) log.Error("Failed to remove " + item.Path, ex);
                }
            }

            // 3) Clear component records for this target, keep official snapshot for future restores.
            if (state != null)
            {
                var record = state.Data.FindTarget(plan.Target.Key);
                if (record != null && record.Components != null && record.Components.Count > 0)
                {
                    record.Components.Clear();
                    state.Save();
                }
            }
            if (log != null) log.Info("Restore finished for " + plan.Target.Key + " (" + outcome.Results.Count + " results)");
            return outcome;
        }
    }
}
