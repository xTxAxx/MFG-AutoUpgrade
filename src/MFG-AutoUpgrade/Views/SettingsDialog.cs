using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using MFG.AutoUpgrade.Core;

namespace MFG.AutoUpgrade.UI
{
    /// <summary>Settings dialog: language, theme, RedOtter path, library path, proxy, data dir, cache, version.</summary>
    public class SettingsDialog
    {
        readonly Window _owner;
        readonly AppServices _svc;
        readonly I18n _i18n;
        readonly Window _window;
        readonly SettingsData _draft;
        readonly string _originalLanguage;
        readonly string _originalTheme;
        readonly List<KeyValuePair<FrameworkElement, string>> _labels = new List<KeyValuePair<FrameworkElement, string>>();
        readonly List<KeyValuePair<Run, string>> _linkRuns = new List<KeyValuePair<Run, string>>();
        readonly List<KeyValuePair<ComboEntry, string>> _comboItems = new List<KeyValuePair<ComboEntry, string>>();
        readonly List<ComboBox> _combos = new List<ComboBox>();
        TextBlock _redOtterPathText;
        ComboBox _languageCombo;
        ComboBox _themeCombo;
        ComboBox _proxyCombo;
        TextBlock _proxyScopeLabel;
        ComboBox _proxyScopeCombo;
        TextBox _manualProxyBox;
        TextBlock _libraryPathText;
        Button _libraryResetButton;
        TextBlock _cacheStatus;
        Button _clearCacheButton;
        TextBlock _dataDirText;
        bool _saved;
        bool _closing;

        SettingsDialog(Window owner, AppServices svc)
        {
            _owner = owner;
            _svc = svc;
            _i18n = svc.I18n;
            _originalLanguage = svc.Settings.Language;
            _originalTheme = svc.Settings.Theme;
            _draft = Clone(svc.Settings);
            _window = Dialogs.CreateWindow(owner, _i18n.T("settings.title"), 660);
            _window.Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                if (_saved || _closing) return;
                _closing = true;
                RestorePreview();
            };
            Build();
            _i18n.Changed += OnLanguageChanged;
            _window.Closed += delegate { _i18n.Changed -= OnLanguageChanged; };
        }

        public static bool ShowDialog(Window owner, AppServices svc)
        {
            var dialog = new SettingsDialog(owner, svc);
            dialog._window.ShowDialog();
            return dialog._saved;
        }

        static SettingsData Clone(SettingsData s)
        {
            return new SettingsData
            {
                Language = s.Language,
                Theme = s.Theme,
                RedOtterDir = s.RedOtterDir,
                LibraryPath = s.LibraryPath,
                ProxyMode = s.ProxyMode,
                ProxyScope = s.ProxyScope,
                ManualProxy = s.ManualProxy,
                AutoCheckUpdates = s.AutoCheckUpdates,
                HideOpenSourceNotice = s.HideOpenSourceNotice,
                Window = s.Window
            };
        }

        void OnLanguageChanged()
        {
            if (_window.Dispatcher.CheckAccess()) Relocalize();
            else _window.Dispatcher.BeginInvoke(new Action(Relocalize));
        }

        TextBlock AddLabel(string key, string styleKey, Thickness? margin = null)
        {
            // Callers add the returned block to their panel; do not add it here as well (a UIElement can only have one parent).
            var block = Dialogs.Label(_i18n.T(key), styleKey, margin);
            _labels.Add(new KeyValuePair<FrameworkElement, string>(block, key));
            return block;
        }

        Button AddButton(Panel parent, string key, Action onClick)
        {
            var button = Dialogs.MakeButton(_i18n.T(key), false);
            button.Margin = new Thickness(8, 0, 0, 0);
            _labels.Add(new KeyValuePair<FrameworkElement, string>(button, key));
            button.Click += delegate { onClick(); };
            parent.Children.Add(button);
            return button;
        }

        void AddComboItem(ComboBox combo, string value, string labelKey)
        {
            var entry = new ComboEntry(_i18n.T(labelKey), value);
            _comboItems.Add(new KeyValuePair<ComboEntry, string>(entry, labelKey));
            combo.Items.Add(entry);
        }

