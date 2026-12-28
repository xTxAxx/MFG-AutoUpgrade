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

    public static class LibraryFilePicker
    {
        /// <summary>Shows the file picker restricted to library.json. Returns the selected file path on success.</summary>
        public static bool Pick(Window owner, I18n i18n, string currentPath, out string filePath, out string errorMessage)
        {
            filePath = null;
            errorMessage = null;
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = i18n.T("dialog.selectLibrary.title"),
                Filter = "library.json|library.json",
                CheckFileExists = true,
                Multiselect = false,
                FileName = "library.json"
            };
            // Open in the folder of the current effective library path so the user can see it right away.
            try
            {
                var dir = string.IsNullOrWhiteSpace(currentPath) ? null : Path.GetDirectoryName(Path.GetFullPath(currentPath));
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) dialog.InitialDirectory = dir;
            }
            catch { }
            var shown = owner != null && owner.IsVisible ? dialog.ShowDialog(owner) : dialog.ShowDialog();
            if (shown != true) return false;
            if (!IsLibraryJsonPath(dialog.FileName))
            {
                errorMessage = i18n.T("dialog.selectLibrary.invalid");
                return false;
            }
            try
            {
                filePath = Path.GetFullPath(dialog.FileName);
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        public static bool IsLibraryJsonPath(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return false;
            if (!string.Equals(Path.GetFileName(filePath.Trim()), "library.json", StringComparison.OrdinalIgnoreCase)) return false;
            return File.Exists(filePath);
        }
    }
}
