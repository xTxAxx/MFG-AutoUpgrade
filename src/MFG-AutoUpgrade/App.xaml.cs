using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using MFG.AutoUpgrade.Core;
using MFG.AutoUpgrade.UI;

namespace MFG.AutoUpgrade
{
    public partial class App : Application
    {
        public static AppServices Services;
        public static readonly string[] BuiltInCultures = { "zh-CN", "en-US" };

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            try
            {
                string exePath;
                try { exePath = Process.GetCurrentProcess().MainModule.FileName; }
                catch { exePath = Assembly.GetExecutingAssembly().Location; }
                var exeDir = Path.GetDirectoryName(exePath);
                var paths = AppPaths.Resolve(exeDir, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
                var log = new AppLogger(paths.DataDir);
                var version = Assembly.GetExecutingAssembly().GetName().Version;
                var versionText = version != null ? version.ToString(3) : "1.0.1";
                log.Info("MFG AutoUpgrade " + versionText + " starting; data dir = " + paths.DataDir + (paths.UsedFallback ? " (fallback)" : ""));

                var tables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var culture in BuiltInCultures)
                {
                    var text = ReadEmbeddedText("MFG.AutoUpgrade.i18n." + culture + ".json");
                    if (text != null) tables[culture] = text;
                    else log.Warn("Embedded language resource missing: " + culture);
                }
                var i18n = new I18n(tables, CultureInfo.CurrentUICulture.Name, log);
                var settings = SettingsStore.Load(paths.SettingsFile, log);
                i18n.SetLanguage(settings.Language);
                var state = new StateStore(paths.StateFile, log);

                Services = new AppServices
                {
                    Paths = paths,
                    Log = log,
                    I18n = i18n,
                    Settings = settings,
                    State = state,
                    ExePath = exePath,
                    Version = versionText
                };
                Services.RebuildHttp();

                Resources.MergedDictionaries.Insert(0, Theme.Resources);
                Theme.Apply(settings.Theme);

                DispatcherUnhandledException += OnDispatcherUnhandledException;

                var window = new MainWindow(Services);
                MainWindow = window;
                window.Show();
            }
            catch (Exception ex)
            {
                try { if (Services != null && Services.Log != null) Services.Log.Error("Fatal startup error", ex); } catch { }
                Shutdown(1);
            }
        }

        void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            try
            {
                if (Services != null) Services.Log.Error("Unhandled UI exception", e.Exception);
                if (Services != null && MainWindow != null)
                {
                    Dialogs.ShowMessage(MainWindow, Services.I18n.T("dialog.error.title"),
                        Services.I18n.T("error.unexpected") + " " + (e.Exception != null ? e.Exception.Message : ""), true);
                }
            }
            catch { }
            e.Handled = true;
        }

        static string ReadEmbeddedText(string resourceName)
        {
            try
            {
                var assembly = Assembly.GetExecutingAssembly();
                using (var stream = assembly.GetManifestResourceStream(resourceName))
                {
                    if (stream == null) return null;
                    using (var reader = new StreamReader(stream, Encoding.UTF8, true))
                    {
                        return reader.ReadToEnd();
                    }
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