        ComboBox MakeCombo()
        {
            var combo = new ComboBox { Height = 32, MaxWidth = 360, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 220, DisplayMemberPath = "Label" };
            ComboWheel.Disable(combo);
            _combos.Add(combo);
            return combo;
        }

        void Build()
        {
            var panel = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };

            // RedOtter directory
            panel.Children.Add(AddLabel("settings.redotter.heading", "SectionTitleText", new Thickness(0, 0, 0, 6)));
            _redOtterPathText = Dialogs.Label("", "MonoText", new Thickness(0, 0, 0, 6));
            panel.Children.Add(_redOtterPathText);
            var redRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
            AddButton(redRow, "settings.redotter.select", delegate
            {
                string dir, error;
                if (RedOtterPicker.Pick(_window, _i18n, out dir, out error))
                {
                    _draft.RedOtterDir = dir;
                    UpdateRedOtterPathText();
                }
                else if (!string.IsNullOrEmpty(error))
                {
                    Dialogs.ShowMessage(_window, _i18n.T("dialog.selectRedOtter.title"), error, true);
                }
            });
            panel.Children.Add(redRow);

            // Library file
            panel.Children.Add(AddLabel("settings.library.heading", "SectionTitleText", new Thickness(0, 0, 0, 6)));
            _libraryPathText = Dialogs.Label("", "MonoText", new Thickness(0, 0, 0, 6));
            panel.Children.Add(_libraryPathText);
            var libRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
            AddButton(libRow, "settings.library.select", delegate
            {
                string file, error;
                if (LibraryFilePicker.Pick(_window, _i18n, EffectiveLibraryPath(), out file, out error))
                {
                    _draft.LibraryPath = file;
                    UpdateLibraryPathText();
                }
                else if (!string.IsNullOrEmpty(error))
                {
                    Dialogs.ShowMessage(_window, _i18n.T("dialog.selectLibrary.title"), error, true);
                }
            });
            _libraryResetButton = AddButton(libRow, "settings.library.reset", delegate
            {
                _draft.LibraryPath = "";
                UpdateLibraryPathText();
            });
            panel.Children.Add(libRow);

            // Language
            panel.Children.Add(AddLabel("settings.language.heading", "SectionTitleText", new Thickness(0, 0, 0, 6)));
            _languageCombo = MakeCombo();
            AddComboItem(_languageCombo, "auto", "language.auto");
            AddComboItem(_languageCombo, "zh-CN", "language.zh-CN");
            AddComboItem(_languageCombo, "en-US", "language.en-US");
            _languageCombo.SelectionChanged += delegate
            {
                var value = SelectedValue(_languageCombo);
                if (value == null) return;
                _draft.Language = value;
                _svc.I18n.SetLanguage(value);
                Loc.Instance.RefreshAll();
                Relocalize();
            };
            panel.Children.Add(_languageCombo);
            panel.Children.Add(new Border { Height = 12 });

            // Theme
            panel.Children.Add(AddLabel("settings.theme.heading", "SectionTitleText", new Thickness(0, 0, 0, 6)));
            _themeCombo = MakeCombo();
            AddComboItem(_themeCombo, "auto", "theme.auto");
            AddComboItem(_themeCombo, "light", "theme.light");
            AddComboItem(_themeCombo, "dark", "theme.dark");
            AddComboItem(_themeCombo, "classic", "theme.classic");
            AddComboItem(_themeCombo, "midnight", "theme.midnight");
            _themeCombo.SelectionChanged += delegate
            {
                var value = SelectedValue(_themeCombo);
                if (value == null) return;
                _draft.Theme = value;
                Theme.Apply(value);
            };
            panel.Children.Add(_themeCombo);
            panel.Children.Add(new Border { Height = 12 });

