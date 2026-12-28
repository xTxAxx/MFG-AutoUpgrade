using System;
using System.IO;
using System.Windows;
using MFG.AutoUpgrade.Core;

namespace MFG.AutoUpgrade.UI
{
    public static class RedOtterPicker
    {
        /// <summary>Shows the file picker restricted to RedOtter.exe. Returns the parent directory on success.</summary>
        public static bool Pick(Window owner, I18n i18n, out string directory, out string errorMessage)
        {
            directory = null;
            errorMessage = null;
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = i18n.T("dialog.selectRedOtter.title"),
                Filter = "RedOtter.exe|RedOtter.exe",
                CheckFileExists = true,
                Multiselect = false,
                FileName = "RedOtter.exe"
            };
            var shown = owner != null && owner.IsVisible ? dialog.ShowDialog(owner) : dialog.ShowDialog();
            if (shown != true) return false;
            if (!RedOtterValidator.IsRedOtterExePath(dialog.FileName))
            {
                errorMessage = i18n.T("dialog.selectRedOtter.invalid");
                return false;
            }
            try
            {
                directory = Path.GetDirectoryName(Path.GetFullPath(dialog.FileName));
                return !string.IsNullOrEmpty(directory);
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }
    }
}
