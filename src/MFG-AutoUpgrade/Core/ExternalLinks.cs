using System;
using System.Diagnostics;
using System.IO;

namespace MFG.AutoUpgrade.Core
{
    /// <summary>Opens GitHub pages in the default browser and folders in Explorer.</summary>
    public static class ExternalLinks
    {
        public const string ProjectUrl = "https://github.com/xTxAxx/MFG-AutoUpgrade";
        public const string RedOtterUrl = "https://github.com/TheAutomatic/dlss-5-amd-project";

        public static string ComponentUrl(ComponentDefinition def)
        {
            if (def == null || string.IsNullOrEmpty(def.Owner) || string.IsNullOrEmpty(def.Repo)) return "";
            return "https://github.com/" + def.Owner + "/" + def.Repo;
        }

        public static void OpenUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch { }
        }

        public static void OpenFolder(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return;
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });
            }
            catch { }
        }
    }
}