            // Updates
            panel.Children.Add(AddLabel("settings.update.heading", "SectionTitleText", new Thickness(0, 0, 0, 6)));
            var autoUpdateRow = new StackPanel { Orientation = Orientation.Horizontal };
            var autoUpdateCheck = new CheckBox
            {
                IsChecked = _draft.AutoCheckUpdates,
                Style = Application.Current != null ? Application.Current.TryFindResource("ToggleSwitch") as Style : null,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            autoUpdateCheck.Checked += delegate { _draft.AutoCheckUpdates = true; };
            autoUpdateCheck.Unchecked += delegate { _draft.AutoCheckUpdates = false; };
            autoUpdateRow.Children.Add(autoUpdateCheck);
            var autoUpdateLabel = AddLabel("settings.update.autoCheck", "BodyText");
            autoUpdateLabel.VerticalAlignment = VerticalAlignment.Center;
            autoUpdateRow.Children.Add(autoUpdateLabel);
            panel.Children.Add(autoUpdateRow);
            panel.Children.Add(new Border { Height = 12 });

            // Proxy
            panel.Children.Add(AddLabel("settings.proxy.heading", "SectionTitleText", new Thickness(0, 0, 0, 6)));
            _proxyCombo = MakeCombo();
            AddComboItem(_proxyCombo, "direct", "settings.proxy.direct");
            AddComboItem(_proxyCombo, "system", "settings.proxy.system");
            AddComboItem(_proxyCombo, "manual", "settings.proxy.manual");
            _proxyCombo.SelectionChanged += delegate
            {
                var value = SelectedValue(_proxyCombo);
                if (value == null) return;
                _draft.ProxyMode = value;
                if (_manualProxyBox != null) _manualProxyBox.IsEnabled = value == "manual";
                UpdateProxyScopeVisibility();
            };
            panel.Children.Add(_proxyCombo);
            _proxyScopeLabel = AddLabel("settings.proxy.scopeLabel", "CaptionText", new Thickness(0, 10, 0, 4));
            panel.Children.Add(_proxyScopeLabel);
            _proxyScopeCombo = MakeCombo();
            AddComboItem(_proxyScopeCombo, "all", "settings.proxy.scope.all");
            AddComboItem(_proxyScopeCombo, "check", "settings.proxy.scope.check");
            AddComboItem(_proxyScopeCombo, "download", "settings.proxy.scope.download");
            _proxyScopeCombo.SelectionChanged += delegate
            {
                var value = SelectedValue(_proxyScopeCombo);
                if (value == null) return;
                _draft.ProxyScope = value;
            };
            panel.Children.Add(_proxyScopeCombo);
            var proxyRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            var proxyHint = Dialogs.Label(_i18n.T("settings.proxy.manualLabel"), "CaptionText");
            _labels.Add(new KeyValuePair<FrameworkElement, string>(proxyHint, "settings.proxy.manualLabel"));
            proxyHint.VerticalAlignment = VerticalAlignment.Center;
            proxyHint.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(proxyHint, Dock.Left);
            proxyRow.Children.Add(proxyHint);
            _manualProxyBox = new TextBox { Text = _draft.ManualProxy ?? SettingsStore.DefaultManualProxy, Height = 32 };
            proxyRow.Children.Add(_manualProxyBox);
            panel.Children.Add(proxyRow);
            panel.Children.Add(new Border { Height = 14 });

            // Data dir
            panel.Children.Add(AddLabel("settings.data.heading", "SectionTitleText", new Thickness(0, 0, 0, 6)));
            _dataDirText = Dialogs.Label(_svc.Paths.DataDir + (_svc.Paths.UsedFallback ? "  " + _i18n.T("settings.data.fallback") : ""), "MonoText", new Thickness(0, 0, 0, 6));
            panel.Children.Add(_dataDirText);
            var cacheRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
            _clearCacheButton = Dialogs.MakeButton(_i18n.T("settings.cache.clear"), false);
            _labels.Add(new KeyValuePair<FrameworkElement, string>(_clearCacheButton, "settings.cache.clear"));
            _clearCacheButton.Click += delegate
            {
                if (!Dialogs.Confirm(_window, _i18n.T("settings.cache.confirmTitle"), _i18n.T("settings.cache.confirmMessage", _svc.Paths.DownloadCacheDir), _i18n.T("settings.cache.clear"), _i18n.T("dialog.cancel"))) return;
                try
                {
                    FileSystemUtil.ClearDirectoryContents(_svc.Paths.DownloadCacheDir);
                    _cacheStatus.Text = _i18n.T("settings.cache.cleared");
                    _svc.Log.Info("Download cache cleared");
                }
                catch (Exception ex)
                {
                    _svc.Log.Error("Failed to clear download cache", ex);
                    Dialogs.ShowMessage(_window, _i18n.T("settings.cache.title"), _i18n.T("error.io") + " " + ex.Message, true);
                }
            };
            cacheRow.Children.Add(_clearCacheButton);
            _cacheStatus = Dialogs.Label("", "CaptionText", new Thickness(10, 0, 0, 0));
            _cacheStatus.VerticalAlignment = VerticalAlignment.Center;
            cacheRow.Children.Add(_cacheStatus);
            panel.Children.Add(cacheRow);

            // Project links
            panel.Children.Add(AddLabel("settings.links.heading", "SectionTitleText", new Thickness(0, 0, 0, 6)));
            panel.Children.Add(LinkRow("settings.links.project", LinkItem("MFG AutoUpgrade", ExternalLinks.ProjectUrl)));
            panel.Children.Add(LinkRow("settings.links.redotter", LinkItem("RedOtter", ExternalLinks.RedOtterUrl)));
            panel.Children.Add(LinkRow("settings.links.plugins",
                LinkItem("MFG Unlocker", ExternalLinks.ComponentUrl(ComponentCatalog.MfgUnlocker)),
                LinkItem(_i18n.T("component." + ComponentKeys.OptiCompanion), ExternalLinks.ComponentUrl(ComponentCatalog.OptiCompanion), "component." + ComponentKeys.OptiCompanion),
                LinkItem("dlssg-to-xefg", ExternalLinks.ComponentUrl(ComponentCatalog.DlssgToXefg)),
                LinkItem("XeFG Native ACO", ExternalLinks.ComponentUrl(ComponentCatalog.XefgAco))));
            panel.Children.Add(new Border { Height = 12 });

            // Version
            var versionText = Dialogs.Label(_i18n.T("settings.version", _svc.Version), "FaintText");
            _labels.Add(new KeyValuePair<FrameworkElement, string>(versionText, "settings.version"));
            panel.Children.Add(versionText);

            // Initial values
            UpdateRedOtterPathText();
            UpdateLibraryPathText();
            SelectByValue(_languageCombo, _draft.Language);
            SelectByValue(_themeCombo, _draft.Theme);
            SelectByValue(_proxyCombo, _draft.ProxyMode);
            SelectByValue(_proxyScopeCombo, _draft.ProxyScope);
            _manualProxyBox.IsEnabled = _draft.ProxyMode == "manual";
            UpdateProxyScopeVisibility();

            var cancel = Dialogs.MakeButton(_i18n.T("dialog.cancel"), false);
            _labels.Add(new KeyValuePair<FrameworkElement, string>(cancel, "dialog.cancel"));
            cancel.Click += delegate { _window.Close(); };
            var save = Dialogs.MakeButton(_i18n.T("settings.save"), true);
            _labels.Add(new KeyValuePair<FrameworkElement, string>(save, "settings.save"));
            save.Click += delegate { Save(); };

            Dialogs.SetContent(_window, panel, Dialogs.MakeFooter(cancel, save));
        }

