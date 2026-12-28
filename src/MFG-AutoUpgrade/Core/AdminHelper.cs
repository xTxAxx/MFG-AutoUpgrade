using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;

namespace MFG.AutoUpgrade.Core
{
    public static class AdminHelper
    {
        public static bool IsAdministrator()
        {
            try
            {
                using (var identity = WindowsIdentity.GetCurrent())
                {
                    var principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Relaunches the current executable elevated (UAC prompt). Returns false when the user cancels.</summary>
        public static bool TryRelaunchElevated(string exePath, string arguments)
        {
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = arguments ?? string.Empty,
                    UseShellExecute = true,
                    Verb = "runas"
                };
                Process.Start(startInfo);
                return true;
            }
            catch (Win32Exception)
            {
                return false;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsAccessDenied(Exception ex)
        {
            var current = ex;
            while (current != null)
            {
                if (current is UnauthorizedAccessException) return true;
                var io = current as System.IO.IOException;
                if (io != null && (io.HResult == unchecked((int)0x80070005) || io.HResult == unchecked((int)0x80070020))) return true;
                current = current.InnerException;
            }
            return false;
        }
    }
}
