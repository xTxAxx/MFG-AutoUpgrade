using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MFG.AutoUpgrade.Core;

namespace MFG.AutoUpgrade.UI
{
    public partial class MainWindow : Window
    {
        readonly AppServices _svc;
        readonly I18n _t;
        bool _selectingRedOtter = true;
        string _selectedGameKey;
        bool _suppressSelection;
        bool _busy;
        bool _refreshing;
        bool _refreshAgain;
        bool _closing;
        bool _initialized;

        readonly Dictionary<string, List<ReleaseInfo>> _releases = new Dictionary<string, List<ReleaseInfo>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Exception> _releaseErrors = new Dictionary<string, Exception>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, DateTimeOffset> _releaseFetchedAt = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        bool _releasesLoading;
        CancellationTokenSource _releaseCts;
        CancellationTokenSource _opCts;
        CancellationTokenSource _appUpdateCts;
        ReleaseInfo _newerAppRelease;
        static readonly string[] ThemeModes = { "auto", "light", "dark", "classic", "midnight" };

        // Local snapshot state
        RedOtterValidation _redOtterValidation;
        LibraryResult _library;
        string _libraryFilter = "all";
        bool _refreshingFilters;
        Dictionary<string, GameResolution> _resolutions = new Dictionary<string, GameResolution>(StringComparer.OrdinalIgnoreCase);
        InstallTarget _currentTarget;
        TargetScan _currentScan;

        // Batch update (all targets at once)
        class BatchCandidate
        {
            public InstallTarget Target;
            public TargetScan Scan;
            public List<InstallRequest> Requests = new List<InstallRequest>();
            public string GameName = "";
        }
        List<BatchCandidate> _batchUpdates = new List<BatchCandidate>();
        bool _batchDirty = true;
        bool _batchComputing;
        bool _batchComputeAgain;
        bool _batchRunning;
        int _batchStep;
        int _batchStepTotal;

        // Selection memory (per target + component)
        readonly Dictionary<string, string> _selectedTags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool _companionWanted;
        bool _suppressCompanionToggle;

        // Install panel controls (rebuilt on every details render)
        CheckBox _mfgCheck, _fmCheck, _xefgCheck, _companionCheck;
        ComboBox _mfgCombo, _fmCombo, _xefgCombo, _companionCombo;
        TextBlock _mfgStatus, _fmStatus, _xefgStatus, _companionStatus;
        TextBlock _mfgWarn, _fmWarn, _xefgWarn, _companionWarn;
        Border _companionGroup;
        Button _upgradeAllButton, _releasesRefreshButton;
        TextBlock _installSubheading;
        Button _installButton, _cancelInstallButton, _restoreButton;
        ProgressBar _progressBar;
        TextBlock _progressText;
        StackPanel _progressPanel;

        public MainWindow(AppServices services)
        {
            _svc = services;
            _t = services.I18n;
            InitializeComponent();
            DataContext = Loc.Instance;
            VersionText.Text = _svc.Version;
            UpdateThemeButtonTooltip();
            Loaded += OnWindowLoaded;
            Closing += OnWindowClosing;
            StateChanged += OnWindowStateChanged;
            _svc.I18n.Changed += OnLanguageChanged;
        }

        // ------------------------------------------------------------------ lifecycle

        async void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            ApplyWindowPlacement();
            ClampToWorkArea();
            _initialized = true;
            LoadCachedReleases();
            await RefreshLocalAsync();
            if (!_closing && !_svc.Settings.HideOpenSourceNotice)
            {
                var dontShowAgain = Dialogs.ShowOpenSourceNotice(this, _t);
                if (dontShowAgain)
                {
                    _svc.Settings.HideOpenSourceNotice = true;
                    _svc.SaveSettings();
                }
            }
            if (_svc.Settings.AutoCheckUpdates)
            {
                // Do not refresh the release lists on startup: use the cached lists and only
                // fetch once when nothing is cached yet. Manual refresh stays on the panel button.
                if (_releases.Count == 0) _ = LoadReleasesAsync();
                _ = CheckAppUpdateAsync();
            }
        }