        void UpdateProxyScopeVisibility()
        {
            var visibility = string.Equals(_draft.ProxyMode, "direct", StringComparison.OrdinalIgnoreCase) ? Visibility.Collapsed : Visibility.Visible;
            if (_proxyScopeLabel != null) _proxyScopeLabel.Visibility = visibility;
            if (_proxyScopeCombo != null) _proxyScopeCombo.Visibility = visibility;
        }

        void UpdateRedOtterPathText()
        {
            _redOtterPathText.Text = string.IsNullOrWhiteSpace(_draft.RedOtterDir) ? _i18n.T("settings.redotter.none") : _draft.RedOtterDir;
        }

        TextBlock LinkItem(string text, string url, string textKey = null)
        {
            var block = new TextBlock { Margin = new Thickness(0, 0, 12, 0) };
            var run = new Run(text);
            var link = new Hyperlink(run);
            var style = Application.Current != null ? Application.Current.TryFindResource("StandaloneLink") as Style : null;
            if (style != null) link.Style = style;
            link.ToolTip = url;
            link.Click += delegate { ExternalLinks.OpenUrl(url); };
            if (!string.IsNullOrEmpty(textKey)) _linkRuns.Add(new KeyValuePair<Run, string>(run, textKey));
            block.Inlines.Add(link);
            return block;
        }

