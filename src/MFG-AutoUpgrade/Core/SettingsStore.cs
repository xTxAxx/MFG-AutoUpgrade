using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MFG.AutoUpgrade.Core
{
    public class WindowPlacement
    {
        public double Left;
        public double Top;
        public double Width;
        public double Height;
        public bool Maximized;
    }

    public class SettingsData
    {
        public string Language = "auto";
        public string Theme = "auto";
        public string RedOtterDir = "";
        public string LibraryPath = "";
        public string ProxyMode = "direct";
        public string ProxyScope = "all";
        public string ManualProxy = "http://127.0.0.1:7890";
        public bool AutoCheckUpdates = true;
        public bool HideOpenSourceNotice;
        public WindowPlacement Window;
    }

    public static class SettingsStore
    {
        public const string DefaultManualProxy = "http://127.0.0.1:7890";

        public static SettingsData CreateDefault()
        {
            return new SettingsData();
        }

        public static SettingsData Load(string path, AppLogger log)
        {
            var data = CreateDefault();
            if (!File.Exists(path)) return data;
            try
            {
                var text = File.ReadAllText(path, Encoding.UTF8);
                var obj = Json.AsObject(Json.Parse(text));
                if (obj == null) throw new InvalidDataException("settings.json root is not an object");
                data.Language = NormalizeLanguage(Json.GetString(obj, "language"));
                data.Theme = NormalizeTheme(Json.GetString(obj, "theme"));
                data.RedOtterDir = (Json.GetString(obj, "redOtterDir") ?? string.Empty).Trim();
                data.LibraryPath = (Json.GetString(obj, "libraryPath") ?? string.Empty).Trim();
                data.ProxyMode = NormalizeProxyMode(Json.GetString(obj, "proxyMode"));
                data.ProxyScope = NormalizeProxyScope(Json.GetString(obj, "proxyScope"));
                var manual = (Json.GetString(obj, "manualProxy") ?? string.Empty).Trim();
                data.ManualProxy = manual.Length > 0 ? manual : DefaultManualProxy;
                data.AutoCheckUpdates = Json.GetBool(obj, "autoCheckUpdates", true);
                data.HideOpenSourceNotice = Json.GetBool(obj, "hideOpenSourceNotice", false);
                var win = Json.AsObject(obj.ContainsKey("window") ? obj["window"] : null);
                if (win != null)
                {
                    var placement = new WindowPlacement
                    {
                        Left = Json.GetDouble(win, "left", double.NaN),
                        Top = Json.GetDouble(win, "top", double.NaN),
                        Width = Json.GetDouble(win, "width", 0),
                        Height = Json.GetDouble(win, "height", 0),
                        Maximized = Json.GetBool(win, "maximized", false)
                    };
                    if (!double.IsNaN(placement.Left) && !double.IsNaN(placement.Top) && placement.Width >= 400 && placement.Height >= 300)
                        data.Window = placement;
                }
                return data;
            }
            catch (Exception ex)
            {
                if (log != null) log.Error("settings.json unreadable, using defaults", ex);
                try
                {
                    var backup = path + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmss");
                    File.Copy(path, backup, true);
                }
                catch { }
                return CreateDefault();
            }
        }

        public static void Save(string path, SettingsData data, AppLogger log)
        {
            try
            {
                var obj = new Dictionary<string, object>();
                obj["language"] = NormalizeLanguage(data.Language);
                obj["theme"] = NormalizeTheme(data.Theme);
                obj["redOtterDir"] = data.RedOtterDir ?? string.Empty;
                obj["libraryPath"] = data.LibraryPath ?? string.Empty;
                obj["proxyMode"] = NormalizeProxyMode(data.ProxyMode);
                obj["proxyScope"] = NormalizeProxyScope(data.ProxyScope);
                obj["manualProxy"] = string.IsNullOrWhiteSpace(data.ManualProxy) ? DefaultManualProxy : data.ManualProxy.Trim();
                obj["autoCheckUpdates"] = data.AutoCheckUpdates;
                obj["hideOpenSourceNotice"] = data.HideOpenSourceNotice;
                if (data.Window != null)
                {
                    var win = new Dictionary<string, object>();
                    win["left"] = data.Window.Left;
                    win["top"] = data.Window.Top;
                    win["width"] = data.Window.Width;
                    win["height"] = data.Window.Height;
                    win["maximized"] = data.Window.Maximized;
                    obj["window"] = win;
                }
                var text = Json.Serialize(obj);
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
                try
                {
                    File.WriteAllText(temp, text, new UTF8Encoding(false));
                    FileSystemUtil.AtomicReplace(temp, path);
                }
                finally
                {
                    try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                }
            }
            catch (Exception ex)
            {
                if (log != null) log.Error("Failed to save settings", ex);
            }
        }

        public static string NormalizeLanguage(string value)
        {
            if (value == "zh-CN" || value == "en-US") return value;
            return "auto";
        }

        public static string NormalizeTheme(string value)
        {
            if (value == "light" || value == "dark" || value == "classic" || value == "midnight" || value == "auto") return value;
            return "auto";
        }

        public static string NormalizeProxyMode(string value)
        {
            if (value == "system" || value == "manual" || value == "direct") return value;
            return "direct";
        }

        public static string NormalizeProxyScope(string value)
        {
            if (value == "check" || value == "download" || value == "all") return value;
            return "all";
        }

        public static string NormalizeManualProxy(string value)
        {
            var trimmed = (value ?? string.Empty).Trim();
            return trimmed.Length > 0 ? trimmed : DefaultManualProxy;
        }

        public static bool IsValidManualProxy(string value)
        {
            Uri uri;
            if (string.IsNullOrWhiteSpace(value)) return false;
            if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out uri)) return false;
            return (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && !string.IsNullOrEmpty(uri.Host);
        }
    }
}