        void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            _closing = true;
            try { if (_releaseCts != null) _releaseCts.Cancel(); } catch { }
            try { if (_opCts != null) _opCts.Cancel(); } catch { }
            try { if (_appUpdateCts != null) _appUpdateCts.Cancel(); } catch { }
            SaveWindowPlacement();
        }

        void OnWindowStateChanged(object sender, EventArgs e)
        {
            if (MaxBtn == null) return;
            var maximized = WindowState == WindowState.Maximized;
            UiAttach.SetIcon(MaxBtn, maximized ? UiAttach.CaptionRestoreGlyph : UiAttach.CaptionMaxGlyph);
        }

        void ApplyWindowPlacement()
        {
            var w = _svc.Settings.Window;
            if (w == null) return;
            try
            {
                var left = SystemParameters.VirtualScreenLeft;
                var top = SystemParameters.VirtualScreenTop;
                var width = SystemParameters.VirtualScreenWidth;
                var height = SystemParameters.VirtualScreenHeight;
                if (w.Width >= MinWidth && w.Height >= MinHeight && w.Left + 80 > left && w.Left < left + width - 80 && w.Top >= top - 20 && w.Top < top + height - 80)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual;
                    Left = w.Left;
                    Top = w.Top;
                    Width = w.Width;
                    Height = w.Height;
                }
                if (w.Maximized) WindowState = WindowState.Maximized;
            }
            catch { }
        }

        void ClampToWorkArea()
        {
            if (WindowState != WindowState.Normal) return;
            try
            {
                var area = SystemParameters.WorkArea;
                if (Width > area.Width) Width = Math.Max(MinWidth, area.Width);
                if (Height > area.Height) Height = Math.Max(MinHeight, area.Height);
                if (Left < area.Left) Left = area.Left;
                if (Top < area.Top) Top = area.Top;
                if (Left + Width > area.Right) Left = Math.Max(area.Left, area.Right - Width);
                if (Top + Height > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
            }
            catch { }
        }

        void SaveWindowPlacement()
        {
            try
            {
                Rect rect = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
                if (rect.Width >= MinWidth && rect.Height >= MinHeight)
                {
                    _svc.Settings.Window = new WindowPlacement
                    {
                        Left = rect.Left,
                        Top = rect.Top,
                        Width = rect.Width,
                        Height = rect.Height,
                        Maximized = WindowState == WindowState.Maximized
                    };
                }
                _svc.SaveSettings();
            }
            catch { }
        }

        void OnLanguageChanged()
        {
            if (_closing) return;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (_closing) return;
                Loc.Instance.RefreshAll();
                RenderAll();
                Status(T("status.ready"));
            }));
        }

        // ------------------------------------------------------------------ title bar handlers

        void OnMinClick(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        void OnMaxClick(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        void OnCloseClick(object sender, RoutedEventArgs e)
        {
            Close();
        }

        async void OnLibraryRefreshClick(object sender, RoutedEventArgs e)
        {
            if (_busy || _refreshing) return;
            _batchDirty = true;
            Status(T("status.refreshing"));
            await RefreshLocalAsync();
            Status(T("status.refreshed"));
        }

        async void OnReleasesRefreshClick(object sender, RoutedEventArgs e)
        {
            if (_busy || _releasesLoading) return;
            Status(T("status.refreshing"));
            await LoadReleasesAsync();
            Status(T("status.refreshed"));
        }

        void ApplyReleasesLoadingVisual()
        {
            if (_releasesRefreshButton != null)
            {
                _releasesRefreshButton.IsEnabled = !_releasesLoading;
                _releasesRefreshButton.ToolTip = T(_releasesLoading ? "status.refreshing" : "btn.refreshReleases");
            }
            if (_installSubheading != null)
            {
                _installSubheading.Text = T(_releasesLoading ? "install.subheadingRefreshing" : "install.subheading");
            }
        }

        async         void OnSettingsClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            if (SettingsDialog.ShowDialog(this, _svc))
            {
                Loc.Instance.RefreshAll();
                RenderAll();
                _batchDirty = true;
                await RefreshLocalAsync();
            }
        }

        void OnThemeClick(object sender, RoutedEventArgs e)
        {
            var current = SettingsStore.NormalizeTheme(_svc.Settings.Theme);
            var menu = new ContextMenu();
            var menuStyle = Application.Current.TryFindResource("ThemeMenu") as Style;
            if (menuStyle != null) menu.Style = menuStyle;
            var itemStyle = Application.Current.TryFindResource("ThemeMenuItem") as Style;
            foreach (var mode in ThemeModes)
            {
                var item = new MenuItem
                {
                    Header = T("theme." + mode),
                    IsCheckable = true,
                    IsChecked = string.Equals(mode, current, StringComparison.OrdinalIgnoreCase)
                };
                if (itemStyle != null) item.Style = itemStyle;
                var chosen = mode;
                item.Click += delegate { ApplyThemeMode(chosen); };
                menu.Items.Add(item);
            }
            menu.PlacementTarget = ThemeButton;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        void ApplyThemeMode(string mode)
        {
            var normalized = SettingsStore.NormalizeTheme(mode);
            _svc.Settings.Theme = normalized;
            _svc.SaveSettings();
            Theme.Apply(normalized);
            UpdateThemeButtonTooltip();
        }

        void OnUpdateAppClick(object sender, RoutedEventArgs e)
        {
            if (_newerAppRelease == null) return;
            var url = !string.IsNullOrEmpty(_newerAppRelease.HtmlUrl) ? _newerAppRelease.HtmlUrl : ExternalLinks.ProjectUrl + "/releases";
            ExternalLinks.OpenUrl(url);
        }

        async void OnCheckUpdateClick(object sender, RoutedEventArgs e)
        {
            if (_appUpdateCts != null)
            {
                Status(T("update.check.busy"));
                return;
            }
            await CheckAppUpdateAsync(true);
        }

        void UpdateThemeButtonTooltip()
        {
            if (ThemeButton == null) return;
            var mode = SettingsStore.NormalizeTheme(_svc.Settings.Theme);
            ThemeButton.ToolTip = T("theme.tooltip", T("theme." + mode));
        }

        void UpdateNewerReleaseButton()
        {
            if (UpdateAppButton == null) return;
            if (_newerAppRelease == null)
            {
                UpdateAppButton.Visibility = Visibility.Collapsed;
                return;
            }
            UpdateAppButton.Content = T("update.app.available", _newerAppRelease.Tag);
            UpdateAppButton.ToolTip = T("update.app.tooltip", _newerAppRelease.Tag);
            UpdateAppButton.Visibility = Visibility.Visible;
        }

        void OnRedOtterRepoClick(object sender, RoutedEventArgs e)
        {
            ExternalLinks.OpenUrl(ExternalLinks.RedOtterUrl);
        }

        void OpenRedOtterFolder()
        {
            ExternalLinks.OpenFolder((_svc.Settings.RedOtterDir ?? "").Trim());
        }

        async void OnSelectRedOtterClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            string dir, error;
            if (!RedOtterPicker.Pick(this, _t, out dir, out error))
            {
                if (!string.IsNullOrEmpty(error))
                    Dialogs.ShowMessage(this, _t.T("dialog.selectRedOtter.title"), error, true);
                return;
            }
            _svc.Settings.RedOtterDir = dir;
            _svc.SaveSettings();
            _svc.Log.Info("RedOtter directory selected: " + dir);
            _selectingRedOtter = true;
            _selectedGameKey = null;
            if (DetailsScroll != null) DetailsScroll.ScrollToTop();
            _batchDirty = true;
            await RefreshLocalAsync();
            UpdateRedOtterCard();
        }

        async void OnRedOtterCardClick(object sender, MouseButtonEventArgs e)
        {
            if (_busy || _selectingRedOtter) return;
            _selectingRedOtter = true;
            _selectedGameKey = null;
            ClearGameSelectionVisual();
            if (DetailsScroll != null) DetailsScroll.ScrollToTop();
            await RefreshLocalAsync();
        }

        void OnLibraryFilterChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_refreshingFilters) return;
            var item = LibraryFilterCombo.SelectedItem as ComboBoxItem;
            if (item == null) return;
            var id = item.Tag as string;
            if (string.IsNullOrEmpty(id)) return;
            _libraryFilter = id;
            RenderGameList();
        }

        void AddFilterItem(string id, string label)
        {
            LibraryFilterCombo.Items.Add(new ComboBoxItem { Tag = id, Content = label });
        }

        void RefreshLibraryFilterItems()
        {
            if (LibraryFilterCombo == null || _refreshingFilters) return;
            _refreshingFilters = true;
            try
            {
                var sources = new List<string> { "Steam", "XBOX", "Epic", "Manual" };
                if (_library != null && _library.Loaded)
                {
                    foreach (var g in _library.Games)
                    {
                        if (string.IsNullOrEmpty(g.Source)) continue;
                        var exists = false;
                        foreach (var s in sources)
                        {
                            if (string.Equals(s, g.Source, StringComparison.OrdinalIgnoreCase)) { exists = true; break; }
                        }
                        if (!exists) sources.Add(g.Source);
                    }
                }
                LibraryFilterCombo.Items.Clear();
                AddFilterItem("all", T("library.filter.all"));
                AddFilterItem("installed", T("library.filter.installed"));
                AddFilterItem("uninstalled", T("library.filter.uninstalled"));
                var sep = new Border { Height = 1, Width = 260, Margin = new Thickness(2, 4, 2, 4) };
                sep.SetResourceReference(Border.BackgroundProperty, "ThemeBorder");
                LibraryFilterCombo.Items.Add(new ComboBoxItem { Content = sep, IsEnabled = false, Focusable = false, IsHitTestVisible = false, Padding = new Thickness(0) });
                foreach (var s in sources) AddFilterItem("source:" + s.ToLowerInvariant(), s);

                ComboBoxItem match = null;
                foreach (var obj in LibraryFilterCombo.Items)
                {
                    var ci = obj as ComboBoxItem;
                    if (ci != null && string.Equals(ci.Tag as string, _libraryFilter, StringComparison.OrdinalIgnoreCase)) { match = ci; break; }
                }
                if (match == null)
                {
                    _libraryFilter = "all";
                    match = LibraryFilterCombo.Items[0] as ComboBoxItem;
                }
                LibraryFilterCombo.SelectedItem = match;
            }
            finally { _refreshingFilters = false; }
        }

        bool GameMatchesLibraryFilter(GameEntry game, GameResolution res)
        {
            if (string.IsNullOrEmpty(_libraryFilter) || _libraryFilter == "all") return true;
            if (_libraryFilter == "installed") return res != null && res.Eligible;
            if (_libraryFilter == "uninstalled") return res == null || !res.Eligible;
            if (_libraryFilter.StartsWith("source:", StringComparison.OrdinalIgnoreCase))
            {
                var want = _libraryFilter.Substring(7);
                return string.Equals(game.Source ?? "", want, StringComparison.OrdinalIgnoreCase);
            }
            return true;
        }

        async void OnGameSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSelection) return;
            if (_busy)
            {
                RestoreGameSelectionVisual();
                return;
            }
            var item = GameList.SelectedItem as ListBoxItem;
            var key = item != null ? item.Tag as string : null;
            if (key == null) return;
            _selectingRedOtter = false;
            _selectedGameKey = key;
            if (DetailsScroll != null) DetailsScroll.ScrollToTop();
            await RefreshLocalAsync();
        }

        void RestoreGameSelectionVisual()
        {
            _suppressSelection = true;
            try
            {
                if (_selectingRedOtter)
                {
                    GameList.SelectedItem = null;
                    return;
                }
                ListBoxItem match = null;
                foreach (var obj in GameList.Items)
                {
                    var item = obj as ListBoxItem;
                    if (item != null && string.Equals(item.Tag as string, _selectedGameKey, StringComparison.OrdinalIgnoreCase)) { match = item; break; }
                }
                GameList.SelectedItem = match;
            }
            finally { _suppressSelection = false; }
        }

        void ClearGameSelectionVisual()
        {
            _suppressSelection = true;
            GameList.SelectedItem = null;
            _suppressSelection = false;
        }

        // ------------------------------------------------------------------ helpers

        string T(string key, params object[] args)
        {
            return _t.T(key, args);
        }

        void Status(string text)
        {
            StatusText.Text = text ?? "";
        }

        string EffectiveLibraryPath()
        {
            var configured = (_svc.Settings.LibraryPath ?? "").Trim();
            if (configured.Length > 0) return configured;
            return LibraryReader.DefaultLibraryPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        }

        static TextBlock Lbl(string text, string styleKey, Thickness? margin = null)
        {
            var block = new TextBlock { Text = text ?? "" };
            block.SetResourceReference(FrameworkElement.StyleProperty, styleKey);
            if (margin.HasValue) block.Margin = margin.Value;
            return block;
        }

        static TextBlock LblColor(string text, string styleKey, string colorKey, Thickness? margin = null)
        {
            var block = Lbl(text, styleKey, margin);
            block.SetResourceReference(TextBlock.ForegroundProperty, colorKey);
            return block;
        }

        static Button LinkButton(string text, double fontSize, Action onClick, Thickness? padding = null, Thickness? margin = null)
        {
            var button = new Button
            {
                Content = text ?? "",
                FontSize = fontSize,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            var style = Application.Current != null ? Application.Current.TryFindResource("LinkButton") as Style : null;
            if (style != null) button.Style = style;
            button.Padding = padding ?? new Thickness(0);
            if (margin.HasValue) button.Margin = margin.Value;
            button.Click += delegate { onClick(); };
            return button;
        }

        static Border Card()
        {
            var border = new Border();
            border.SetResourceReference(FrameworkElement.StyleProperty, "CardStyle");
            return border;
        }

        /// <summary>Warning text where the word "RedOtter" links to the RedOtter project page.</summary>
        static TextBlock RedOtterLinkLine(string text)
        {
            const string word = "RedOtter";
            var block = Lbl("", "BodyText");
            block.SetResourceReference(TextBlock.ForegroundProperty, "ThemeWarning");
            var value = text ?? "";
            var idx = value.IndexOf(word, StringComparison.Ordinal);
            if (idx < 0)
            {
                block.Text = value;
                return block;
            }
            if (idx > 0) block.Inlines.Add(new Run(value.Substring(0, idx)));
            var link = new Hyperlink(new Run(word));
            var style = Application.Current != null ? Application.Current.TryFindResource("StandaloneLink") as Style : null;
            if (style != null) link.Style = style;
            link.ToolTip = ExternalLinks.RedOtterUrl;
            link.Click += delegate { ExternalLinks.OpenUrl(ExternalLinks.RedOtterUrl); };
            block.Inlines.Add(link);
            var end = idx + word.Length;
            if (end < value.Length) block.Inlines.Add(new Run(value.Substring(end)));
            return block;
        }

        static Border Banner(string styleKey)
        {
            var border = new Border();
            border.SetResourceReference(FrameworkElement.StyleProperty, styleKey);
            return border;
        }

        string InstallRequestError(AssetSelection sel)
        {
            var text = T(sel.ErrorKey);
            if (!string.IsNullOrEmpty(sel.ErrorDetail)) text = T("error.detailSimple", text, sel.ErrorDetail);
            return text;
        }

        ReleaseInfo SelectedReleaseInfo(ComboBox combo)
        {
            var entry = combo != null ? combo.SelectedItem as ComboEntry : null;
            return entry != null ? entry.Value as ReleaseInfo : null;
        }

        void FillReleaseCombo(ComboBox combo, string componentKey, string targetKey, string installedTagHint)
        {
            combo.DisplayMemberPath = "Label";
            combo.Items.Clear();
            List<ReleaseInfo> list;
            _releases.TryGetValue(componentKey, out list);
            var filtered = ComponentCatalog.FilterReleases(componentKey, list);
            string memo;
            _selectedTags.TryGetValue(targetKey + "|" + componentKey, out memo);
            int selectIndex = 0;
            if (memo != null)
            {
                for (int i = 0; i < filtered.Count; i++)
                {
                    if (string.Equals(filtered[i].Tag, memo, StringComparison.OrdinalIgnoreCase)) { selectIndex = i; break; }
                }
            }
            foreach (var rel in filtered)
            {
                var display = rel.Tag;
                if (rel.PublishedAt > DateTimeOffset.MinValue) display += "  ·  " + rel.PublishedAt.ToLocalTime().ToString("yyyy-MM-dd");
                combo.Items.Add(new ComboEntry(display, rel));
            }
            if (filtered.Count > 0)
            {
                combo.SelectedIndex = selectIndex;
                if (memo == null && installedTagHint != null)
                {
                    for (int i = 0; i < filtered.Count; i++)
                    {
                        if (string.Equals(filtered[i].Tag, installedTagHint, StringComparison.OrdinalIgnoreCase)) { combo.SelectedIndex = i; break; }
                    }
                }
            }
        }

        // ------------------------------------------------------------------ data loading

        void LoadCachedReleases()
        {
            foreach (var def in ComponentCatalog.All)
            {
                var entry = ReleaseCache.Load(_svc.Paths.ReleaseCacheDir, def.Owner, def.Repo, _svc.Log);
                if (entry == null) continue;
                _releases[def.Key] = entry.Releases;
                _releaseFetchedAt[def.Key] = entry.FetchedAt;
            }
        }

        async Task LoadReleasesAsync()
        {
            if (_releasesLoading) return;
            _releasesLoading = true;
            ApplyReleasesLoadingVisual();
            _releaseErrors.Clear();
            var cts = new CancellationTokenSource();
            _releaseCts = cts;
            try
            {
                foreach (var def in ComponentCatalog.All)
                {
                    if (cts.IsCancellationRequested) break;
                    try
                    {
                        var list = await _svc.Http.FetchReleasesAsync(def.Owner, def.Repo, cts.Token);
                        ReleaseCache.Save(_svc.Paths.ReleaseCacheDir, def.Owner, def.Repo, list, _svc.Log);
                        _releases[def.Key] = list;
                        _releaseFetchedAt[def.Key] = DateTimeOffset.UtcNow;
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        _svc.Log.Warn("Release fetch failed for " + def.Key + ": " + ex.Message);
                        _releaseErrors[def.Key] = ex;
                    }
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                _releasesLoading = false;
                _releaseCts = null;
                ApplyReleasesLoadingVisual();
                if (!_closing)
                {
                    _batchDirty = true;
                    await RefreshLocalAsync();
                }
            }
        }

        static Version ParseVersionTag(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var s = text.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
            int cut = s.IndexOf('-');
            if (cut >= 0) s = s.Substring(0, cut);
            cut = s.IndexOf('+');
            if (cut >= 0) s = s.Substring(0, cut);
            Version v;
            if (!Version.TryParse(s, out v)) return null;
            if (v.Major < 0 || v.Minor < 0) return null;
            return new Version(v.Major, v.Minor, v.Build > 0 ? v.Build : 0);
        }

        async Task CheckAppUpdateAsync(bool manual = false)
        {
            if (_appUpdateCts != null)
            {
                if (manual) Status(T("update.check.busy"));
                return;
            }
            var cts = new CancellationTokenSource();
            _appUpdateCts = cts;
            if (manual) Status(T("update.check.checking"));
            try
            {
                var releases = await _svc.Http.FetchReleasesAsync("xTxAxx", "MFG-AutoUpgrade", cts.Token);
                var current = ParseVersionTag(_svc.Version);
                if (current == null) return;
                Version best = null;
                ReleaseInfo newest = null;
                foreach (var rel in releases)
                {
                    if (rel == null || rel.Draft) continue;
                    var v = ParseVersionTag(rel.Tag);
                    if (v == null) continue;
                    if (best == null || v.CompareTo(best) > 0)
                    {
                        best = v;
                        newest = rel;
                    }
                }
                if (best != null && best.CompareTo(current) > 0)
                {
                    _newerAppRelease = newest;
                    if (!_closing)
                    {
                        UpdateNewerReleaseButton();
                        if (manual) Status(T("update.check.found", newest.Tag));
                    }
                }
                else
                {
                    _newerAppRelease = null;
                    if (!_closing)
                    {
                        UpdateNewerReleaseButton();
                        if (manual) Status(T("update.check.upToDate"));
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                _svc.Log.Warn("App update check failed: " + ex.Message);
                if (manual && !_closing)
                    Dialogs.ShowMessage(this, T("update.check.title"), DescribeException(ex), true);
            }
            finally
            {
                if (_appUpdateCts == cts) _appUpdateCts = null;
                try { cts.Dispose(); } catch { }
            }
        }

        class LocalSnapshot
        {
            public RedOtterValidation Validation;
            public LibraryResult Library;
            public Dictionary<string, GameResolution> Resolutions = new Dictionary<string, GameResolution>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, bool> RunningByGame = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            public InstallTarget Target;
            public TargetScan Scan;
            public bool SelectedGameExists;
        }

        LocalSnapshot ComputeLocal(bool selectingRed, string gameKey, StateData state, Dictionary<string, List<ReleaseInfo>> releases)
        {
            var snap = new LocalSnapshot();
            snap.Validation = RedOtterValidator.Validate(_svc.Settings.RedOtterDir);
            snap.Library = LibraryReader.Load(EffectiveLibraryPath());
            if (snap.Library.Loaded)
            {
                foreach (var game in snap.Library.Games)
                {
                    var res = TargetResolver.ResolveGame(game);
                    snap.Resolutions[game.InternalKey] = res;
                }
            }
            foreach (var pair in snap.Resolutions)
            {
                if (!pair.Value.Eligible) continue;
                try
                {
                    snap.RunningByGame[pair.Key] = ProcessDetector.IsGameRunning(pair.Value.GameRoot);
                }
                catch { }
            }
            snap.SelectedGameExists = gameKey != null && snap.Resolutions.ContainsKey(gameKey);
            InstallTarget target = null;
            if (!selectingRed && snap.SelectedGameExists)
            {
                var res = snap.Resolutions[gameKey];
                if (res.Eligible) target = res.ToTarget();
            }
            else if (snap.Validation.Valid)
            {
                target = TargetResolver.ResolveRedOtter(snap.Validation.Dir);
            }
            snap.Target = target;
            if (target != null)
            {
                try { snap.Scan = TargetInspector.Scan(target, state, releases, _svc.Paths.DataDir, _svc.Settings.RedOtterDir); }
                catch (Exception ex) { _svc.Log.Error("Target scan failed", ex); }
            }
            return snap;
        }

        async Task RefreshLocalSilentAsync()
        {
            var selectingRed = _selectingRedOtter;
            var gameKey = _selectedGameKey;
            var state = _svc.State.Data;
            var releasesSnapshot = new Dictionary<string, List<ReleaseInfo>>(_releases, StringComparer.OrdinalIgnoreCase);
            var snap = await Task.Run(delegate { return ComputeLocal(selectingRed, gameKey, state, releasesSnapshot); });
            ApplySnapshot(snap, selectingRed, gameKey);
        }

        async Task RefreshLocalAsync()
        {
            if (_refreshing)
            {
                _refreshAgain = true;
                return;
            }
            _refreshing = true;
            try
            {
                do
                {
                    _refreshAgain = false;
                    var selectingRed = _selectingRedOtter;
                    var gameKey = _selectedGameKey;
                    var state = _svc.State.Data;
                    var releasesSnapshot = new Dictionary<string, List<ReleaseInfo>>(_releases, StringComparer.OrdinalIgnoreCase);
                    LocalSnapshot snap;
                    try
                    {
                        snap = await Task.Run(delegate { return ComputeLocal(selectingRed, gameKey, state, releasesSnapshot); });
                    }
                    catch (Exception ex)
                    {
                        _svc.Log.Error("Local scan failed", ex);
                        Status(DescribeException(ex));
                        break;
                    }
                    ApplySnapshot(snap, selectingRed, gameKey);
                    if (!selectingRed && !snap.SelectedGameExists)
                    {
                        _selectingRedOtter = true;
                        _selectedGameKey = null;
                    }
                    RenderAll();
                } while (_refreshAgain);
            }
            finally
            {
                _refreshing = false;
            }
            if (_batchDirty && !_busy && !_closing)
            {
                _batchDirty = false;
                _ = RefreshBatchUpdatesAsync();
            }
        }

        void ApplySnapshot(LocalSnapshot snap, bool selectingRed, string gameKey)
        {
            _redOtterValidation = snap.Validation;
            _library = snap.Library;
            _resolutions = snap.Resolutions;
            _gameRunning = snap.RunningByGame;
            _currentTarget = snap.Target;
            _currentScan = snap.Scan;
        }

        Dictionary<string, bool> _gameRunning = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        // ------------------------------------------------------------------ rendering

        void RenderAll()
        {
            if (!_initialized) return;
            Loc.Instance.RefreshAll();
            UpdateRedOtterCard();
            RenderGameList();
            RenderDetails();
            UpdateFooter();
            UpdateThemeButtonTooltip();
            UpdateNewerReleaseButton();
            UpdateBatchUpdateButton();
        }

        void UpdateFooter()
        {
            var dataDir = _svc.Paths.DataDir + (_svc.Paths.UsedFallback ? "  " + T("settings.data.fallbackShort") : "");
            DataDirText.Text = T("status.dataDir", dataDir);
            StatusText.Text = StatusText.Text ?? "";
        }

        void UpdateRedOtterCard()
        {
            var validation = _redOtterValidation ?? RedOtterValidator.Validate(_svc.Settings.RedOtterDir);
            var dir = (_svc.Settings.RedOtterDir ?? "").Trim();
            RedOtterPathText.Text = string.IsNullOrEmpty(dir) ? T("redotter.none") : dir;
            if (RedOtterRepoLink != null) RedOtterRepoLink.ToolTip = ExternalLinks.RedOtterUrl;
            if (validation.Valid)
            {
                RedOtterStatusText.Text = T("redotter.valid");
                RedOtterStatusText.SetResourceReference(TextBlock.ForegroundProperty, "ThemeSuccess");
            }
            else
            {
                RedOtterStatusText.Text = string.IsNullOrWhiteSpace(_svc.Settings.RedOtterDir)
                    ? T("redotter.noneHint")
                    : T("redotter.invalid", validation.MissingSummary);
                RedOtterStatusText.SetResourceReference(TextBlock.ForegroundProperty, "ThemeWarning");
            }
            RedOtterCard.SetResourceReference(Border.BackgroundProperty, _selectingRedOtter ? "ThemeSelected" : "ThemeCardBg");
            RedOtterCard.SetResourceReference(Border.BorderBrushProperty, _selectingRedOtter ? "ThemeAccentBorder" : "ThemeHairline");
        }

        string RedOtterStatusLabel(GameResolution res)
        {
            if (res == null) return T("game.redotter.notInstalled");
            if (res.Status == "missing-root") return T("game.pathMissing");
            if (res.Status == "no-record") return T("game.redotter.notInstalled");
            if (res.Status == "inapplicable") return T("status.inapplicableMode", string.IsNullOrEmpty(res.InstallMode) ? "?" : res.InstallMode);
            if (res.Status == "incomplete") return T("game.redotter.incomplete");
            return T("game.redotter.installed");
        }

        void RenderGameList()
        {
            RefreshLibraryFilterItems();
            _suppressSelection = true;
            GameList.Items.Clear();
            int count = 0;
            int selectIndex = -1;
            if (_library != null && _library.Loaded)
            {
                for (int i = 0; i < _library.Games.Count; i++)
                {
                    var game = _library.Games[i];
                    GameResolution res;
                    _resolutions.TryGetValue(game.InternalKey, out res);
                    if (!GameMatchesLibraryFilter(game, res)) continue;
                    var content = BuildGameItemContent(game, res);
                    var item = new ListBoxItem { Content = content, Tag = game.InternalKey };
                    if (_busy) item.IsEnabled = false;
                    GameList.Items.Add(item);
                    if (!_selectingRedOtter && string.Equals(game.InternalKey, _selectedGameKey, StringComparison.OrdinalIgnoreCase)) selectIndex = count;
                    count++;
                }
            }
            if (selectIndex >= 0) GameList.SelectedIndex = selectIndex;
            _suppressSelection = false;
            GameCountText.Text = _library != null && _library.Loaded ? T("sidebar.gameCount", count) : "";
            if (_library != null && !_library.Loaded)
            {
                LibraryInfoText.Text = T("library.error", _library.Path, T(_library.ErrorKey ?? "error.library.invalid"));
                LibraryInfoText.Visibility = Visibility.Visible;
            }
            else
            {
                LibraryInfoText.Text = "";
                LibraryInfoText.Visibility = Visibility.Collapsed;
            }
        }

        UIElement BuildGameItemContent(GameEntry game, GameResolution res)
        {
            var name = string.IsNullOrWhiteSpace(game.Name) ? T("game.unnamed") : game.Name;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var iconHost = new Grid { Width = 40, Height = 40, VerticalAlignment = VerticalAlignment.Center };
            var frame = new Border { CornerRadius = new CornerRadius(6) };
            frame.SetResourceReference(Border.BackgroundProperty, "ThemeCardBg");
            frame.Clip = new RectangleGeometry(new Rect(0, 0, 40, 40), 6, 6);
            var iconInside = new Grid();
            var initial = new TextBlock
            {
                Text = string.IsNullOrEmpty(name) ? "?" : name.Substring(0, 1).ToUpperInvariant(),
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            initial.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
            iconInside.Children.Add(initial);
            var image = new Image { Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            iconInside.Children.Add(image);
            frame.Child = iconInside;
            iconHost.Children.Add(frame);
            var stroke = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), IsHitTestVisible = false };
            stroke.SetResourceReference(Border.BorderBrushProperty, "ThemeHairline");
            iconHost.Children.Add(stroke);
            Grid.SetColumn(iconHost, 0);
            grid.Children.Add(iconHost);

            string artPath;
            bool artIsIcon;
            ResolveGameArtwork(game, out artPath, out artIsIcon);
            if (!string.IsNullOrEmpty(artPath))
            {
                LocalArtwork.Load(artPath, ArtworkPixels(40), artIsIcon, delegate(ImageSource loaded)
                {
                    if (loaded == null) return;
                    var bitmap = loaded as BitmapSource;
                    image.Stretch = bitmap != null && bitmap.PixelHeight > bitmap.PixelWidth * 1.15 ? Stretch.UniformToFill : Stretch.Uniform;
                    image.Source = loaded;
                    image.Visibility = Visibility.Visible;
                    initial.Visibility = Visibility.Collapsed;
                });
            }

            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 2, 0) };
            var titleRow = new DockPanel();
            bool running;
            _gameRunning.TryGetValue(game.InternalKey, out running);
            if (running)
            {
                var runBadge = LblColor(T("game.running"), "FaintText", "ThemeWarning");
                DockPanel.SetDock(runBadge, Dock.Right);
                titleRow.Children.Add(runBadge);
            }
            var nameBlock = Lbl(name, "RowTitleText");
            nameBlock.TextTrimming = TextTrimming.CharacterEllipsis;
            titleRow.Children.Add(nameBlock);
            textStack.Children.Add(titleRow);

            var metaRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            if (!string.IsNullOrEmpty(game.Source))
            {
                var sourceText = Lbl(game.Source, "CaptionText");
                sourceText.Margin = new Thickness(0, 0, 8, 0);
                sourceText.TextTrimming = TextTrimming.CharacterEllipsis;
                sourceText.MaxWidth = 96;
                metaRow.Children.Add(sourceText);
            }
            var dot = new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, StatusDotKey(res));
            metaRow.Children.Add(dot);
            var statusText = Lbl(RedOtterStatusLabel(res), "CaptionText");
            statusText.TextTrimming = TextTrimming.CharacterEllipsis;
            statusText.ToolTip = statusText.Text;
            metaRow.Children.Add(statusText);
            textStack.Children.Add(metaRow);
            if (res == null || !res.Eligible) textStack.Opacity = 0.78;
            Grid.SetColumn(textStack, 1);
            grid.Children.Add(textStack);
            return grid;
        }

        static string StatusDotKey(GameResolution res)
        {
            if (res == null) return "ThemeMuted";
            if (res.Status == "installed") return "ThemeSuccess";
            if (res.Status == "incomplete" || res.Status == "missing-root") return "ThemeWarning";
            return "ThemeMuted";
        }

        static void ResolveGameArtwork(GameEntry game, out string path, out bool isIcon)
        {
            path = null;
            isIcon = false;
            try
            {
                if (!string.IsNullOrEmpty(game.CustomCoverPath) && File.Exists(game.CustomCoverPath)) { path = game.CustomCoverPath; return; }
                if (!string.IsNullOrEmpty(game.CoverPath) && File.Exists(game.CoverPath)) { path = game.CoverPath; return; }
                if (!string.IsNullOrEmpty(game.ExePath) && File.Exists(game.ExePath)) { path = game.ExePath; isIcon = true; }
            }
            catch { path = null; isIcon = false; }
        }

        int ArtworkPixels(int dips)
        {
            double scale = 1.0;
            try { scale = VisualTreeHelper.GetDpi(this).DpiScaleX; } catch { scale = 1.0; }
            if (scale < 1.0) scale = 1.0;
            return (int)Math.Ceiling(dips * scale);
        }

        void RenderDetails()
        {
            DetailsPanel.Children.Clear();
            ResetPanelReferences();
            if (_selectingRedOtter) RenderRedOtterDetails();
            else RenderGameDetails();
        }

        void ResetPanelReferences()
        {
            _mfgCheck = _fmCheck = _xefgCheck = _companionCheck = null;
            _mfgCombo = _fmCombo = _xefgCombo = _companionCombo = null;
            _companionGroup = null;
            _mfgStatus = _fmStatus = _xefgStatus = _companionStatus = null;
            _mfgWarn = _fmWarn = _xefgWarn = _companionWarn = null;
            _upgradeAllButton = null;
            _releasesRefreshButton = null;
            _installSubheading = null;
            _installButton = _cancelInstallButton = _restoreButton = null;
            _progressBar = null;
            _progressText = null;
            _progressPanel = null;
        }

        void RenderRedOtterDetails()
        {
            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            var roDir = (_svc.Settings.RedOtterDir ?? "").Trim();
            var titleLink = LinkButton(T("redotter.brand") + " " + T("redotter.titleSuffix"), 20, delegate { OpenRedOtterFolder(); });
            if (!string.IsNullOrEmpty(roDir)) titleLink.ToolTip = roDir;
            header.Children.Add(titleLink);
            header.Children.Add(Lbl(T("details.redotter.subtitle"), "CaptionText", new Thickness(0, 4, 0, 0)));
            DetailsPanel.Children.Add(header);

            var validation = _redOtterValidation ?? RedOtterValidator.Validate(_svc.Settings.RedOtterDir);
            if (!validation.Valid)
            {
                var box = Banner("WarningBoxStyle");
                box.Margin = new Thickness(0, 0, 0, 14);
                var stack = new StackPanel();
                var reason = string.IsNullOrWhiteSpace(_svc.Settings.RedOtterDir)
                    ? T("redotter.noneHint")
                    : T("redotter.invalid", validation.MissingSummary);
                stack.Children.Add(LblColor(reason, "BodyText", "ThemeWarning"));
                stack.Children.Add(Lbl(T("redotter.invalidHint"), "CaptionText", new Thickness(0, 6, 0, 0)));
                box.Child = stack;
                DetailsPanel.Children.Add(box);
                return;
            }

            if (_currentTarget == null || _currentScan == null)
            {
                var box = Banner("InfoBoxStyle");
                var stack = new StackPanel();
                stack.Children.Add(Lbl(T("details.redotter.waiting"), "BodyText"));
                box.Child = stack;
                DetailsPanel.Children.Add(box);
                return;
            }

            DetailsPanel.Children.Add(BuildInstallCard(_currentTarget, _currentScan));
            DetailsPanel.Children.Add(BuildInfoCard(_currentTarget, null));
            DetailsPanel.Children.Add(BuildStatusCard(_currentTarget, _currentScan));
        }

        void RenderGameDetails()
        {
            GameResolution res = null;
            if (_selectedGameKey != null) _resolutions.TryGetValue(_selectedGameKey, out res);
            var game = res != null ? res.Game : null;
            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            var title = game != null && !string.IsNullOrWhiteSpace(game.Name) ? game.Name : T("game.unnamed");
            if (game != null && !string.IsNullOrEmpty(res.GameRoot) && Directory.Exists(res.GameRoot))
            {
                var gameRoot = res.GameRoot;
                var titleLink = LinkButton(title, 20, delegate { ExternalLinks.OpenFolder(gameRoot); });
                titleLink.ToolTip = gameRoot;
                header.Children.Add(titleLink);
            }
            else
            {
                header.Children.Add(Lbl(title, "PageTitleText"));
            }
            if (game != null)
            {
                var sub = (string.IsNullOrEmpty(game.Source) ? "" : game.Source + "  ·  ") + RedOtterStatusLabel(res);
                header.Children.Add(Lbl(sub, "CaptionText", new Thickness(0, 4, 0, 0)));
            }
            DetailsPanel.Children.Add(header);

            if (res == null)
            {
                var box = Banner("InfoBoxStyle");
                box.Child = Lbl(T("game.notFound"), "BodyText");
                DetailsPanel.Children.Add(box);
                return;
            }

            if (!res.Eligible)
            {
                DetailsPanel.Children.Add(BuildInfoCard(null, res));
                var box = Banner("WarningBoxStyle");
                box.Margin = new Thickness(0, 0, 0, 14);
                var stack = new StackPanel();
                string reasonKey;
                if (res.IneligibleReasonKey == "reason.inapplicable") reasonKey = "reason.inapplicable";
                else if (res.IneligibleReasonKey == "reason.pathMissing") reasonKey = "reason.pathMissing";
                else reasonKey = "reason.notInstalled";
                string reason = reasonKey == "reason.inapplicable"
                    ? T("reason.inapplicable", string.IsNullOrEmpty(res.InstallMode) ? "?" : res.InstallMode)
                    : T(reasonKey);
                if (reasonKey == "reason.notInstalled") stack.Children.Add(RedOtterLinkLine(reason));
                else stack.Children.Add(LblColor(reason, "BodyText", "ThemeWarning"));
                stack.Children.Add(Lbl(T("reason.readonlyHint"), "CaptionText", new Thickness(0, 6, 0, 0)));
                box.Child = stack;
                DetailsPanel.Children.Add(box);
                return;
            }

            if (_currentTarget == null || _currentScan == null)
            {
                DetailsPanel.Children.Add(BuildInfoCard(res.ToTarget(), res));
                var box = Banner("InfoBoxStyle");
                box.Child = Lbl(T("details.game.waiting"), "BodyText");
                DetailsPanel.Children.Add(box);
                return;
            }

            DetailsPanel.Children.Add(BuildInstallCard(_currentTarget, _currentScan));
            DetailsPanel.Children.Add(BuildInfoCard(_currentTarget, res));
            DetailsPanel.Children.Add(BuildStatusCard(_currentTarget, _currentScan));
        }

        void AddInfoRow(StackPanel parent, string label, params TextBlock[] values)
        {
            AddInfoRow(parent, label, 148, values);
        }

        void AddInfoRow(StackPanel parent, string label, double labelWidth, params TextBlock[] values)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var labelBlock = Lbl(label, "CaptionText");
            labelBlock.VerticalAlignment = VerticalAlignment.Top;
            labelBlock.Margin = new Thickness(0, 2, 8, 0);
            Grid.SetColumn(labelBlock, 0);
            grid.Children.Add(labelBlock);
            var stack = new StackPanel();
            foreach (var value in values) stack.Children.Add(value);
            Grid.SetColumn(stack, 1);
            grid.Children.Add(stack);
            parent.Children.Add(grid);
        }

        static DockPanel BuildCardHeader(string title, FrameworkElement rightTag)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            if (rightTag != null)
            {
                rightTag.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(rightTag, Dock.Right);
                row.Children.Add(rightTag);
            }
            var titleBlock = Lbl(title, "RowTitleText");
            titleBlock.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(titleBlock);
            return row;
        }

        static FrameworkElement TagWithDot(string text, string colorKey)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var dot = new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, colorKey);
            panel.Children.Add(dot);
            var label = LblColor(text, "CaptionText", colorKey);
            label.VerticalAlignment = VerticalAlignment.Center;
            panel.Children.Add(label);
            return panel;
        }

        static TextBlock PathValueText(string root, string fullPath)
        {
            var display = Dialogs.PathUnderRoot(root, fullPath);
            var trimmed = display.TrimEnd('\\', '/');
            var cut = trimmed.LastIndexOfAny(new[] { '\\', '/' });
            var dirPart = cut >= 0 ? display.Substring(0, cut + 1) : "";
            var namePart = cut >= 0 ? display.Substring(cut + 1) : display;
            var text = new TextBlock
            {
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = fullPath
            };
            var dirRun = new Run(dirPart);
            dirRun.SetResourceReference(TextElement.ForegroundProperty, "ThemeMuted");
            var nameRun = new Run(namePart);
            nameRun.SetResourceReference(TextElement.ForegroundProperty, "ThemeInk");
            text.Inlines.Add(dirRun);
            text.Inlines.Add(nameRun);
            return text;
        }

        static TextBlock VersionFileValue(string version, string fileName, string fullPath = null)
        {
            var text = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
            if (!string.IsNullOrEmpty(version))
            {
                var verRun = new Run(version);
                verRun.SetResourceReference(TextElement.ForegroundProperty, "ThemeInk");
                verRun.FontWeight = FontWeights.Medium;
                text.Inlines.Add(verRun);
            }
            if (!string.IsNullOrEmpty(fileName))
            {
                if (!string.IsNullOrEmpty(version)) text.Inlines.Add(new Run("  "));
                var fileRun = new Run(fileName);
                fileRun.FontFamily = new FontFamily("Cascadia Mono, Consolas");
                fileRun.FontSize = 11.5;
                fileRun.SetResourceReference(TextElement.ForegroundProperty, "ThemeMuted");
                text.Inlines.Add(fileRun);
            }
            if (!string.IsNullOrEmpty(fullPath)) text.ToolTip = fullPath;
            return text;
        }

        Border BuildInfoCard(InstallTarget target, GameResolution res)
        {
            var card = Card();
            card.Margin = new Thickness(0, 0, 0, 14);
            var stack = new StackPanel();

            FrameworkElement headerTag = null;
            if (res != null && res.Game != null)
            {
                bool running = false;
                if (res.Eligible && !string.IsNullOrEmpty(_selectedGameKey)) _gameRunning.TryGetValue(_selectedGameKey, out running);
                headerTag = running ? TagWithDot(T("info.runningYes"), "ThemeWarning") : TagWithDot(T("info.runningNo"), "ThemeMuted");
            }
            else if (target != null)
            {
                bool valid = _redOtterValidation != null && _redOtterValidation.Valid;
                headerTag = valid ? TagWithDot(T("redotter.valid"), "ThemeSuccess") : TagWithDot(T("redotter.invalidDetailsShort"), "ThemeDanger");
            }
            stack.Children.Add(BuildCardHeader(T("details.infoHeading"), headerTag));

            var root = target != null && !string.IsNullOrEmpty(target.Root) ? target.Root : null;
            if (res != null && res.Game != null)
            {
                var game = res.Game;
                var gameRoot = !string.IsNullOrEmpty(res.GameRoot) ? res.GameRoot : (root ?? "");
                var pathBase = !string.IsNullOrEmpty(root) ? root : gameRoot;
                AddInfoRow(stack, T("info.gamePath"), string.IsNullOrEmpty(res.GameRoot) ? Lbl("-", "BodyText") : PathValueText(pathBase, res.GameRoot));
                AddInfoRow(stack, T("info.source"), Lbl(string.IsNullOrEmpty(game.Source) ? "-" : game.Source, "BodyText"));
                var libInstalled = game.LibraryInstalled.HasValue ? (game.LibraryInstalled.Value ? T("info.yes") : T("info.no")) : T("info.unknown");
                AddInfoRow(stack, T("info.libraryInstalled"), Lbl(libInstalled, "BodyText"));
                AddInfoRow(stack, T("info.installMode"), Lbl(string.IsNullOrEmpty(res.InstallMode) ? T("info.notInstalled") : res.InstallMode, "BodyText"));
                AddInfoRow(stack, T("info.proxy"), Lbl(res.ProxyName ?? T("status.proxyUnknown"), "BodyText"));
                AddInfoRow(stack, T("info.pluginDir"), PathValueText(pathBase, res.PluginDir));
                AddInfoRow(stack, T("info.customDir"), PathValueText(pathBase, res.CustomDir));
            }
            else if (target != null)
            {
                AddInfoRow(stack, T("info.redOtterDir"), LblColor(target.Root, "MonoText", "ThemeInk"));
                AddInfoRow(stack, T("info.pluginDir"), PathValueText(root, target.PluginDir));
                AddInfoRow(stack, T("info.customDir"), PathValueText(root, target.CustomDir));
            }
            card.Child = stack;
            return card;
        }

        Border BuildStatusCard(InstallTarget target, TargetScan scan)
        {
            var card = Card();
            card.Margin = new Thickness(0, 0, 0, 14);
            var stack = new StackPanel();
            stack.Children.Add(BuildCardHeader(T("details.statusHeading"), null));
            const double labelWidth = 236;
            var root = target != null ? target.Root : null;

            // MFG Unlocker
            var mfgValues = new List<TextBlock>();
            if (scan.MfgInstallations.Count == 0)
            {
                mfgValues.Add(Lbl(T("status.notInstalled"), "BodyText"));
            }
            else
            {
                if (scan.HasMultipleMfg) mfgValues.Add(LblColor(T("status.mfgConflict"), "BodyText", "ThemeWarning"));
                foreach (var mfg in scan.MfgInstallations)
                {
                    if (mfg.Versioned)
                    {
                        if (mfg.TagListed == false) mfgValues.Add(Lbl(T("status.mfgVersionUnlisted", mfg.Tag, mfg.FileName), "BodyText"));
                        else mfgValues.Add(VersionFileValue(mfg.Tag, mfg.FileName, mfg.FullPath));
                    }
                    else
                    {
                        mfgValues.Add(Lbl(string.IsNullOrEmpty(mfg.PeVersion)
                            ? T("status.manualVersionNoPe", mfg.FileName)
                            : T("status.manualVersion", mfg.FileName, mfg.PeVersion), "BodyText"));
                    }
                }
            }
            AddInfoRow(stack, T("component." + ComponentKeys.MfgUnlocker), labelWidth, mfgValues.ToArray());

            AddInfoRow(stack, T("component." + ComponentKeys.DlssgToXefg), labelWidth, ProviderLines(scan, ComponentKeys.DlssgToXefg));
            AddInfoRow(stack, T("component." + ComponentKeys.XefgAco), labelWidth, ProviderLines(scan, ComponentKeys.XefgAco));

            var manual = scan.ManualProviders();
            if (manual.Count > 0)
            {
                var lines = new List<TextBlock>();
                foreach (var p in manual) lines.Add(Lbl(T("status.manualProvider", p.FolderName), "BodyText"));
                AddInfoRow(stack, T("status.manualProvidersLabel"), labelWidth, lines.ToArray());
            }

            // OptiScaler binary
            var binaryLines = new List<TextBlock>();
            var bin = scan.Binary ?? new BinaryInfo();
            var binRel = !string.IsNullOrEmpty(bin.Path) ? Dialogs.PathUnderRoot(root, bin.Path) : "";
            if (bin.Kind == "missing")
            {
                binaryLines.Add(Lbl(T("status.binary.missing"), "BodyText"));
            }
            else if (bin.Kind == "official")
            {
                binaryLines.Add(VersionFileValue(T("status.binary.official"), binRel, bin.Path));
            }
            else if (bin.Kind == "companion")
            {
                binaryLines.Add(VersionFileValue(T("status.binary.companion", bin.CompanionTag ?? "?"), binRel, bin.Path));
            }
            else
            {
                var unknown = string.IsNullOrEmpty(bin.PeVersion) ? T("status.binary.unknown") : T("status.binary.unknownPe", bin.PeVersion);
                binaryLines.Add(VersionFileValue(unknown, binRel, bin.Path));
            }
            AddInfoRow(stack, T("component." + ComponentKeys.OptiCompanion), labelWidth, binaryLines.ToArray());

            card.Child = stack;
            return card;
        }

        TextBlock[] ProviderLines(TargetScan scan, string componentKey)
        {
            var providers = scan.ProvidersOf(componentKey);
            if (providers.Count == 0) return new[] { Lbl(T("status.notInstalled"), "BodyText") };
            var lines = new List<TextBlock>();
            foreach (var p in providers)
            {
                if (!p.HasDll)
                {
                    lines.Add(LblColor(T("status.providerIncomplete", p.FolderName), "BodyText", "ThemeWarning"));
                }
                else if (string.IsNullOrEmpty(p.Tag))
                {
                    lines.Add(Lbl(T("status.manualProvider", p.FolderName), "BodyText"));
                }
                else
                {
                    lines.Add(VersionFileValue(p.Tag, p.FolderName, p.FullPath));
                }
            }
            return lines.ToArray();
        }

        // ------------------------------------------------------------------ install card

        Border BuildInstallCard(InstallTarget target, TargetScan scan)
        {
            var card = Card();
            card.Margin = new Thickness(0, 0, 0, 14);
            var stack = new StackPanel();
            var headerRow = new DockPanel();
            _releasesRefreshButton = new Button
            {
                Width = 28,
                Height = 24,
                ToolTip = T("btn.refreshReleases"),
                VerticalAlignment = VerticalAlignment.Center
            };
            var iconButtonStyle = Application.Current.TryFindResource("IconButton") as Style;
            if (iconButtonStyle != null) _releasesRefreshButton.Style = iconButtonStyle;
            UiAttach.SetIcon(_releasesRefreshButton, UiAttach.RefreshGlyph);
            _releasesRefreshButton.Click += OnReleasesRefreshClick;
            DockPanel.SetDock(_releasesRefreshButton, Dock.Right);
            headerRow.Children.Add(_releasesRefreshButton);
            _upgradeAllButton = new Button
            {
                Content = T("upgrade.buttonCount", "0"),
                ToolTip = T("upgrade.tooltip"),
                Margin = new Thickness(0, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            var upgradeStyle = Application.Current.TryFindResource("AccentSoftButton") as Style;
            if (upgradeStyle != null) _upgradeAllButton.Style = upgradeStyle;
            _upgradeAllButton.Click += OnUpgradeAllClick;
            DockPanel.SetDock(_upgradeAllButton, Dock.Right);
            headerRow.Children.Add(_upgradeAllButton);
            var headingBlock = Lbl(T("install.heading"), "RowTitleText");
            headingBlock.VerticalAlignment = VerticalAlignment.Center;
            headerRow.Children.Add(headingBlock);
            stack.Children.Add(headerRow);
            _installSubheading = Lbl(T("install.subheading"), "CaptionText", new Thickness(0, 3, 0, 10));
            stack.Children.Add(_installSubheading);
            ApplyReleasesLoadingVisual();

            if (_releaseErrors.Count > 0)
            {
                bool usingCache = false;
                foreach (var key in _releaseErrors.Keys)
                {
                    List<ReleaseInfo> cached;
                    if (_releases.TryGetValue(key, out cached) && cached != null && cached.Count > 0) usingCache = true;
                }
                var errBox = Banner(usingCache ? "WarningBoxStyle" : "ErrorBoxStyle");
                errBox.Margin = new Thickness(0, 0, 0, 10);
                var errStack = new StackPanel();
                errStack.Children.Add(LblColor(T("install.releaseErrorHeading"), "RowTitleText", usingCache ? "ThemeWarning" : "ThemeDanger"));
                // Group identical errors (for example API rate limiting hits all repositories) into one line.
                var errorOrder = new List<string>();
                var errorsByText = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                foreach (var pair in _releaseErrors)
                {
                    var errorText = DescribeException(pair.Value);
                    List<string> components;
                    if (!errorsByText.TryGetValue(errorText, out components))
                    {
                        components = new List<string>();
                        errorsByText[errorText] = components;
                        errorOrder.Add(errorText);
                    }
                    components.Add(T("component." + pair.Key));
                }
                foreach (var errorText in errorOrder)
                {
                    errStack.Children.Add(Lbl(T("install.releaseError", string.Join(" / ", errorsByText[errorText].ToArray()), errorText), "CaptionText", new Thickness(0, 4, 0, 0)));
                }
                errStack.Children.Add(Lbl(T("install.releaseErrorHint"), "CaptionText", new Thickness(0, 4, 0, 0)));
                errBox.Child = errStack;
                stack.Children.Add(errBox);
            }

            // Third-party plugins; the optional companion OptiScaler is nested under MFG Unlocker
            stack.Children.Add(BuildPluginRow(target, scan, ComponentCatalog.MfgUnlocker));
            stack.Children.Add(BuildCompanionRow(target, scan));
            stack.Children.Add(Divider());
            stack.Children.Add(BuildPluginRow(target, scan, ComponentCatalog.DlssgToXefg));
            stack.Children.Add(Divider());
            stack.Children.Add(BuildPluginRow(target, scan, ComponentCatalog.XefgAco));
            stack.Children.Add(Divider());

            // Actions & progress
            _progressPanel = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 10) };
            _progressBar = new ProgressBar { Height = 4 };
            _progressText = Lbl("", "CaptionText", new Thickness(0, 6, 0, 0));
            _progressPanel.Children.Add(_progressBar);
            _progressPanel.Children.Add(_progressText);
            stack.Children.Add(_progressPanel);

            var buttonRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            _installButton = new Button { Content = T("install.button"), IsEnabled = false, MinWidth = 150 };
            var primaryStyle = Application.Current.TryFindResource("PrimaryButton") as Style;
            if (primaryStyle != null) _installButton.Style = primaryStyle;
            UiAttach.SetIcon(_installButton, UiAttach.DownloadGlyph);
            _installButton.Click += OnInstallClick;
            buttonRow.Children.Add(_installButton);
            _restoreButton = new Button { Content = T("restore.button"), IsEnabled = !_busy, Height = 36, MinWidth = 150, Margin = new Thickness(8, 0, 0, 0) };
            var restoreStyle = Application.Current.TryFindResource("GhostButton") as Style;
            if (restoreStyle != null) _restoreButton.Style = restoreStyle;
            UiAttach.SetIcon(_restoreButton, UiAttach.RestoreGlyphSmall);
            _restoreButton.Click += OnRestoreClick;
            buttonRow.Children.Add(_restoreButton);
            _cancelInstallButton = new Button { Content = T("install.cancelButton"), Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
            var ghostStyle = Application.Current.TryFindResource("GhostButton") as Style;
            if (ghostStyle != null) _cancelInstallButton.Style = ghostStyle;
            _cancelInstallButton.Height = 36;
            _cancelInstallButton.Click += delegate
            {
                if (_opCts != null)
                {
                    try { _opCts.Cancel(); } catch { }
                }
            };
            buttonRow.Children.Add(_cancelInstallButton);
            stack.Children.Add(buttonRow);

            // Apply initial visual state and wire events (after initial values are set)
            var targetKey = target.Key;
            _companionCombo.SelectionChanged += delegate
            {
                var rel = SelectedReleaseInfo(_companionCombo);
                if (rel != null) _selectedTags[targetKey + "|" + ComponentKeys.OptiCompanion] = rel.Tag;
                UpdateCompanionRowState(target, scan);
                UpdateInstallState();
            };

            ApplyCompanionVisibility();
            UpdateRowsForTarget(target, scan);
            if (_busy) SetBusyVisual(true);
            card.Child = stack;
            return card;
        }

        string mfgHint(TargetScan scan)
        {
            if (scan.MfgInstallations.Count == 0) return T("status.notInstalled");
            var first = scan.MfgInstallations[0];
            if (scan.HasMultipleMfg) return T("status.mfgConflictShort");
            return first.Versioned ? first.Tag : T("status.manualShort");
        }

        string providerHint(TargetScan scan, string key)
        {
            var list = scan.ProvidersOf(key);
            if (list.Count == 0) return T("status.notInstalled");
            var parts = new List<string>();
            foreach (var p in list) parts.Add(string.IsNullOrEmpty(p.Tag) ? T("status.manualShort") : p.Tag);
            return string.Join(", ", parts.ToArray());
        }

        ReleaseInfo LatestReleaseFor(string componentKey)
        {
            List<ReleaseInfo> list;
            if (!_releases.TryGetValue(componentKey, out list)) return null;
            var filtered = ComponentCatalog.FilterReleases(componentKey, list);
            return filtered.Count > 0 ? filtered[0] : null;
        }

        List<string> InstalledTagsFor(TargetScan scan, string componentKey)
        {
            return BatchUpdatePlanner.InstalledTags(scan, componentKey);
        }

        bool IsInstalledRecognized(TargetScan scan, string componentKey)
        {
            if (scan == null) return false;
            if (componentKey == ComponentKeys.MfgUnlocker)
            {
                foreach (var mfg in scan.MfgInstallations)
                {
                    if (mfg.Versioned && !string.IsNullOrEmpty(mfg.Tag)) return true;
                }
                return false;
            }
            if (componentKey == ComponentKeys.OptiCompanion)
            {
                return scan.Binary != null && scan.Binary.Kind == "companion" && !string.IsNullOrEmpty(scan.Binary.CompanionTag);
            }
            foreach (var p in scan.ProvidersOf(componentKey))
            {
                if (p.KnownPattern && p.HasDll && !string.IsNullOrEmpty(p.Tag)) return true;
            }
            return false;
        }

        bool ShouldShowUpdate(string componentKey, out string latestTag)
        {
            latestTag = null;
            ReleaseInfo latest;
            if (!BatchUpdatePlanner.HasUpdate(_currentScan, componentKey, _releases, out latest)) return false;
            latestTag = latest.Tag;
            return true;
        }

        void RenderStatusLine(TextBlock status, string baseText, string componentKey)
        {
            if (status == null) return;
            status.Inlines.Clear();
            var baseRun = new Run(baseText);
            baseRun.SetResourceReference(TextElement.ForegroundProperty, "ThemeMuted");
            status.Inlines.Add(baseRun);
            string latestTag;
            if (!ShouldShowUpdate(componentKey, out latestTag)) return;
            var dot = new Run("  ·  ");
            dot.SetResourceReference(TextElement.ForegroundProperty, "ThemeFaint");
            status.Inlines.Add(dot);
            var updateRun = new Run(T("update.availableHint", latestTag));
            updateRun.SetResourceReference(TextElement.ForegroundProperty, "ThemeAccentText");
            status.Inlines.Add(updateRun);
        }

        static Border Divider()
        {
            var line = new Border { Height = 1 };
            line.SetResourceReference(Border.BackgroundProperty, "ThemeHairline");
            return line;
        }

        static TextBlock CreateStatusLine()
        {
            var status = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
            status.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
            return status;
        }

        static TextBlock CreateWarnLine()
        {
            var warn = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0), Visibility = Visibility.Collapsed };
            warn.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
            return warn;
        }

        // Three-column row grid: switch | text column | version dropdown, each vertically centered on the whole row.
        static Grid CreateRowGrid()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            return grid;
        }

        static void AddRowCells(Grid grid, UIElement check, UIElement info, UIElement combo)
        {
            Grid.SetColumn(check, 0);
            grid.Children.Add(check);
            Grid.SetColumn(info, 1);
            grid.Children.Add(info);
            Grid.SetColumn(combo, 2);
            grid.Children.Add(combo);
        }

        StackPanel BuildPluginRow(InstallTarget target, TargetScan scan, ComponentDefinition def)
        {
            var row = new StackPanel { Margin = new Thickness(0, 12, 0, 12) };
            var line = CreateRowGrid();

            var combo = new ComboBox { Width = 240, Height = 32, VerticalAlignment = VerticalAlignment.Center };
            ComboWheel.Disable(combo);
            FillReleaseCombo(combo, def.Key, target.Key, null);

            var check = new CheckBox
            {
                Style = Application.Current.TryFindResource("ToggleSwitch") as Style,
                VerticalAlignment = VerticalAlignment.Center
            };
            check.IsChecked = IsInstalledRecognized(scan, def.Key);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            var nameRow = new StackPanel { Orientation = Orientation.Horizontal };
            var nameUrl = ExternalLinks.ComponentUrl(def);
            var nameLink = LinkButton(T("component." + def.Key), 13, delegate { ExternalLinks.OpenUrl(nameUrl); }, new Thickness(4, 1, 4, 1), new Thickness(-4, 0, 0, 0));
            nameLink.VerticalAlignment = VerticalAlignment.Center;
            nameLink.ToolTip = nameUrl;
            nameRow.Children.Add(nameLink);
            info.Children.Add(nameRow);

            var status = CreateStatusLine();
            info.Children.Add(status);
            var warn = CreateWarnLine();
            info.Children.Add(warn);
            AddRowCells(line, check, info, combo);
            row.Children.Add(line);

            var key = target.Key + "|" + def.Key;
            switch (def.Key)
            {
                case ComponentKeys.MfgUnlocker:
                    _mfgCheck = check; _mfgCombo = combo; _mfgStatus = status; _mfgWarn = warn; break;
                case ComponentKeys.DlssgToXefg:
                    _fmCheck = check; _fmCombo = combo; _fmStatus = status; _fmWarn = warn; break;
                case ComponentKeys.XefgAco:
                    _xefgCheck = check; _xefgCombo = combo; _xefgStatus = status; _xefgWarn = warn; break;
            }

            if (def.Key == ComponentKeys.MfgUnlocker)
            {
                check.Checked += delegate { OnMfgCheckChanged(); };
                check.Unchecked += delegate { OnMfgCheckChanged(); };
            }
            else
            {
                check.Checked += delegate { UpdateInstallState(); };
                check.Unchecked += delegate { UpdateInstallState(); };
            }
            combo.SelectionChanged += delegate
            {
                var rel = SelectedReleaseInfo(combo);
                if (rel != null) _selectedTags[key] = rel.Tag;
                UpdatePluginRowState(status, warn, def.Key, combo);
                if (def.Key == ComponentKeys.MfgUnlocker) UpdateCompanionRowState(target, scan);
                UpdateInstallState();
            };
            return row;
        }

        string PluginInstalledHint(string componentKey)
        {
            if (componentKey == ComponentKeys.MfgUnlocker) return mfgHint(_currentScan);
            if (componentKey == ComponentKeys.DlssgToXefg) return providerHint(_currentScan, componentKey);
            if (componentKey == ComponentKeys.XefgAco) return providerHint(_currentScan, componentKey);
            return T("status.notInstalled");
        }

        void ShowWarn(TextBlock warn, string text, bool warning)
        {
            if (warn == null) return;
            if (string.IsNullOrEmpty(text))
            {
                warn.Visibility = Visibility.Collapsed;
                return;
            }
            warn.SetResourceReference(TextBlock.ForegroundProperty, warning ? "ThemeWarning" : "ThemeMuted");
            warn.Text = text;
            warn.Visibility = Visibility.Visible;
        }

        void UpdatePluginRowState(TextBlock status, TextBlock warn, string componentKey, ComboBox combo)
        {
            var hint = PluginInstalledHint(componentKey);
            var statusText = string.Equals(hint, T("status.notInstalled"), StringComparison.Ordinal)
                ? hint
                : T("install.installedHint", hint);
            RenderStatusLine(status, statusText, componentKey);
            var rel = SelectedReleaseInfo(combo);
            if (rel == null)
            {
                ShowWarn(warn, T("install.noReleases", T("component." + componentKey)), false);
                return;
            }
            var sel = ComponentCatalog.SelectAsset(componentKey, rel);
            if (!sel.Ok)
            {
                ShowWarn(warn, InstallRequestError(sel), true);
                return;
            }
            ShowWarn(warn, null, false);
        }

        string CompanionStatusText(TargetScan scan)
        {
            var bin = scan != null ? scan.Binary : null;
            if (bin == null || bin.Kind == "missing") return T("install.companion.statusMissing");
            if (bin.Kind == "official") return T("install.companion.statusOfficial");
            if (bin.Kind == "companion") return T("install.installedHint", string.IsNullOrEmpty(bin.CompanionTag) ? "?" : bin.CompanionTag);
            return T("install.companion.statusUnknown");
        }

        static bool IsDeprecatedCompanionTag(string tag)
        {
            return string.Equals(tag, "mfgunlocker-v1.7.0", StringComparison.OrdinalIgnoreCase)
                || string.Equals(tag, "mfgunlocker-v1.7.1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(tag, "mfgunlocker-v1.7.2", StringComparison.OrdinalIgnoreCase);
        }

        void UpdateCompanionRowState(InstallTarget target, TargetScan scan)
        {
            if (_companionStatus == null) return;
            RenderStatusLine(_companionStatus, CompanionStatusText(scan), ComponentKeys.OptiCompanion);
            if (string.IsNullOrEmpty(target.OptiBinaryPath))
            {
                ShowWarn(_companionWarn, T("error.companion.proxyUnknown"), true);
                return;
            }
            if (!File.Exists(target.OptiBinaryPath))
            {
                ShowWarn(_companionWarn, T("error.companion.binaryMissing") + "  " + target.OptiBinaryPath, true);
                return;
            }
            var rel = SelectedReleaseInfo(_companionCombo);
            if (rel == null)
            {
                ShowWarn(_companionWarn, T("install.noReleases", T("component." + ComponentKeys.OptiCompanion)), false);
                return;
            }
            var sel = ComponentCatalog.SelectAsset(ComponentKeys.OptiCompanion, rel);
            if (!sel.Ok)
            {
                ShowWarn(_companionWarn, InstallRequestError(sel), true);
                return;
            }
            var parts = new List<string>();
            var mfgRel = SelectedReleaseInfo(_mfgCombo);
            if (mfgRel != null && !string.IsNullOrEmpty(mfgRel.Tag))
            {
                var expected = "mfgunlocker-" + mfgRel.Tag;
                if (!string.Equals(rel.Tag, expected, StringComparison.OrdinalIgnoreCase))
                    parts.Add(T("install.companion.versionMismatch", expected, rel.Tag));
            }
            if (IsDeprecatedCompanionTag(rel.Tag)) parts.Add(T("install.companion.deprecatedHint"));
            ShowWarn(_companionWarn, string.Join("\n", parts.ToArray()), true);
        }

        void UpdateRowsForTarget(InstallTarget target, TargetScan scan)
        {
            if (_mfgStatus != null) UpdatePluginRowState(_mfgStatus, _mfgWarn, ComponentKeys.MfgUnlocker, _mfgCombo);
            if (_fmStatus != null) UpdatePluginRowState(_fmStatus, _fmWarn, ComponentKeys.DlssgToXefg, _fmCombo);
            if (_xefgStatus != null) UpdatePluginRowState(_xefgStatus, _xefgWarn, ComponentKeys.XefgAco, _xefgCombo);
            UpdateCompanionRowState(target, scan);
            UpdateInstallState();
        }

        Border BuildCompanionRow(InstallTarget target, TargetScan scan)
        {
            var group = new Border { Margin = new Thickness(20, 0, 0, 12), Padding = new Thickness(14, 0, 0, 0), BorderThickness = new Thickness(2, 0, 0, 0) };
            group.SetResourceReference(Border.BorderBrushProperty, "ThemeAccentBorder");
            _companionGroup = group;

            var stack = new StackPanel();

            var line = CreateRowGrid();
            _companionCombo = new ComboBox { Width = 240, Height = 32, VerticalAlignment = VerticalAlignment.Center };
            ComboWheel.Disable(_companionCombo);
            FillReleaseCombo(_companionCombo, ComponentKeys.OptiCompanion, target.Key, null);

            _companionCheck = new CheckBox
            {
                Style = Application.Current.TryFindResource("ToggleSwitch") as Style,
                VerticalAlignment = VerticalAlignment.Center
            };
            _companionCheck.IsChecked = IsInstalledRecognized(scan, ComponentKeys.OptiCompanion);
            _companionWanted = _companionCheck.IsChecked == true;

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            var nameRow = new StackPanel { Orientation = Orientation.Horizontal };
            var companionUrl = ExternalLinks.ComponentUrl(ComponentCatalog.OptiCompanion);
            var nameLink = LinkButton(T("component." + ComponentKeys.OptiCompanion), 13, delegate { ExternalLinks.OpenUrl(companionUrl); }, new Thickness(4, 1, 4, 1), new Thickness(-4, 0, 0, 0));
            nameLink.VerticalAlignment = VerticalAlignment.Center;
            nameLink.ToolTip = companionUrl;
            nameRow.Children.Add(nameLink);
            var badge = new Border { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 1, 6, 1), CornerRadius = new CornerRadius(4) };
            badge.SetResourceReference(Border.StyleProperty, "BadgeBorder");
            badge.Child = Lbl(T("install.companion.optionalTag"), "FaintText");
            nameRow.Children.Add(badge);
            info.Children.Add(nameRow);

            var hint = Lbl("", "FaintText", new Thickness(0, 3, 0, 0));
            hint.Inlines.Add(new Run(T("install.companion.hint")));
            var learnMore = new Hyperlink(new Run(T("install.companion.learnMore")));
            var linkStyle = Application.Current.TryFindResource("StandaloneLink") as Style;
            if (linkStyle != null) learnMore.Style = linkStyle;
            learnMore.Click += OnCompanionLearnMoreClick;
            hint.Inlines.Add(learnMore);
            info.Children.Add(hint);

            _companionStatus = CreateStatusLine();
            info.Children.Add(_companionStatus);
            _companionWarn = CreateWarnLine();
            info.Children.Add(_companionWarn);
            AddRowCells(line, _companionCheck, info, _companionCombo);
            stack.Children.Add(line);

            _companionCheck.Checked += delegate { OnCompanionCheckChanged(); };
            _companionCheck.Unchecked += delegate { OnCompanionCheckChanged(); };

            group.Child = stack;
            return group;
        }

        void ApplyCompanionVisibility()
        {
            bool mfgOn = _mfgCheck != null && _mfgCheck.IsChecked == true;
            if (_companionGroup != null) _companionGroup.Visibility = mfgOn ? Visibility.Visible : Visibility.Collapsed;
            if (_companionCheck != null)
            {
                bool want = mfgOn && _companionWanted;
                if (_companionCheck.IsChecked != want)
                {
                    _suppressCompanionToggle = true;
                    _companionCheck.IsChecked = want;
                    _suppressCompanionToggle = false;
                }
            }
        }

        void OnMfgCheckChanged()
        {
            bool mfgOn = _mfgCheck != null && _mfgCheck.IsChecked == true;
            if (!mfgOn && _companionCheck != null) _companionWanted = _companionCheck.IsChecked == true;
            ApplyCompanionVisibility();
            UpdateInstallState();
        }

        void OnCompanionCheckChanged()
        {
            if (!_suppressCompanionToggle && _companionCheck != null) _companionWanted = _companionCheck.IsChecked == true;
            UpdateInstallState();
        }

        void OnCompanionLearnMoreClick(object sender, RoutedEventArgs e)
        {
            string[] headings =
            {
                T("install.companion.detail.diffHeading"),
                T("install.companion.detail.installHeading")
            };
            string[] bodies =
            {
                T("install.companion.detail.diffBody"),
                T("install.companion.detail.installBody")
            };
            var companionUrl = ExternalLinks.ComponentUrl(ComponentCatalog.OptiCompanion);
            Dialogs.ShowSections(this, T("component." + ComponentKeys.OptiCompanion), T("install.companion.detail.intro"), headings, bodies,
                T("install.companion.detail.moreInfo"), companionUrl, companionUrl);
        }

        void UpdateInstallState()
        {
            if (_installButton == null) return;
            if (_busy)
            {
                _installButton.IsEnabled = false;
                if (_upgradeAllButton != null) _upgradeAllButton.IsEnabled = false;
                return;
            }
            bool ok = _currentTarget != null;
            if (ok) ok = ComponentUsable(_mfgCheck, _mfgCombo, ComponentKeys.MfgUnlocker);
            if (ok) ok = ComponentUsable(_fmCheck, _fmCombo, ComponentKeys.DlssgToXefg);
            if (ok) ok = ComponentUsable(_xefgCheck, _xefgCombo, ComponentKeys.XefgAco);
            if (ok) ok = ComponentUsable(_companionCheck, _companionCombo, ComponentKeys.OptiCompanion);
            if (ok)
            {
                int enabledCount = 0;
                if (_mfgCheck != null && _mfgCheck.IsChecked == true) enabledCount++;
                if (_fmCheck != null && _fmCheck.IsChecked == true) enabledCount++;
                if (_xefgCheck != null && _xefgCheck.IsChecked == true) enabledCount++;
                if (_companionCheck != null && _companionCheck.IsChecked == true) enabledCount++;
                if (enabledCount == 0) ok = false;
            }
            _installButton.IsEnabled = ok;
            bool hasVersionChange = false;
            if (ok)
            {
                hasVersionChange = SelectedDiffersFromInstalled(_mfgCheck, _mfgCombo, ComponentKeys.MfgUnlocker)
                    || SelectedDiffersFromInstalled(_fmCheck, _fmCombo, ComponentKeys.DlssgToXefg)
                    || SelectedDiffersFromInstalled(_xefgCheck, _xefgCombo, ComponentKeys.XefgAco)
                    || SelectedDiffersFromInstalled(_companionCheck, _companionCombo, ComponentKeys.OptiCompanion);
            }
            _installButton.Content = T(hasVersionChange ? "install.updateButton" : "install.button");
            int updateCount = CountAvailableUpdates();
            if (_upgradeAllButton != null)
            {
                bool showUpgrade = updateCount > 0;
                _upgradeAllButton.Visibility = showUpgrade ? Visibility.Visible : Visibility.Collapsed;
                _upgradeAllButton.IsEnabled = showUpgrade;
                if (showUpgrade) _upgradeAllButton.Content = T("upgrade.buttonCount", updateCount.ToString());
            }
            if (_restoreButton != null) _restoreButton.IsEnabled = !_busy;
        }

        int CountAvailableUpdates()
        {
            int count = 0;
            string tag;
            if (ShouldShowUpdate(ComponentKeys.MfgUnlocker, out tag)) count++;
            if (ShouldShowUpdate(ComponentKeys.DlssgToXefg, out tag)) count++;
            if (ShouldShowUpdate(ComponentKeys.XefgAco, out tag)) count++;
            // The companion row is hidden while MFG Unlocker is switched off, so it must not be counted then.
            if (_mfgCheck != null && _mfgCheck.IsChecked == true && ShouldShowUpdate(ComponentKeys.OptiCompanion, out tag)) count++;
            return count;
        }

        bool SelectedDiffersFromInstalled(CheckBox check, ComboBox combo, string componentKey)
        {
            if (check == null || check.IsChecked != true) return false;
            var rel = SelectedReleaseInfo(combo);
            if (rel == null || string.IsNullOrEmpty(rel.Tag)) return false;
            var tags = InstalledTagsFor(_currentScan, componentKey);
            if (tags.Count == 0) return false;
            foreach (var tag in tags)
            {
                if (!string.Equals(tag, rel.Tag, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        bool ComponentUsable(CheckBox check, ComboBox combo, string componentKey)
        {
            if (check == null || check.IsChecked != true) return true;
            var rel = SelectedReleaseInfo(combo);
            if (rel == null) return false;
            var sel = ComponentCatalog.SelectAsset(componentKey, rel);
            return sel.Ok;
        }

        // ------------------------------------------------------------------ error text

        string ProxyModeLabel(string mode)
        {
            if (mode == "system") return T("settings.proxy.system");
            if (mode == "manual") return T("settings.proxy.manual");
            return T("settings.proxy.direct");
        }

        string DescribeException(Exception ex)
        {
            if (ex == null) return "";
            var gh = ex as GitHubException;
            if (gh != null)
            {
                return T(gh.Key) + " " + T("error.detail", gh.Message, ProxyModeLabel(gh.ProxyMode));
            }
            if (ex is OperationCanceledException) return T("error.cancelled");
            var key = ErrorKeys.For(ex);
            var text = T(key);
            if (!string.IsNullOrEmpty(ex.Message)) text += " " + T("error.detailPlain", ex.Message);
            return text;
        }

        // ------------------------------------------------------------------ install flow

        void OnUpgradeAllClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            if (_mfgCombo != null && _mfgCombo.Items.Count > 0) _mfgCombo.SelectedIndex = 0;
            if (_fmCombo != null && _fmCombo.Items.Count > 0) _fmCombo.SelectedIndex = 0;
            if (_xefgCombo != null && _xefgCombo.Items.Count > 0) _xefgCombo.SelectedIndex = 0;
            if (_companionCombo != null && _companionCombo.Items.Count > 0) _companionCombo.SelectedIndex = 0;
            OnInstallClick(_upgradeAllButton, null);
        }

        async void OnInstallClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            var targetBefore = _currentTarget;
            if (targetBefore == null) return;
            var errors = new List<string>();
            var requests = new List<InstallRequest>();
            AddPluginRequest(requests, errors, _mfgCheck, _mfgCombo, ComponentKeys.MfgUnlocker);
            AddPluginRequest(requests, errors, _fmCheck, _fmCombo, ComponentKeys.DlssgToXefg);
            AddPluginRequest(requests, errors, _xefgCheck, _xefgCombo, ComponentKeys.XefgAco);
            AddPluginRequest(requests, errors, _companionCheck, _companionCombo, ComponentKeys.OptiCompanion);
            if (errors.Count > 0)
            {
                Dialogs.ShowMessage(this, T("install.title"), string.Join("\n", errors.ToArray()), true);
                return;
            }
            if (requests.Count == 0)
            {
                Dialogs.ShowMessage(this, T("install.title"), T("install.noSelection"), false);
                return;
            }

            try
            {
                while (true)
                {
                    await RefreshLocalSilentAsync();
                    var target = _currentTarget;
                    var scan = _currentScan;
                    if (target == null)
                    {
                        Dialogs.ShowMessage(this, T("install.title"), T("error.target.missing"), true);
                        return;
                    }
                    var installer = new Installer(_svc.Http, _svc.Paths, _svc.State, _svc.Log);
                    var plan = installer.BuildPlan(target, requests, scan);
                    if (plan.BlockKey == "error.gameRunning")
                    {
                        if (Dialogs.ShowGameRunningPrompt(this, plan.BlockDetail, _t)) continue;
                        return;
                    }
                    if (plan.BlockKey == "error.permission.denied")
                    {
                        HandlePermissionPrompt(plan.BlockDetail);
                        return;
                    }
                    if (plan.BlockKey == "error.install.nothingToDo")
                    {
                        Dialogs.ShowMessage(this, T("install.title"), T("install.nothingToDo"), false);
                        return;
                    }
                    if (plan.BlockKey != null)
                    {
                        var msg = T(plan.BlockKey);
                        if (!string.IsNullOrEmpty(plan.BlockDetail)) msg += "  " + plan.BlockDetail;
                        Dialogs.ShowMessage(this, T("install.failedTitle"), msg, true);
                        return;
                    }
                    ConflictDialogResult conflictResult = null;
                    if (plan.HasConflicts)
                    {
                        conflictResult = Dialogs.ShowConflictDialog(this, plan, _t);
                        if (conflictResult == null) return; // cancelled: nothing written
                    }
                    await RunInstallAsync(plan, conflictResult != null ? conflictResult.ApprovedPaths : null, conflictResult != null && conflictResult.UpdateIniPlugins);
                    return;
                }
            }
            catch (Exception ex)
            {
                _svc.Log.Error("Install flow failed", ex);
                Dialogs.ShowMessage(this, T("install.failedTitle"), DescribeException(ex), true);
            }
        }

        void AddPluginRequest(List<InstallRequest> requests, List<string> errors, CheckBox check, ComboBox combo, string componentKey)
        {
            if (check == null || check.IsChecked != true) return;
            var rel = SelectedReleaseInfo(combo);
            if (rel == null)
            {
                errors.Add(T("install.noReleases", T("component." + componentKey)));
                return;
            }
            var sel = ComponentCatalog.SelectAsset(componentKey, rel);
            if (!sel.Ok)
            {
                errors.Add(T("component." + componentKey) + ": " + InstallRequestError(sel));
                return;
            }
            requests.Add(new InstallRequest
            {
                ComponentKey = componentKey,
                Release = rel,
                Asset = sel.Asset,
                Tag = sel.Tag,
                TargetFileName = sel.FileName
            });
        }

        async Task RunInstallAsync(InstallPlan plan, HashSet<string> approved, bool updateIniPlugins)
        {
            _busy = true;
            _opCts = new CancellationTokenSource();
            var cts = _opCts;
            SetBusyVisual(true);
            Status(T("status.installing"));
            var progress = new Progress<InstallProgress>(OnInstallProgress);
            try
            {
                var installer = new Installer(_svc.Http, _svc.Paths, _svc.State, _svc.Log);
                var outcome = await Task.Run(async delegate
                {
                    return await installer.ExecuteAsync(plan, approved, progress, cts.Token, updateIniPlugins);
                });
                _busy = false;
                ShowInstallResults(outcome, plan.Target != null ? plan.Target.Root : null);
                Status(outcome.AllSuccess ? T("status.installDone") : T("status.installPartial"));
            }
            catch (OperationCanceledException)
            {
                _busy = false;
                Status(T("status.cancelled"));
                Dialogs.ShowMessage(this, T("install.title"), T("install.cancelled"), false);
            }
            catch (Exception ex)
            {
                _busy = false;
                _svc.Log.Error("Install execution failed", ex);
                Dialogs.ShowMessage(this, T("install.failedTitle"), DescribeException(ex), true);
            }
            finally
            {
                _busy = false;
                try { if (_opCts == cts) _opCts = null; } catch { }
                try { cts.Dispose(); } catch { }
                if (!_closing)
                {
                    // Clear the busy state before re-rendering so the game list is re-enabled and the progress area is hidden.
                    SetBusyVisual(false);
                    _batchDirty = true;
                    await RefreshLocalAsync();
                }
            }
        }

        void ShowInstallResults(InstallOutcome outcome, string targetRoot)
        {
            var rows = new List<ResultRow>();
            int installed = 0, skipped = 0, failed = 0;
            foreach (var r in outcome.Results)
            {
                if (!r.Success) failed++;
                else if (r.Skipped) skipped++;
                else installed++;

                var isProvider = r.ComponentKey == ComponentKeys.DlssgToXefg || r.ComponentKey == ComponentKeys.XefgAco;
                var fullPath = r.TargetPath ?? "";
                var relPath = "";
                if (fullPath.Length > 0)
                {
                    relPath = Dialogs.PathUnderRoot(targetRoot, fullPath);
                    if (r.Success && !r.Skipped && isProvider
                        && relPath.Length > 0 && relPath[relPath.Length - 1] != '\\' && relPath[relPath.Length - 1] != '/')
                    {
                        relPath += "\\";
                    }
                }

                var row = new ResultRow
                {
                    Title = T("component." + r.ComponentKey),
                    Tag = r.Tag ?? "",
                    Success = r.Success,
                    Skipped = r.Skipped,
                    Foldable = true,
                    Status = !r.Success ? T("result.failed") : r.Skipped ? T("result.skippedTag") : T("result.installed"),
                    Path = relPath,
                    FullPath = fullPath,
                    PathLabel = r.Success && !r.Skipped ? T("result.written") : ""
                };
                if (!r.Success)
                {
                    var message = T(r.MessageKey);
                    row.Detail = string.IsNullOrEmpty(r.Detail) ? message : T("error.detailSimple", message, r.Detail);
                }
                else if (r.Skipped)
                {
                    row.Detail = T(r.MessageKey);
                    row.Path = "";
                }
                rows.Add(row);
            }

            string head, headFail = "";
            if (failed == 0)
            {
                if (installed == 0) head = T("results.summary.installSkipped", skipped);
                else if (skipped == 0) head = T("results.summary.installAll", installed);
                else head = T("results.summary.installDoneSkipped", installed, skipped);
            }
            else if (installed == 0 && skipped == 0)
            {
                head = "";
                headFail = T("results.summary.installFailedAll", failed);
            }
            else if (skipped == 0)
            {
                head = T("results.summary.installFailedPrefix", installed);
                headFail = T("results.summary.failCount", failed);
            }
            else
            {
                head = T("results.summary.installFailedPrefixSkipped", installed, skipped);
                headFail = T("results.summary.failCount", failed);
            }
            Dialogs.ShowResultsDialog(this, T("install.resultsTitle"), head, headFail, rows, _t);
        }

        void OnInstallProgress(InstallProgress p)
        {
            if (!_busy || _progressText == null || _progressBar == null) return;
            var name = T("component." + p.ComponentKey);
            if (p.Stage == "download")
            {
                string sizeText;
                if (p.TotalBytes.HasValue && p.TotalBytes.Value > 0)
                {
                    var pct = Math.Min(100.0, p.BytesReceived * 100.0 / p.TotalBytes.Value);
                    _progressBar.IsIndeterminate = false;
                    _progressBar.Value = pct;
                    sizeText = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.0} / {1:0.0} MB ({2:0}%)", p.BytesReceived / 1048576.0, p.TotalBytes.Value / 1048576.0, pct);
                }
                else
                {
                    _progressBar.IsIndeterminate = true;
                    sizeText = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.0} MB", p.BytesReceived / 1048576.0);
                }
                _progressText.Text = T("progress.download", name, string.IsNullOrEmpty(p.AssetName) ? "" : p.AssetName, sizeText);
            }
            else
            {
                _progressBar.IsIndeterminate = true;
                _progressText.Text = T(p.Stage == "extract" ? "progress.extract" : "progress.write", name);
            }
        }

        void SetBusyVisual(bool busy)
        {
            if (_installButton != null) _installButton.IsEnabled = false;
            if (_upgradeAllButton != null) _upgradeAllButton.IsEnabled = !busy;
            if (UpdateAllButton != null) UpdateAllButton.IsEnabled = !busy && _batchUpdates.Count > 0;
            if (_cancelInstallButton != null) _cancelInstallButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            if (_progressPanel != null) _progressPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            if (_progressBar != null) { _progressBar.IsIndeterminate = false; _progressBar.Value = 0; }
            if (_progressText != null && busy) _progressText.Text = T("progress.preparing");
            if (_restoreButton != null) _restoreButton.IsEnabled = !busy;
            // Keep the list interactive and dim it instead of disabling it: the default ListBox template turns into a bright system brush when disabled.
            GameList.Opacity = busy ? 0.6 : 1.0;
            if (!busy) UpdateInstallState();
        }

        void HandlePermissionPrompt(string directory)
        {
            if (!AdminHelper.IsAdministrator())
            {
                if (Dialogs.ShowUacPrompt(this, directory, _t))
                {
                    _svc.SaveSettings();
                    if (AdminHelper.TryRelaunchElevated(_svc.ExePath, null))
                    {
                        _closing = true;
                        Application.Current.Shutdown();
                        return;
                    }
                    Dialogs.ShowMessage(this, T("dialog.permission.title"), T("error.permission.uacCancelled"), true);
                }
            }
            else
            {
                Dialogs.ShowMessage(this, T("dialog.permission.title"), T("error.permission.denied") + "  " + directory, true);
            }
        }

        // ------------------------------------------------------------------ batch update

        void UpdateBatchUpdateButton()
        {
            if (UpdateAllButton == null) return;
            if (_batchRunning)
            {
                UpdateAllButton.Content = T("batch.cancelButton", _batchStep.ToString(), _batchStepTotal.ToString());
                UpdateAllButton.ToolTip = T("batch.cancelTooltip");
                UpdateAllButton.IsEnabled = true;
                UpdateAllButton.Visibility = Visibility.Visible;
                return;
            }
            if (_batchUpdates.Count == 0)
            {
                UpdateAllButton.Visibility = Visibility.Collapsed;
                return;
            }
            UpdateAllButton.Content = T("batch.button", _batchUpdates.Count.ToString());
            UpdateAllButton.ToolTip = T("batch.tooltip", _batchUpdates.Count.ToString());
            UpdateAllButton.IsEnabled = !_busy;
            UpdateAllButton.Visibility = Visibility.Visible;
        }

        async Task RefreshBatchUpdatesAsync()
        {
            if (_batchComputing)
            {
                _batchComputeAgain = true;
                return;
            }
            _batchComputing = true;
            try
            {
                do
                {
                    _batchComputeAgain = false;
                    var library = _library;
                    var redOtter = _redOtterValidation;
                    var state = _svc.State.Data;
                    var releases = new Dictionary<string, List<ReleaseInfo>>(_releases, StringComparer.OrdinalIgnoreCase);
                    var dataDir = _svc.Paths.DataDir;
                    var redOtterDir = (_svc.Settings.RedOtterDir ?? "").Trim();
                    List<BatchCandidate> list = null;
                    try
                    {
                        list = await Task.Run(delegate { return ComputeBatchCandidates(library, redOtter, state, releases, dataDir, redOtterDir); });
                    }
                    catch (Exception ex)
                    {
                        _svc.Log.Error("Batch update scan failed", ex);
                        return;
                    }
                    if (_closing) return;
                    _batchUpdates = list ?? new List<BatchCandidate>();
                    UpdateBatchUpdateButton();
                } while (_batchComputeAgain);
            }
            finally
            {
                _batchComputing = false;
            }
        }

        List<BatchCandidate> ComputeBatchCandidates(LibraryResult library, RedOtterValidation redOtter, StateData state, Dictionary<string, List<ReleaseInfo>> releases, string dataDir, string redOtterDir)
        {
            var list = new List<BatchCandidate>();
            if (redOtter != null && redOtter.Valid)
            {
                var redTarget = TargetResolver.ResolveRedOtter(redOtter.Dir);
                AddBatchCandidate(list, redTarget, null, state, releases, dataDir, redOtterDir);
            }
            if (library != null && library.Loaded)
            {
                foreach (var game in library.Games)
                {
                    var res = TargetResolver.ResolveGame(game);
                    if (res == null || !res.Eligible) continue;
                    AddBatchCandidate(list, res.ToTarget(), game.Name ?? "", state, releases, dataDir, redOtterDir);
                }
            }
            return list;
        }

        void AddBatchCandidate(List<BatchCandidate> list, InstallTarget target, string gameName, StateData state, Dictionary<string, List<ReleaseInfo>> releases, string dataDir, string redOtterDir)
        {
            if (target == null || string.IsNullOrEmpty(target.Root) || !Directory.Exists(target.Root)) return;
            TargetScan scan;
            try
            {
                scan = TargetInspector.Scan(target, state, releases, dataDir, redOtterDir);
            }
            catch (Exception ex)
            {
                _svc.Log.Warn("Batch scan failed for " + target.Root + ": " + ex.Message);
                return;
            }
            var requests = BatchUpdatePlanner.BuildRequests(scan, releases, null);
            if (requests.Count == 0) return;
            list.Add(new BatchCandidate { Target = target, Scan = scan, Requests = requests, GameName = gameName ?? "" });
        }

        string BatchDisplayName(BatchCandidate candidate)
        {
            if (candidate == null || candidate.Target == null) return "";
            if (string.Equals(candidate.Target.Kind, "redotter", StringComparison.OrdinalIgnoreCase))
                return T("redotter.brand") + " " + T("redotter.titleSuffix");
            return string.IsNullOrWhiteSpace(candidate.GameName) ? T("game.unnamed") : candidate.GameName;
        }

        async void OnUpdateAllClick(object sender, RoutedEventArgs e)
        {
            if (_closing) return;
            if (_batchRunning)
            {
                if (_opCts != null)
                {
                    try { _opCts.Cancel(); } catch { }
                }
                if (UpdateAllButton != null)
                {
                    UpdateAllButton.Content = T("batch.cancelling");
                    UpdateAllButton.IsEnabled = false;
                }
                return;
            }
            if (_busy) return;
            if (_batchUpdates.Count == 0)
            {
                UpdateBatchUpdateButton();
                return;
            }
            try
            {
                var installer = new Installer(_svc.Http, _svc.Paths, _svc.State, _svc.Log);
                var items = new List<BatchConfirmItem>();
                var skipped = new List<BatchConfirmItem>();
                foreach (var candidate in _batchUpdates)
                {
                    var title = BatchDisplayName(candidate);
                    InstallPlan plan;
                    try
                    {
                        plan = installer.BuildPlan(candidate.Target, candidate.Requests, candidate.Scan);
                    }
                    catch (Exception ex)
                    {
                        skipped.Add(new BatchConfirmItem { Title = title, Root = candidate.Target.Root, ReasonText = DescribeException(ex) });
                        continue;
                    }
                    if (plan.BlockKey == "error.install.nothingToDo") continue;
                    if (plan.BlockKey == "error.gameRunning")
                    {
                        skipped.Add(new BatchConfirmItem { Title = title, Root = candidate.Target.Root, ReasonText = T("batch.skip.running") });
                        continue;
                    }
                    if (plan.BlockKey == "error.permission.denied")
                    {
                        skipped.Add(new BatchConfirmItem { Title = title, Root = candidate.Target.Root, ReasonText = T("batch.skip.permission") });
                        continue;
                    }
                    if (plan.BlockKey != null)
                    {
                        var reason = T(plan.BlockKey);
                        if (!string.IsNullOrEmpty(plan.BlockDetail)) reason = T("error.detailSimple", reason, plan.BlockDetail);
                        skipped.Add(new BatchConfirmItem { Title = title, Root = candidate.Target.Root, ReasonText = reason });
                        continue;
                    }
                    if (!plan.HasWork) continue;
                    items.Add(new BatchConfirmItem { Title = title, Root = candidate.Target.Root, Plan = plan });
                }

                if (items.Count == 0)
                {
                    _batchDirty = true;
                    await RefreshLocalAsync();
                    if (skipped.Count > 0)
                    {
                        var lines = new List<string>();
                        foreach (var s in skipped) lines.Add(s.Title + "  ·  " + s.ReasonText);
                        Dialogs.ShowMessage(this, T("batch.result.title"), string.Join("\n", lines.ToArray()), false);
                    }
                    else
                    {
                        Dialogs.ShowMessage(this, T("batch.result.title"), T("batch.nothingToDo"), false);
                    }
                    return;
                }

                var choice = Dialogs.ShowBatchConfirmDialog(this, items, skipped, _t);
                if (choice == null || !choice.Confirmed) return;

                await RunBatchUpdateAsync(installer, items, skipped, choice.UpdateIniPlugins);
            }
            catch (Exception ex)
            {
                _svc.Log.Error("Batch update failed", ex);
                Dialogs.ShowMessage(this, T("batch.result.title"), DescribeException(ex), true);
            }
        }

        async Task RunBatchUpdateAsync(Installer installer, List<BatchConfirmItem> items, List<BatchConfirmItem> skipped, bool updateIniPlugins)
        {
            _busy = true;
            _opCts = new CancellationTokenSource();
            var cts = _opCts;
            _batchStep = 1;
            _batchStepTotal = items.Count;
            SetBatchBusyVisual(true);
            var rows = new List<ResultRow>();
            int doneTargets = 0;
            int failedTargets = 0;
            bool cancelled = false;
            try
            {
                for (int i = 0; i < items.Count; i++)
                {
                    cts.Token.ThrowIfCancellationRequested();
                    var item = items[i];
                    _batchStep = i + 1;
                    Status(T("batch.status.progress", i + 1, items.Count, item.Title));
                    UpdateBatchUpdateButton();
                    var approved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var conflict in item.Plan.AllConflicts())
                    {
                        if (!conflict.Optional) approved.Add(conflict.Path);
                    }
                    var useIni = updateIniPlugins && item.Plan.Target != null
                        && string.Equals(item.Plan.Target.Kind, "game", StringComparison.OrdinalIgnoreCase);
                    var outcome = await installer.ExecuteAsync(item.Plan, approved, null, cts.Token, useIni);
                    AppendBatchResultRows(rows, item, outcome);
                    if (outcome.AllSuccess) doneTargets++; else failedTargets++;
                }
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
            catch (Exception ex)
            {
                _svc.Log.Error("Batch update failed", ex);
                failedTargets++;
                rows.Add(new ResultRow
                {
                    Title = T("batch.result.title"),
                    Success = false,
                    Foldable = false,
                    Status = T("result.failed"),
                    Detail = DescribeException(ex)
                });
            }
            finally
            {
                _busy = false;
                try { if (_opCts == cts) _opCts = null; } catch { }
                try { cts.Dispose(); } catch { }
                if (!_closing)
                {
                    SetBatchBusyVisual(false);
                    _batchDirty = true;
                    await RefreshLocalAsync();
                }
            }
            if (_closing) return;
            if (cancelled)
            {
                // Cancelling is a deliberate user action: stop quietly and leave the status bar as the only feedback.
                Status(T("status.cancelled"));
                return;
            }

            foreach (var s in skipped)
            {
                rows.Add(new ResultRow
                {
                    Title = s.Title,
                    Success = true,
                    Skipped = true,
                    Foldable = false,
                    Status = T("result.skippedTag"),
                    Detail = s.ReasonText ?? ""
                });
            }

            string head, headFail = "";
            if (failedTargets == 0)
            {
                head = T("results.summary.batchAll", doneTargets);
            }
            else
            {
                head = doneTargets > 0 ? T("results.summary.batchFailedPrefix", doneTargets) : "";
                headFail = T("results.summary.batchFailCount", failedTargets);
            }
            Status(failedTargets == 0 ? T("status.installDone") : T("status.installPartial"));
            Dialogs.ShowResultsDialog(this, T("batch.result.title"), head, headFail, rows, _t);
        }

        void AppendBatchResultRows(List<ResultRow> rows, BatchConfirmItem item, InstallOutcome outcome)
        {
            var targetRoot = item.Plan != null && item.Plan.Target != null ? item.Plan.Target.Root : item.Root;
            foreach (var r in outcome.Results)
            {
                var isProvider = r.ComponentKey == ComponentKeys.DlssgToXefg || r.ComponentKey == ComponentKeys.XefgAco;
                var fullPath = r.TargetPath ?? "";
                var relPath = "";
                if (fullPath.Length > 0)
                {
                    relPath = Dialogs.PathUnderRoot(targetRoot, fullPath);
                    if (r.Success && !r.Skipped && isProvider
                        && relPath.Length > 0 && relPath[relPath.Length - 1] != '\\' && relPath[relPath.Length - 1] != '/')
                    {
                        relPath += "\\";
                    }
                }
                var row = new ResultRow
                {
                    Title = item.Title + " · " + T("component." + r.ComponentKey),
                    Tag = r.Tag ?? "",
                    Success = r.Success,
                    Skipped = r.Skipped,
                    Foldable = true,
                    Status = !r.Success ? T("result.failed") : r.Skipped ? T("result.skippedTag") : T("result.installed"),
                    Path = relPath,
                    FullPath = fullPath,
                    PathLabel = r.Success && !r.Skipped ? T("result.written") : ""
                };
                if (!r.Success)
                {
                    var message = T(r.MessageKey);
                    row.Detail = string.IsNullOrEmpty(r.Detail) ? message : T("error.detailSimple", message, r.Detail);
                }
                else if (r.Skipped)
                {
                    row.Detail = T(r.MessageKey);
                    row.Path = "";
                }
                rows.Add(row);
            }
        }

        void SetBatchBusyVisual(bool busy)
        {
            _batchRunning = busy;
            if (busy)
            {
                // The detail actions are blocked by _busy during a batch, so dim them to match.
                if (_installButton != null) _installButton.IsEnabled = false;
                if (_upgradeAllButton != null) _upgradeAllButton.IsEnabled = false;
                if (_restoreButton != null) _restoreButton.IsEnabled = false;
            }
            else
            {
                _batchStep = 0;
                _batchStepTotal = 0;
            }
            // Keep the list interactive and dim it instead of disabling it (same as the single-target flow).
            GameList.Opacity = busy ? 0.6 : 1.0;
            UpdateBatchUpdateButton();
            if (!busy) UpdateInstallState();
        }

        // ------------------------------------------------------------------ restore flow

        async void OnRestoreClick(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            try
            {
                RestorePlan plan = null;
                while (true)
                {
                    await RefreshLocalSilentAsync();
                    var target = _currentTarget;
                    var scan = _currentScan;
                    if (target == null)
                    {
                        Dialogs.ShowMessage(this, T("restore.title"), T("error.target.missing"), true);
                        return;
                    }
                    plan = RestoreService.BuildPlan(target, _svc.State.Data, _svc.Paths.DataDir, _svc.Settings.RedOtterDir, scan);
                    if (plan.BlockKey == "error.gameRunning")
                    {
                        if (Dialogs.ShowGameRunningPrompt(this, plan.BlockDetail, _t)) continue;
                        return;
                    }
                    if (plan.BlockKey != null)
                    {
                        var msg = T(plan.BlockKey);
                        if (!string.IsNullOrEmpty(plan.BlockDetail)) msg += "  " + plan.BlockDetail;
                        Dialogs.ShowMessage(this, T("restore.title"), msg, true);
                        return;
                    }
                    break;
                }

                bool hasBinaryWork = plan.BinaryAction == "restore-snapshot" || plan.BinaryAction == "copy-from-redotter" || plan.OfferOptionalSnapshot;
                if (plan.Items.Count == 0 && !hasBinaryWork)
                {
                    string msg;
                    if (plan.BinaryAction == "skip-official") msg = T("restore.nothingToDo");
                    else if (plan.BinaryAction == "no-snapshot") msg = T("restore.binary.noSnapshot");
                    else if (plan.BinaryAction == "skip-missing") msg = T("restore.binary.missing");
                    else msg = T("restore.binary.unknownWithoutSnapshot");
                    Dialogs.ShowMessage(this, T("restore.title"), msg, false);
                    return;
                }

                var choice = Dialogs.ShowRestoreDialog(this, plan, _t);
                if (!choice.Confirmed) return;

                var outcome = await Task.Run(delegate
                {
                    return RestoreService.Execute(plan, choice.SelectedPaths, choice.UseOptionalSnapshot, _svc.State, _svc.Log);
                });
                var rows = new List<ResultRow>();
                int restoreOk = 0, restoreFailed = 0;
                var restoreRoot = plan.Target != null ? plan.Target.Root : null;
                foreach (var r in outcome.Results)
                {
                    if (r.Success) restoreOk++; else restoreFailed++;
                    var detail = r.Detail ?? "";
                    rows.Add(new ResultRow
                    {
                        Title = T(r.MessageKey),
                        Success = r.Success,
                        Foldable = false,
                        Path = detail.Length > 0 ? Dialogs.PathUnderRoot(restoreRoot, detail) : "",
                        FullPath = detail
                    });
                }
                if (rows.Count == 0)
                {
                    rows.Add(new ResultRow { Title = T("restore.title"), Success = true, Foldable = false, Detail = T("restore.nothingSelected") });
                }
                string restoreHead, restoreHeadFail = "";
                if (restoreFailed == 0)
                {
                    restoreHead = T("results.summary.restoreAll", restoreOk);
                }
                else
                {
                    restoreHead = restoreOk > 0 ? T("results.summary.restoreFailedPrefix", restoreOk) : "";
                    restoreHeadFail = T("results.summary.failItems", restoreFailed);
                }
                Status(outcome.AllSuccess ? T("status.restoreDone") : T("status.restorePartial"));
                Dialogs.ShowResultsDialog(this, T("restore.resultsTitle"), restoreHead, restoreHeadFail, rows, _t);
            }
            catch (Exception ex)
            {
                if (AdminHelper.IsAccessDenied(ex))
                {
                    HandlePermissionPrompt(ex.Message);
                }
                else
                {
                    _svc.Log.Error("Restore failed", ex);
                    Dialogs.ShowMessage(this, T("restore.title"), DescribeException(ex), true);
                }
            }
            finally
            {
                if (!_closing)
                {
                    _batchDirty = true;
                    try { await RefreshLocalAsync(); }
                    catch { }
                }
            }
        }
    }
}