        DockPanel LinkRow(string labelKey, params TextBlock[] links)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
            var label = Dialogs.Label(_i18n.T(labelKey), "CaptionText");
            _labels.Add(new KeyValuePair<FrameworkElement, string>(label, labelKey));
            label.Width = 104;
            label.Margin = new Thickness(0, 1, 0, 0);
            label.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(label, Dock.Left);
            row.Children.Add(label);
            var wrap = new WrapPanel();
            foreach (var link in links) wrap.Children.Add(link);
            row.Children.Add(wrap);
            return row;
        }

        string EffectiveLibraryPath()
        {
            var configured = (_draft.LibraryPath ?? "").Trim();
            if (configured.Length > 0) return configured;
            return LibraryReader.DefaultLibraryPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        }

        void UpdateLibraryPathText()
        {
            _libraryPathText.Text = EffectiveLibraryPath();
            if (_libraryResetButton != null) _libraryResetButton.IsEnabled = !string.IsNullOrWhiteSpace(_draft.LibraryPath);
        }

        void Relocalize()
        {
            _window.Title = _i18n.T("settings.title");
            foreach (var pair in _labels)
            {
                var textBlock = pair.Key as TextBlock;
                if (textBlock != null)
                {
                    var service = _svc;
                    if (pair.Value == "settings.version")
                        textBlock.Text = _i18n.T(pair.Value, service.Version);
                    else
                        textBlock.Text = _i18n.T(pair.Value);
                }
                var button = pair.Key as Button;
                if (button != null)
                {
                    if (pair.Value == "settings.cache.clear" && _cacheStatus != null && !string.IsNullOrEmpty(_cacheStatus.Text))
                    {
                        // keep status message unless user triggers a new action
                    }
                    else button.Content = _i18n.T(pair.Value);
                }
                var checkBox = pair.Key as CheckBox;
                if (checkBox != null) checkBox.Content = _i18n.T(pair.Value);
            }
            foreach (var pair in _comboItems) pair.Key.Label = _i18n.T(pair.Value);
            foreach (var pair in _linkRuns) pair.Key.Text = _i18n.T(pair.Value);
            UpdateRedOtterPathText();
            if (_svc.Paths.UsedFallback)
                _dataDirText.Text = _svc.Paths.DataDir + "  " + _i18n.T("settings.data.fallback");
            else
                _dataDirText.Text = _svc.Paths.DataDir;
        }

        static string SelectedValue(ComboBox combo)
        {
            var entry = combo.SelectedItem as ComboEntry;
            return entry != null ? entry.Value as string : null;
        }

        static void SelectByValue(ComboBox combo, string value)
        {
            for (int i = 0; i < combo.Items.Count; i++)
            {
                var entry = combo.Items[i] as ComboEntry;
                if (entry != null && string.Equals(entry.Value as string, value, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        }

        void RestorePreview()
        {
            // Preview changes are not persisted, so always re-apply the values still stored in settings.
            Theme.Apply(_originalTheme);
            _svc.I18n.SetLanguage(_originalLanguage);
            Loc.Instance.RefreshAll();
        }

        void Save()
        {
            if (_draft.ProxyMode == "manual" && !SettingsStore.IsValidManualProxy(_manualProxyBox.Text))
            {
                Dialogs.ShowMessage(_window, _i18n.T("settings.proxy.invalidTitle"), _i18n.T("settings.proxy.invalidMessage"), true);
                return;
            }
            _svc.Settings.Language = _draft.Language;
            _svc.Settings.Theme = _draft.Theme;
            _svc.Settings.RedOtterDir = (_draft.RedOtterDir ?? "").Trim();
            _svc.Settings.LibraryPath = (_draft.LibraryPath ?? "").Trim();
            _svc.Settings.ProxyMode = _draft.ProxyMode;
            _svc.Settings.ProxyScope = _draft.ProxyScope;
            _svc.Settings.ManualProxy = SettingsStore.NormalizeManualProxy(_manualProxyBox.Text);
            _svc.Settings.AutoCheckUpdates = _draft.AutoCheckUpdates;
            _svc.SaveSettings();
            _svc.RebuildHttp();
            _saved = true;
            _window.Close();
        }
    }
}
