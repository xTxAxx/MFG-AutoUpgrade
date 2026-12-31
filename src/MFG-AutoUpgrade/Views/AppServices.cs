using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MFG.AutoUpgrade.Core;

namespace MFG.AutoUpgrade.UI
{
    /// <summary>Attached properties used by the control templates (vector icon, keyboard focus visuals).</summary>
    public static class UiAttach
    {
        public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached(
            "Icon", typeof(Geometry), typeof(UiAttach), new FrameworkPropertyMetadata(null));
        public static Geometry GetIcon(DependencyObject target) { return (Geometry)target.GetValue(IconProperty); }
        public static void SetIcon(DependencyObject target, Geometry value) { target.SetValue(IconProperty, value); }

        public static readonly DependencyProperty KeyboardFocusVisibleProperty = DependencyProperty.RegisterAttached(
            "KeyboardFocusVisible", typeof(bool), typeof(UiAttach), new FrameworkPropertyMetadata(false));
        public static bool GetKeyboardFocusVisible(DependencyObject target) { return (bool)target.GetValue(KeyboardFocusVisibleProperty); }
        public static void SetKeyboardFocusVisible(DependencyObject target, bool value) { target.SetValue(KeyboardFocusVisibleProperty, value); }

        static Geometry Freeze(string data)
        {
            var g = Geometry.Parse(data);
            if (g.CanFreeze) g.Freeze();
            return g;
        }

        public static readonly Geometry CloseGlyph = Freeze("M 4 4 L 12 12 M 12 4 L 4 12");
        public static readonly Geometry CaptionMinGlyph = Freeze("M 0 5.5 H 10");
        public static readonly Geometry CaptionMaxGlyph = Freeze("M 1.5 0.5 H 8.5 A 1 1 0 0 1 9.5 1.5 V 8.5 A 1 1 0 0 1 8.5 9.5 H 1.5 A 1 1 0 0 1 0.5 8.5 V 1.5 A 1 1 0 0 1 1.5 0.5 Z");
        public static readonly Geometry CaptionRestoreGlyph = Freeze("M 2.5 2.5 V 1.5 A 1 1 0 0 1 3.5 0.5 H 8.5 A 1 1 0 0 1 9.5 1.5 V 6.5 A 1 1 0 0 1 8.5 7.5 H 7.5 M 1.5 2.5 H 6.5 A 1 1 0 0 1 7.5 3.5 V 8.5 A 1 1 0 0 1 6.5 9.5 H 1.5 A 1 1 0 0 1 0.5 8.5 V 3.5 A 1 1 0 0 1 1.5 2.5 Z");
        public static readonly Geometry CaptionCloseGlyph = Freeze("M 0.5 0.5 L 9.5 9.5 M 9.5 0.5 L 0.5 9.5");
        public static readonly Geometry SettingsGlyph = Freeze("M 2.5 4.5 H 5.5 M 9.5 4.5 H 13.5 M 7.5 2.75 A 1.75 1.75 0 1 1 7.5 6.25 A 1.75 1.75 0 1 1 7.5 2.75 Z M 2.5 11.5 H 7.5 M 11.5 11.5 H 13.5 M 9.5 9.75 A 1.75 1.75 0 1 1 9.5 13.25 A 1.75 1.75 0 1 1 9.5 9.75 Z");
        public static readonly Geometry RefreshGlyph = Freeze("M 13.25 8 A 5.25 5.25 0 1 1 11.71 4.29 M 12.25 1.75 V 4.75 H 9.25");
        public static readonly Geometry FolderGlyph = Freeze("M 1.75 4.25 A 1 1 0 0 1 2.75 3.25 H 6 L 7.5 4.75 H 13.25 A 1 1 0 0 1 14.25 5.75 V 12 A 1 1 0 0 1 13.25 13 H 2.75 A 1 1 0 0 1 1.75 12 Z");
        public static readonly Geometry DownloadGlyph = Freeze("M 8 2 V 10 M 4.5 6.75 L 8 10.25 L 11.5 6.75 M 2.5 13 H 13.5");
        public static readonly Geometry RestoreGlyphSmall = Freeze("M 12.5 8 A 4.5 4.5 0 1 1 11.1 4.6 M 11.5 1.75 V 4.75 H 8.5");
        public static readonly Geometry ThemeGlyph = Freeze("M 8 5 A 3 3 0 1 1 8 11 A 3 3 0 1 1 8 5 Z M 8 1.25 V 2.75 M 8 13.25 V 14.75 M 1.25 8 H 2.75 M 13.25 8 H 14.75 M 3.2 3.2 L 4.25 4.25 M 11.75 11.75 L 12.8 12.8 M 3.2 12.8 L 4.25 11.75 M 11.75 4.25 L 12.8 3.2");
        public static readonly Geometry AppUpdateGlyph = Freeze("M 8 2 V 9.5 M 4.75 6.25 L 8 9.5 L 11.25 6.25 M 2.5 12.75 H 13.5");
        public static readonly Geometry ChevronDownGlyph = Freeze("M 3 5.75 L 8 10.75 L 13 5.75");
        public static readonly Geometry ChevronUpGlyph = Freeze("M 3 10.25 L 8 5.25 L 13 10.25");
        public static readonly Geometry CheckGlyph = Freeze("M 3.5 8.5 L 6.5 11.5 L 12.5 4.5");
        public static readonly Geometry DashGlyph = Freeze("M 4.5 8 H 11.5");
    }

    /// <summary>Stops the mouse wheel from changing a ComboBox selection while the list is closed.</summary>
    public static class ComboWheel
    {
        public static void Disable(ComboBox combo)
        {
            if (combo != null) combo.PreviewMouseWheel += OnPreviewMouseWheel;
        }

        static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            var combo = sender as ComboBox;
            if (combo != null && combo.IsDropDownOpen) return;
            e.Handled = true;
        }
    }

    /// <summary>Indexer-based localization source for XAML bindings such as {Binding [main.selectRedOtter]}.</summary>
    public sealed class Loc : INotifyPropertyChanged
    {
        public static readonly Loc Instance = new Loc();

        public string this[string key]
        {
            get
            {
                var services = App.Services;
                return services != null ? services.I18n.T(key) : key;
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public void RefreshAll()
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    /// <summary>ComboBox item that shows Label and carries an arbitrary value. Label updates are live via DisplayMemberPath.</summary>
    public sealed class ComboEntry : INotifyPropertyChanged
    {
        string _label;
        public object Value;

        public ComboEntry(string label, object value) { _label = label; Value = value; }

        public string Label
        {
            get { return _label; }
            set
            {
                _label = value;
                var handler = PropertyChanged;
                if (handler != null) handler(this, new PropertyChangedEventArgs("Label"));
            }
        }

        public override string ToString() { return _label ?? ""; }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    public class AppServices
    {
        public AppPaths Paths;
        public AppLogger Log;
        public I18n I18n;
        public SettingsData Settings;
        public StateStore State;
        public GitHubClient Http;
        public string ExePath;
        public string Version;

        public void SaveSettings()
        {
            SettingsStore.Save(Paths.SettingsFile, Settings, Log);
        }

        public void RebuildHttp()
        {
            if (Http != null)
            {
                try { Http.Dispose(); } catch { }
            }
            Http = new GitHubClient(Settings.ProxyMode, Settings.ManualProxy, Settings.ProxyScope, "MFG-AutoUpgrade/" + Version);
        }
    }
}
