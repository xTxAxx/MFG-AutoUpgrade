using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MFG.AutoUpgrade.Core
{
    /// <summary>Language tables loaded from JSON. No WPF dependency so it can be unit tested.</summary>
    public class I18n
    {
        public const string DefaultCulture = "en-US";
        readonly Dictionary<string, Dictionary<string, string>> _tables = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        readonly AppLogger _log;
        readonly string _systemUiCulture;
        public List<string> Cultures { get; private set; }
        public string Current { get; private set; }
        public event Action Changed;

        public I18n(IDictionary<string, string> jsonByCulture, string systemUiCulture, AppLogger log)
        {
            _log = log;
            _systemUiCulture = systemUiCulture ?? string.Empty;
            Cultures = new List<string>();
            if (jsonByCulture != null)
            {
                foreach (var pair in jsonByCulture)
                {
                    var table = new Dictionary<string, string>(StringComparer.Ordinal);
                    try
                    {
                        var obj = Json.AsObject(Json.Parse(pair.Value));
                        if (obj != null)
                        {
                            foreach (var kv in obj)
                            {
                                var s = kv.Value as string;
                                if (s != null) table[kv.Key] = s;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        if (_log != null) _log.Error("Failed to parse language file " + pair.Key, ex);
                    }
                    _tables[pair.Key] = table;
                    Cultures.Add(pair.Key);
                }
            }
            // Keep zh-CN first, then en-US, then extras alphabetically.
            Cultures.Sort(delegate(string a, string b)
            {
                int ra = a == "zh-CN" ? 0 : a == "en-US" ? 1 : 2;
                int rb = b == "zh-CN" ? 0 : b == "en-US" ? 1 : 2;
                if (ra != rb) return ra.CompareTo(rb);
                return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            });
            Current = Detect(systemUiCulture);
        }

        public static string Detect(string systemUiCulture)
        {
            var name = (systemUiCulture ?? string.Empty).Trim();
            if (name.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return "zh-CN";
            return DefaultCulture;
        }

        public void SetLanguage(string language)
        {
            var target = language;
            if (string.IsNullOrEmpty(target) || string.Equals(target, "auto", StringComparison.OrdinalIgnoreCase))
                target = Detect(_systemUiCulture);
            if (!_tables.ContainsKey(target)) target = DefaultCulture;
            if (string.Equals(target, Current, StringComparison.OrdinalIgnoreCase)) return;
            Current = target;
            var handler = Changed;
            if (handler != null) handler();
        }

        public string T(string key, params object[] args)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;
            string value = null;
            Dictionary<string, string> table;
            if (_tables.TryGetValue(Current, out table)) table.TryGetValue(key, out value);
            if (value == null)
            {
                if (_log != null) _log.Warn("Missing i18n key '" + key + "' for " + Current);
                if (_tables.TryGetValue(DefaultCulture, out table)) table.TryGetValue(key, out value);
            }
            if (value == null) return key;
            if (args == null || args.Length == 0) return value;
            try { return string.Format(CultureInfo.InvariantCulture, value, args); }
            catch { return value; }
        }
    }
}
