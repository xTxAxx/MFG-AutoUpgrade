using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MFG.AutoUpgrade.Core
{
    public class SnapshotRecord
    {
        public string RelativePath = "";
        public string Sha256 = "";
    }

    public class ComponentRecord
    {
        public string Tag = "";
        public string Asset = "";
        public string File = "";
        public string Folder = "";
        public string Target = "";
        public string Sha256 = "";
        public string InstalledAt = "";
    }

    public class TargetRecord
    {
        public string Kind = "";
        public string GameRoot = "";
        public string Proxy = "";
        public Dictionary<string, ComponentRecord> Components = new Dictionary<string, ComponentRecord>(StringComparer.OrdinalIgnoreCase);
        public SnapshotRecord OfficialSnapshot;
    }

    public class StateData
    {
        public int Schema = 1;
        public Dictionary<string, TargetRecord> Targets = new Dictionary<string, TargetRecord>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> KnownCompanionDigests = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public TargetRecord FindTarget(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            TargetRecord record;
            return Targets.TryGetValue(key, out record) ? record : null;
        }

        public TargetRecord GetOrCreateTarget(string key, string kind)
        {
            TargetRecord record;
            if (!Targets.TryGetValue(key, out record) || record == null)
            {
                record = new TargetRecord { Kind = kind };
                Targets[key] = record;
            }
            if (record.Components == null) record.Components = new Dictionary<string, ComponentRecord>(StringComparer.OrdinalIgnoreCase);
            return record;
        }
    }

    public class StateStore
    {
        public StateData Data { get; private set; }
        readonly string _path;
        readonly AppLogger _log;

        public StateStore(string path, AppLogger log)
        {
            _path = path;
            _log = log;
            Data = Load();
        }

        public void Save()
        {
            try
            {
                var root = new Dictionary<string, object>();
                root["schema"] = 1;
                var targets = new Dictionary<string, object>();
                foreach (var pair in Data.Targets)
                {
                    var target = pair.Value;
                    if (target == null) continue;
                    var tObj = new Dictionary<string, object>();
                    tObj["kind"] = target.Kind ?? "";
                    if (!string.IsNullOrEmpty(target.GameRoot)) tObj["gameRoot"] = target.GameRoot;
                    if (!string.IsNullOrEmpty(target.Proxy)) tObj["proxy"] = target.Proxy;
                    var comps = new Dictionary<string, object>();
                    if (target.Components != null)
                    {
                        foreach (var c in target.Components)
                        {
                            if (c.Value == null) continue;
                            var cObj = new Dictionary<string, object>();
                            cObj["tag"] = c.Value.Tag ?? "";
                            if (!string.IsNullOrEmpty(c.Value.Asset)) cObj["asset"] = c.Value.Asset;
                            if (!string.IsNullOrEmpty(c.Value.File)) cObj["file"] = c.Value.File;
                            if (!string.IsNullOrEmpty(c.Value.Folder)) cObj["folder"] = c.Value.Folder;
                            if (!string.IsNullOrEmpty(c.Value.Target)) cObj["target"] = c.Value.Target;
                            if (!string.IsNullOrEmpty(c.Value.Sha256)) cObj["sha256"] = c.Value.Sha256;
                            cObj["installedAt"] = c.Value.InstalledAt ?? "";
                            comps[c.Key] = cObj;
                        }
                    }
                    tObj["components"] = comps;
                    if (target.OfficialSnapshot != null)
                    {
                        var sObj = new Dictionary<string, object>();
                        sObj["relativePath"] = target.OfficialSnapshot.RelativePath ?? "";
                        sObj["sha256"] = target.OfficialSnapshot.Sha256 ?? "";
                        tObj["officialSnapshot"] = sObj;
                    }
                    targets[pair.Key] = tObj;
                }
                root["targets"] = targets;
                var digests = new Dictionary<string, object>();
                foreach (var d in Data.KnownCompanionDigests)
                {
                    if (!string.IsNullOrEmpty(d.Key) && !string.IsNullOrEmpty(d.Value)) digests[d.Key] = d.Value;
                }
                root["knownCompanionDigests"] = digests;
                var text = Json.Serialize(root);
                var dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                FileSystemUtil.WriteAllTextAtomic(_path, text);
            }
            catch (Exception ex)
            {
                if (_log != null) _log.Error("Failed to save state.json", ex);
            }
        }

        StateData Load()
        {
            var data = new StateData();
            if (!File.Exists(_path)) return data;
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                var root = Json.AsObject(Json.Parse(text));
                if (root == null) throw new InvalidDataException("state.json root is not an object");
                data.Schema = Json.GetInt(root, "schema", 1);
                var targetsObj = Json.AsObject(root.ContainsKey("targets") ? root["targets"] : null);
                if (targetsObj != null)
                {
                    foreach (var pair in targetsObj)
                    {
                        var tObj = Json.AsObject(pair.Value);
                        if (tObj == null) continue;
                        var record = new TargetRecord();
                        record.Kind = Json.GetString(tObj, "kind") ?? "";
                        record.GameRoot = Json.GetString(tObj, "gameRoot") ?? "";
                        record.Proxy = Json.GetString(tObj, "proxy") ?? "";
                        var compsObj = Json.AsObject(tObj.ContainsKey("components") ? tObj["components"] : null);
                        if (compsObj != null)
                        {
                            foreach (var c in compsObj)
                            {
                                var cObj = Json.AsObject(c.Value);
                                if (cObj == null) continue;
                                record.Components[c.Key] = new ComponentRecord
                                {
                                    Tag = Json.GetString(cObj, "tag") ?? "",
                                    Asset = Json.GetString(cObj, "asset") ?? "",
                                    File = Json.GetString(cObj, "file") ?? "",
                                    Folder = Json.GetString(cObj, "folder") ?? "",
                                    Target = Json.GetString(cObj, "target") ?? "",
                                    Sha256 = Json.GetString(cObj, "sha256") ?? "",
                                    InstalledAt = Json.GetString(cObj, "installedAt") ?? ""
                                };
                            }
                        }
                        var snap = Json.AsObject(tObj.ContainsKey("officialSnapshot") ? tObj["officialSnapshot"] : null);
                        if (snap != null)
                        {
                            var rel = Json.GetString(snap, "relativePath") ?? "";
                            var sha = Json.GetString(snap, "sha256") ?? "";
                            if (rel.Length > 0 && sha.Length > 0) record.OfficialSnapshot = new SnapshotRecord { RelativePath = rel, Sha256 = sha };
                        }
                        data.Targets[pair.Key] = record;
                    }
                }
                var digestsObj = Json.AsObject(root.ContainsKey("knownCompanionDigests") ? root["knownCompanionDigests"] : null);
                if (digestsObj != null)
                {
                    foreach (var pair in digestsObj)
                    {
                        var val = pair.Value as string;
                        if (!string.IsNullOrEmpty(pair.Key) && !string.IsNullOrEmpty(val)) data.KnownCompanionDigests[pair.Key] = val;
                    }
                }
                return data;
            }
            catch (Exception ex)
            {
                if (_log != null) _log.Error("state.json unreadable, rebuilding", ex);
                try
                {
                    var backup = _path + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmss");
                    File.Copy(_path, backup, true);
                }
                catch { }
                return new StateData();
            }
        }
    }
}
