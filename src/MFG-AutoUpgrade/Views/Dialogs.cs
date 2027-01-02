using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using MFG.AutoUpgrade.Core;

namespace MFG.AutoUpgrade.UI
{
    public class RestoreDialogResult
    {
        public bool Confirmed;
        public List<string> SelectedPaths = new List<string>();
        public bool UseOptionalSnapshot;
    }

    public class ConflictDialogResult
    {
        public HashSet<string> ApprovedPaths;
        public bool UpdateIniPlugins;
    }

    public class BatchConfirmItem
    {
        public string Title = "";
        public string Root = "";
        public InstallPlan Plan;
        public string ReasonText = "";
    }

    public class BatchConfirmResult
    {
        public bool Confirmed;
        public bool UpdateIniPlugins;
    }

    public class ResultRow
    {
        public string Title = "";
        public string Tag = "";
        public string Status = "";
        public string Detail = "";
        public string Path = "";
        public string FullPath = "";
        public string PathLabel = "";
        public bool Success = true;
        public bool Skipped;
        public bool Foldable;
    }

    /// <summary>Custom borderless modal dialogs following the RedOtter visual language.</summary>
    public static class Dialogs
    {
        static ControlTemplate WindowTemplate()
        {
            var grid = new FrameworkElementFactory(typeof(Grid));
            grid.SetValue(Panel.BackgroundProperty, new TemplateBindingExtension(Window.BackgroundProperty));
            var frame = new FrameworkElementFactory(typeof(Border));
            frame.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Window.BorderBrushProperty));
            frame.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Window.BorderThicknessProperty));
            var adorner = new FrameworkElementFactory(typeof(AdornerDecorator));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(Window.ContentProperty));
            presenter.SetValue(ContentPresenter.ContentTemplateProperty, new TemplateBindingExtension(Window.ContentTemplateProperty));
            adorner.AppendChild(presenter);
            frame.AppendChild(adorner);
            grid.AppendChild(frame);
            return new ControlTemplate(typeof(Window)) { VisualTree = grid };
        }

        public static Window CreateWindow(Window owner, string title, double width)
        {
            var window = new Window
            {
                Title = title,
                Width = width,
                SizeToContent = SizeToContent.Height,
                Owner = owner != null && owner.IsVisible ? owner : null,
                WindowStartupLocation = owner != null && owner.IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                ShowInTaskbar = false,
                ResizeMode = ResizeMode.NoResize,
                WindowStyle = WindowStyle.None,
                UseLayoutRounding = true,
                SnapsToDevicePixels = true,
                FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
                FontSize = 13,
                MaxHeight = Math.Max(300, Math.Min(820, SystemParameters.WorkArea.Height - 50)),
                MaxWidth = Math.Max(300, SystemParameters.WorkArea.Width - 40),
                Template = WindowTemplate(),
                BorderThickness = new Thickness(1)
            };
            window.SetResourceReference(Window.BackgroundProperty, "ThemeSurface");
            window.SetResourceReference(Window.ForegroundProperty, "ThemeInk");
            window.SetResourceReference(Window.BorderBrushProperty, "ThemeBorder");
            NativeFrame.Attach(window, false);
            window.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                {
                    window.Close();
                    e.Handled = true;
                }
            };
            return window;
        }

        public static void SetContent(Window window, UIElement content, UIElement footer)
        {
            var root = new DockPanel();
            root.SetResourceReference(DockPanel.BackgroundProperty, "ThemeSurface");
            var header = new Border { Padding = new Thickness(20, 10, 10, 10), BorderThickness = new Thickness(0, 0, 0, 1) };
            header.SetResourceReference(Border.BorderBrushProperty, "ThemeHairline");
            var row = new DockPanel();
            var close = new Button { Width = 32, Height = 32, ToolTip = Loc.Instance["dialog.close"] };
            close.Style = Application.Current != null ? Application.Current.TryFindResource("IconButton") as Style : null;
            UiAttach.SetIcon(close, UiAttach.CloseGlyph);
            close.SetResourceReference(Control.ForegroundProperty, "ThemeMuted");
            close.Click += delegate { window.Close(); };
            DockPanel.SetDock(close, Dock.Right);
            row.Children.Add(close);
            var titleBlock = new TextBlock
            {
                Text = window.Title,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            titleBlock.SetResourceReference(TextBlock.ForegroundProperty, "ThemeInk");
            row.Children.Add(titleBlock);
            header.Child = row;
            header.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed)
                {
                    try { window.DragMove(); } catch { }
                }
            };
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);
            if (footer != null)
            {
                var footerBorder = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(20, 12, 20, 14) };
                footerBorder.SetResourceReference(Border.BorderBrushProperty, "ThemeHairline");
                footerBorder.SetResourceReference(Border.BackgroundProperty, "ThemeLayer");
                footerBorder.Child = footer;
                DockPanel.SetDock(footerBorder, Dock.Bottom);
                root.Children.Add(footerBorder);
            }
            var viewer = content as ScrollViewer;
            if (viewer == null)
            {
                viewer = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            }
            viewer.MaxHeight = Math.Max(120, window.MaxHeight - 150);
            root.Children.Add(viewer);
            window.Content = root;
        }

        public static Button MakeButton(string text, bool primary, double minWidth = 92)
        {
            var button = new Button { Content = text, MinWidth = minWidth, Height = 34, Margin = new Thickness(8, 0, 0, 0), IsDefault = primary };
            if (primary)
            {
                var style = Application.Current != null ? Application.Current.TryFindResource("PrimaryButton") as Style : null;
                if (style != null) button.Style = style;
                button.Height = 34;
            }
            else
            {
                var style = Application.Current != null ? Application.Current.TryFindResource("GhostButton") as Style : null;
                if (style != null) button.Style = style;
                button.Height = 34;
            }
            return button;
        }

        public static WrapPanel MakeFooter(params UIElement[] buttons)
        {
            var panel = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            foreach (var b in buttons) panel.Children.Add(b);
            return panel;
        }

        public static TextBlock Label(string text, string styleKey, Thickness? margin = null)
        {
            var block = new TextBlock { Text = text };
            if (styleKey != null) block.SetResourceReference(FrameworkElement.StyleProperty, styleKey);
            if (margin.HasValue) block.Margin = margin.Value;
            return block;
        }

        static StackPanel InfoContent(string message, bool error)
        {
            var panel = new StackPanel { Margin = new Thickness(20, 16, 20, 18) };
            var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 20 };
            text.SetResourceReference(TextBlock.ForegroundProperty, error ? "ThemeWarning" : "ThemeInk");
            panel.Children.Add(text);
            return panel;
        }

        public static bool ShowOpenSourceNotice(Window owner, I18n i18n)
        {
            var window = CreateWindow(owner, i18n.T("dialog.notice.title"), 620);
            var panel = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
            panel.Children.Add(Label(i18n.T("dialog.notice.intro"), "BodyText", new Thickness(0, 0, 0, 6)));
            panel.Children.Add(NoticeLinkLine(null, ExternalLinks.ProjectUrl));
            panel.Children.Add(Label(i18n.T("dialog.notice.scope"), "BodyText", new Thickness(0, 10, 0, 10)));
            panel.Children.Add(Label(i18n.T("dialog.notice.related"), "RowTitleText", new Thickness(0, 0, 0, 6)));
            panel.Children.Add(NoticeLinkLine("RedOtter", ExternalLinks.RedOtterUrl));
            panel.Children.Add(NoticeLinkLine("MFG Unlocker", ExternalLinks.ComponentUrl(ComponentCatalog.MfgUnlocker)));
            panel.Children.Add(NoticeLinkLine("dlssg-to-xefg", ExternalLinks.ComponentUrl(ComponentCatalog.DlssgToXefg)));
            panel.Children.Add(NoticeLinkLine("XeFG Native ACO", ExternalLinks.ComponentUrl(ComponentCatalog.XefgAco)));
            panel.Children.Add(NoticeLinkLine(i18n.T("component." + ComponentKeys.OptiCompanion), ExternalLinks.ComponentUrl(ComponentCatalog.OptiCompanion)));
            panel.Children.Add(Label(i18n.T("dialog.notice.footer"), "CaptionText", new Thickness(0, 10, 0, 0)));

            var dontShow = false;
            var footer = new DockPanel { LastChildFill = false };
            var toggle = new CheckBox
            {
                IsChecked = false,
                Style = Application.Current != null ? Application.Current.TryFindResource("ToggleSwitch") as Style : null,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            var toggleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            toggleRow.Children.Add(toggle);
            var toggleLabel = Label(i18n.T("dialog.notice.dontShowAgain"), "BodyText");
            toggleLabel.VerticalAlignment = VerticalAlignment.Center;
            toggleRow.Children.Add(toggleLabel);
            DockPanel.SetDock(toggleRow, Dock.Left);
            footer.Children.Add(toggleRow);
            var ok = MakeButton(i18n.T("dialog.notice.ok"), true, 110);
            ok.Click += delegate { dontShow = toggle.IsChecked == true; window.Close(); };
            DockPanel.SetDock(ok, Dock.Right);
            footer.Children.Add(ok);
            SetContent(window, panel, footer);
            window.ShowDialog();
            return dontShow;
        }

        static TextBlock NoticeLinkLine(string label, string url)
        {
            var block = new TextBlock { Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap };
            block.SetResourceReference(TextBlock.ForegroundProperty, "ThemeInk");
            if (!string.IsNullOrEmpty(label)) block.Inlines.Add(new Run(label + "  "));
            var run = new Run(url);
            var link = new Hyperlink(run);
            var style = Application.Current != null ? Application.Current.TryFindResource("StandaloneLink") as Style : null;
            if (style != null) link.Style = style;
            link.ToolTip = url;
            link.Click += delegate { ExternalLinks.OpenUrl(url); };
            block.Inlines.Add(link);
            return block;
        }

        public static void ShowMessage(Window owner, string title, string message, bool error = false)
        {
            var i18n = App.Services.I18n;
            var window = CreateWindow(owner, title, 560);
            var content = InfoContent(message, error);
            var ok = MakeButton(i18n.T("dialog.ok"), true);
            ok.Click += delegate { window.Close(); };
            SetContent(window, content, MakeFooter(ok));
            window.ShowDialog();
        }

        /// <summary>Message dialog with an intro paragraph followed by heading/body sections (used by the companion OptiScaler explanation).</summary>
        public static void ShowSections(Window owner, string title, string intro, string[] headings, string[] bodies, string footerText = null, string linkText = null, string linkUrl = null)
        {
            var i18n = App.Services.I18n;
            var window = CreateWindow(owner, title, 560);
            var panel = new StackPanel { Margin = new Thickness(20, 16, 20, 18) };
            if (!string.IsNullOrEmpty(intro))
            {
                var introBlock = new TextBlock { Text = intro, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 20 };
                introBlock.SetResourceReference(TextBlock.ForegroundProperty, "ThemeInk");
                panel.Children.Add(introBlock);
            }
            for (int i = 0; i < headings.Length; i++)
            {
                if (!string.IsNullOrEmpty(headings[i]))
                {
                    var heading = Label(headings[i], "RowTitleText", new Thickness(0, i == 0 && string.IsNullOrEmpty(intro) ? 0 : 14, 0, 4));
                    panel.Children.Add(heading);
                }
                if (bodies != null && i < bodies.Length && !string.IsNullOrEmpty(bodies[i]))
                {
                    var body = new TextBlock { Text = bodies[i], TextWrapping = TextWrapping.Wrap, FontSize = 12.5, LineHeight = 20 };
                    body.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
                    panel.Children.Add(body);
                }
            }
            if (!string.IsNullOrEmpty(footerText) || (!string.IsNullOrEmpty(linkText) && !string.IsNullOrEmpty(linkUrl)))
            {
                var footer = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, LineHeight = 20, Margin = new Thickness(0, 14, 0, 0) };
                footer.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
                if (!string.IsNullOrEmpty(footerText)) footer.Inlines.Add(new Run(footerText));
                if (!string.IsNullOrEmpty(linkText) && !string.IsNullOrEmpty(linkUrl))
                {
                    if (!string.IsNullOrEmpty(footerText)) footer.Inlines.Add(new Run(" "));
                    var link = new Hyperlink(new Run(linkText));
                    var linkStyle = Application.Current != null ? Application.Current.TryFindResource("StandaloneLink") as Style : null;
                    if (linkStyle != null) link.Style = linkStyle;
                    link.ToolTip = linkUrl;
                    var url = linkUrl;
                    link.Click += delegate { ExternalLinks.OpenUrl(url); };
                    footer.Inlines.Add(link);
                }
                panel.Children.Add(footer);
            }
            var ok = MakeButton(i18n.T("dialog.ok"), true);
            ok.Click += delegate { window.Close(); };
            SetContent(window, panel, MakeFooter(ok));
            window.ShowDialog();
        }

        public static bool Confirm(Window owner, string title, string message, string confirmLabel, string cancelLabel)
        {
            var i18n = App.Services.I18n;
            var window = CreateWindow(owner, title, 560);
            var content = InfoContent(message, false);
            var result = false;
            var cancel = MakeButton(cancelLabel ?? i18n.T("dialog.cancel"), false);
            cancel.Click += delegate { window.Close(); };
            var confirm = MakeButton(confirmLabel ?? i18n.T("dialog.confirm"), true);
            confirm.Click += delegate { result = true; window.Close(); };
            SetContent(window, content, MakeFooter(cancel, confirm));
            window.ShowDialog();
            return result;
        }

        public static bool ShowUacPrompt(Window owner, string directory, I18n i18n)
        {
            var window = CreateWindow(owner, i18n.T("dialog.permission.title"), 580);
            var content = InfoContent(i18n.T("dialog.permission.message", directory), true);
            var result = false;
            var cancel = MakeButton(i18n.T("dialog.cancel"), false);
            cancel.Click += delegate { window.Close(); };
            var restart = MakeButton(i18n.T("dialog.permission.restart"), true, 140);
            restart.Click += delegate { result = true; window.Close(); };
            SetContent(window, content, MakeFooter(cancel, restart));
            window.ShowDialog();
            return result;
        }

        public static bool ShowGameRunningPrompt(Window owner, string processes, I18n i18n)
        {
            var window = CreateWindow(owner, i18n.T("dialog.gameRunning.title"), 600);
            var panel = new StackPanel { Margin = new Thickness(20, 16, 20, 18) };
            panel.Children.Add(Label(i18n.T("dialog.gameRunning.message"), "BodyText", new Thickness(0, 0, 0, 8)));
            var list = Label(processes ?? "", "MonoText");
            panel.Children.Add(list);
            var result = false;
            var cancel = MakeButton(i18n.T("dialog.cancel"), false);
            cancel.Click += delegate { window.Close(); };
            var retry = MakeButton(i18n.T("dialog.gameRunning.retry"), true, 120);
            retry.Click += delegate { result = true; window.Close(); };
            SetContent(window, panel, MakeFooter(cancel, retry));
            window.ShowDialog();
            return result;
        }

        // ------------------------------------------------------------------ conflict confirm

        sealed class ConflictAction
        {
            public string Kind; // remove | write | replace
            public string Path;
            public bool IsDirectory;
            public ConflictAction(string kind, string path, bool isDirectory) { Kind = kind; Path = path; IsDirectory = isDirectory; }
        }

        internal static string PathUnderRoot(string root, string fullPath)
        {
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(fullPath)) return fullPath;
            var trimmedRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (trimmedRoot.Length > 0
                && fullPath.Length > trimmedRoot.Length
                && fullPath.StartsWith(trimmedRoot, StringComparison.OrdinalIgnoreCase)
                && (fullPath[trimmedRoot.Length] == Path.DirectorySeparatorChar || fullPath[trimmedRoot.Length] == Path.AltDirectorySeparatorChar))
            {
                return fullPath.Substring(trimmedRoot.Length + 1);
            }
            return fullPath;
        }

        static DockPanel BuildTargetRootLine(I18n i18n, string root)
        {
            var line = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var label = Label(i18n.T("dialog.conflict.targetRoot"), "FaintText");
            label.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(label, Dock.Left);
            line.Children.Add(label);
            var path = Label(root, "MonoText", new Thickness(8, 0, 0, 0));
            path.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(path);
            return line;
        }

        static Grid BuildActionRow(I18n i18n, ConflictAction action, string root)
        {
            string labelKey = action.Kind == "remove" ? "dialog.conflict.opRemove" : action.Kind == "replace" ? "dialog.conflict.opReplace" : "dialog.conflict.opWrite";
            string colorKey = action.Kind == "write" ? "ThemeSuccess" : "ThemeWarning";
            var row = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var tag = new TextBlock { Text = i18n.T(labelKey), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Top };
            tag.SetResourceReference(TextBlock.ForegroundProperty, colorKey);
            Grid.SetColumn(tag, 0);
            row.Children.Add(tag);

            var display = PathUnderRoot(root, action.Path);
            if (action.IsDirectory && display.Length > 0 && display[display.Length - 1] != '\\' && display[display.Length - 1] != '/') display += "\\";
            var trimmed = display.TrimEnd('\\', '/');
            var cut = trimmed.LastIndexOfAny(new[] { '\\', '/' });
            var dirPart = cut >= 0 ? display.Substring(0, cut + 1) : "";
            var namePart = cut >= 0 ? display.Substring(cut + 1) : display;

            var text = new TextBlock
            {
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Top,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                ToolTip = action.Path
            };
            var dirRun = new Run(dirPart);
            dirRun.SetResourceReference(TextElement.ForegroundProperty, "ThemeMuted");
            var nameRun = new Run(namePart);
            nameRun.SetResourceReference(TextElement.ForegroundProperty, "ThemeInk");
            text.Inlines.Add(dirRun);
            text.Inlines.Add(nameRun);
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            return row;
        }

        static Border BuildComponentCard(I18n i18n, PlannedComponent comp, string root)
        {
            var removals = new List<ConflictAction>();
            var replaces = new List<ConflictAction>();
            var writes = new List<ConflictAction>();
            string oldVersion = "";
            string differentOldVersion = "";
            var binaryReplace = false;
            foreach (var conflict in comp.Conflicts)
            {
                if (conflict.Optional) continue;
                if (!string.IsNullOrEmpty(conflict.ExistingVersion))
                {
                    if (string.IsNullOrEmpty(oldVersion)) oldVersion = conflict.ExistingVersion;
                    if (string.IsNullOrEmpty(differentOldVersion)
                        && !string.Equals(conflict.ExistingVersion, comp.Tag, StringComparison.OrdinalIgnoreCase))
                    {
                        differentOldVersion = conflict.ExistingVersion;
                    }
                }
                if (conflict.Kind == "replace-binary")
                {
                    binaryReplace = true;
                    replaces.Add(new ConflictAction("replace", conflict.Path, conflict.IsDirectory));
                }
            }
            if (!string.IsNullOrEmpty(differentOldVersion)) oldVersion = differentOldVersion;
            if (!binaryReplace)
            {
                var targetReplaced = false;
                foreach (var conflict in comp.Conflicts)
                {
                    if (conflict.Optional) continue;
                    var sameAsTarget = !string.IsNullOrEmpty(comp.TargetPath)
                        && string.Equals(conflict.Path, comp.TargetPath, StringComparison.OrdinalIgnoreCase);
                    if (sameAsTarget)
                    {
                        targetReplaced = true;
                        replaces.Add(new ConflictAction("replace", conflict.Path, conflict.IsDirectory));
                    }
                    else
                    {
                        removals.Add(new ConflictAction("remove", conflict.Path, conflict.IsDirectory));
                    }
                }
                var isProvider = comp.ComponentKey == ComponentKeys.DlssgToXefg || comp.ComponentKey == ComponentKeys.XefgAco;
                if (!targetReplaced && !string.IsNullOrEmpty(comp.TargetPath))
                    writes.Add(new ConflictAction("write", comp.TargetPath, isProvider));
            }

            var parts = new List<string>();
            if (removals.Count > 0) parts.Add(i18n.T("dialog.conflict.countRemove", removals.Count.ToString()));
            if (replaces.Count > 0) parts.Add(i18n.T("dialog.conflict.countReplace", replaces.Count.ToString()));
            if (writes.Count > 0) parts.Add(i18n.T("dialog.conflict.countWrite", writes.Count.ToString()));
            var summaryText = string.Join(" · ", parts.ToArray());

            var card = new Border { Margin = new Thickness(0, 0, 0, 8) };
            card.SetResourceReference(FrameworkElement.StyleProperty, "CardStyle");
            card.Padding = new Thickness(0);
            var stack = new StackPanel();

            var header = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, Padding = new Thickness(16, 11, 16, 11) };
            var headGrid = new Grid();
            headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var name = Label(i18n.T("component." + comp.ComponentKey), "RowTitleText");
            name.VerticalAlignment = VerticalAlignment.Center;
            headGrid.Children.Add(name);

            var version = new TextBlock { Margin = new Thickness(10, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
            var oldRun = new Run(string.IsNullOrEmpty(oldVersion) ? i18n.T("version.unknown") : oldVersion);
            oldRun.SetResourceReference(TextElement.ForegroundProperty, "ThemeMuted");
            var arrowRun = new Run(" → ");
            arrowRun.SetResourceReference(TextElement.ForegroundProperty, "ThemeFaint");
            var newRun = new Run(comp.Tag);
            newRun.SetResourceReference(TextElement.ForegroundProperty, "ThemeAccentText");
            newRun.FontWeight = FontWeights.SemiBold;
            version.Inlines.Add(oldRun);
            version.Inlines.Add(arrowRun);
            version.Inlines.Add(newRun);
            Grid.SetColumn(version, 1);
            headGrid.Children.Add(version);

            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var summary = new TextBlock { Text = summaryText, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            summary.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
            right.Children.Add(summary);
            var chevron = new System.Windows.Shapes.Path
            {
                Width = 16,
                Height = 16,
                Stretch = Stretch.None,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0),
                StrokeThickness = 1.25,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Data = UiAttach.ChevronDownGlyph
            };
            chevron.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "ThemeMuted");
            right.Children.Add(chevron);
            Grid.SetColumn(right, 2);
            headGrid.Children.Add(right);

            header.Child = headGrid;
            stack.Children.Add(header);

            var body = new StackPanel { Margin = new Thickness(16, 0, 16, 12), Visibility = Visibility.Collapsed };
            foreach (var action in removals) body.Children.Add(BuildActionRow(i18n, action, root));
            foreach (var action in replaces) body.Children.Add(BuildActionRow(i18n, action, root));
            foreach (var action in writes) body.Children.Add(BuildActionRow(i18n, action, root));
            if (comp.ComponentKey == ComponentKeys.OptiCompanion)
            {
                var warn = Label(i18n.T("companion.replaceWarning"), "CaptionText", new Thickness(0, 8, 0, 0));
                warn.SetResourceReference(TextBlock.ForegroundProperty, "ThemeWarning");
                body.Children.Add(warn);
            }
            stack.Children.Add(body);

            card.Child = stack;
            header.MouseLeftButtonUp += delegate
            {
                var open = body.Visibility != Visibility.Visible;
                body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                chevron.Data = open ? UiAttach.ChevronUpGlyph : UiAttach.ChevronDownGlyph;
            };
            return card;
        }

        public static ConflictDialogResult ShowConflictDialog(Window owner, InstallPlan plan, I18n i18n)
        {
            var window = CreateWindow(owner, i18n.T("dialog.conflict.title"), 680);
            var panel = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };

            var optionalBoxes = new List<KeyValuePair<CheckBox, string>>();
            var optionalConflicts = new List<ConflictItem>();
            var seenOptional = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var requiredPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var shownComponents = new List<PlannedComponent>();
            foreach (var comp in plan.Components)
            {
                if (comp.Action != "install" || comp.ErrorKey != null || comp.Conflicts.Count == 0) continue;
                var hasRequiredConflict = false;
                foreach (var conflict in comp.Conflicts)
                {
                    if (conflict.Optional)
                    {
                        if (seenOptional.Add(conflict.Path)) optionalConflicts.Add(conflict);
                    }
                    else
                    {
                        hasRequiredConflict = true;
                    }
                }
                if (hasRequiredConflict) shownComponents.Add(comp);
            }

            panel.Children.Add(Label(i18n.T("dialog.conflict.intro", shownComponents.Count.ToString()), "BodyText", new Thickness(0, 0, 0, 10)));

            var targetRoot = plan.Target != null ? plan.Target.Root : null;
            if (!string.IsNullOrEmpty(targetRoot)) panel.Children.Add(BuildTargetRootLine(i18n, targetRoot));

            for (var i = 0; i < shownComponents.Count; i++)
            {
                var comp = shownComponents[i];
                foreach (var conflict in comp.Conflicts)
                {
                    if (!conflict.Optional) requiredPaths.Add(conflict.Path);
                }
                panel.Children.Add(BuildComponentCard(i18n, comp, targetRoot));
            }

            // Manual/unknown items do not belong to any single component, so they are listed in their own card at the bottom.
            if (optionalConflicts.Count > 0)
            {
                var card = new Border { Margin = new Thickness(0, 0, 0, 10) };
                card.SetResourceReference(FrameworkElement.StyleProperty, "CardStyle");
                var stack = new StackPanel();
                stack.Children.Add(Label(i18n.T("dialog.conflict.optionalHeading"), "RowTitleText"));
                stack.Children.Add(Label(i18n.T("dialog.conflict.optionalIntro"), "CaptionText", new Thickness(0, 3, 0, 8)));
                foreach (var conflict in optionalConflicts)
                {
                    var box = new CheckBox { IsChecked = conflict.CheckedByDefault, Margin = new Thickness(0, 2, 0, 2) };
                    box.Content = conflict.Kind == "old-asi-manual"
                        ? i18n.T("dialog.conflict.manualMfg", conflict.Path)
                        : i18n.T("dialog.conflict.manualProvider", conflict.Path);
                    box.SetResourceReference(Control.ForegroundProperty, "ThemeInk");
                    optionalBoxes.Add(new KeyValuePair<CheckBox, string>(box, conflict.Path));
                    stack.Children.Add(box);
                }
                var warning = Label(i18n.T("dialog.conflict.optionalWarning"), "CaptionText", new Thickness(0, 8, 0, 0));
                warning.SetResourceReference(TextBlock.ForegroundProperty, "ThemeWarning");
                stack.Children.Add(warning);
                card.Child = stack;
                panel.Children.Add(card);
            }

            // Only game targets have a game-root OptiScaler.ini; hide the option for the RedOtter folder target.
            CheckBox updateIniToggle = null;
            if (plan.Target != null && string.Equals(plan.Target.Kind, "game", StringComparison.OrdinalIgnoreCase))
            {
                var updateIniRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 12, 0, 2) };
                updateIniToggle = new CheckBox
                {
                    IsChecked = false,
                    Style = Application.Current != null ? Application.Current.TryFindResource("ToggleSwitch") as Style : null,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 1, 0, 0)
                };
                updateIniRow.Children.Add(updateIniToggle);
                var updateIniText = new StackPanel { Margin = new Thickness(2, 0, 0, 0) };
                updateIniText.Children.Add(Label(i18n.T("dialog.conflict.updateIni"), "BodyText"));
                updateIniText.Children.Add(Label(i18n.T("dialog.conflict.updateIniHint"), "FaintText", new Thickness(0, 2, 0, 0)));
                updateIniRow.Children.Add(updateIniText);
                panel.Children.Add(updateIniRow);
            }

            ConflictDialogResult result = null;
            var cancel = MakeButton(i18n.T("dialog.cancel"), false);
            cancel.Click += delegate { window.Close(); };
            var confirm = MakeButton(i18n.T("dialog.conflict.confirm"), true, 130);
            confirm.Click += delegate
            {
                var kept = new List<string>();
                foreach (var pair in optionalBoxes)
                {
                    if (pair.Key.IsChecked != true) kept.Add(pair.Value);
                }
                if (kept.Count > 0)
                {
                    var proceed = Confirm(window, i18n.T("dialog.conflict.keptTitle"),
                        i18n.T("dialog.conflict.keptMessage", string.Join("\n", kept.ToArray())),
                        i18n.T("dialog.conflict.keptContinue"), i18n.T("dialog.conflict.keptBack"));
                    if (!proceed) return;
                }
                var set = new HashSet<string>(requiredPaths, StringComparer.OrdinalIgnoreCase);
                foreach (var pair in optionalBoxes)
                {
                    if (pair.Key.IsChecked == true) set.Add(pair.Value);
                }
                result = new ConflictDialogResult { ApprovedPaths = set, UpdateIniPlugins = updateIniToggle != null && updateIniToggle.IsChecked == true };
                window.Close();
            };
            SetContent(window, panel, MakeFooter(cancel, confirm));
            window.ShowDialog();
            return result;
        }

        // ------------------------------------------------------------------ batch confirm

        public static BatchConfirmResult ShowBatchConfirmDialog(Window owner, IList<BatchConfirmItem> items, IList<BatchConfirmItem> skipped, I18n i18n)
        {
            var window = CreateWindow(owner, i18n.T("batch.confirm.title"), 700);
            var panel = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
            panel.Children.Add(Label(i18n.T("batch.confirm.intro", items.Count.ToString()), "BodyText", new Thickness(0, 0, 0, 4)));
            panel.Children.Add(Label(i18n.T("batch.confirm.keepManual"), "CaptionText", new Thickness(0, 0, 0, 10)));

            bool hasGame = false;
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var plan = item.Plan;
                if (plan == null) continue;
                if (plan.Target != null && string.Equals(plan.Target.Kind, "game", StringComparison.OrdinalIgnoreCase)) hasGame = true;

                var head = new StackPanel { Margin = new Thickness(0, i == 0 ? 4 : 14, 0, 8) };
                head.Children.Add(Label(item.Title, "RowTitleText"));
                if (!string.IsNullOrEmpty(item.Root))
                {
                    var path = Label(item.Root, "MonoText", new Thickness(0, 2, 0, 0));
                    path.TextWrapping = TextWrapping.Wrap;
                    head.Children.Add(path);
                }
                panel.Children.Add(head);

                foreach (var comp in plan.Components)
                {
                    if (comp.ErrorKey != null || comp.Action != "install") continue;
                    panel.Children.Add(BuildComponentCard(i18n, comp, item.Root));
                }
            }

            if (skipped != null && skipped.Count > 0)
            {
                panel.Children.Add(Label(i18n.T("batch.confirm.skippedHeading"), "RowTitleText", new Thickness(0, 14, 0, 4)));
                for (int i = 0; i < skipped.Count; i++)
                {
                    var s = skipped[i];
                    var line = Label(s.Title + "  ·  " + (s.ReasonText ?? ""), "BodyText", new Thickness(0, 2, 0, 0));
                    line.TextWrapping = TextWrapping.Wrap;
                    panel.Children.Add(line);
                }
            }

            // Only game targets have a game-root OptiScaler.ini; hide the option when there are none.
            CheckBox updateIniToggle = null;
            if (hasGame)
            {
                var updateIniRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 14, 0, 2) };
                updateIniToggle = new CheckBox
                {
                    IsChecked = false,
                    Style = Application.Current != null ? Application.Current.TryFindResource("ToggleSwitch") as Style : null,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 1, 0, 0)
                };
                updateIniRow.Children.Add(updateIniToggle);
                var updateIniText = new StackPanel { Margin = new Thickness(2, 0, 0, 0) };
                updateIniText.Children.Add(Label(i18n.T("dialog.conflict.updateIni"), "BodyText"));
                updateIniText.Children.Add(Label(i18n.T("dialog.conflict.updateIniHint"), "FaintText", new Thickness(0, 2, 0, 0)));
                updateIniRow.Children.Add(updateIniText);
                panel.Children.Add(updateIniRow);
            }

            var result = new BatchConfirmResult();
            var cancel = MakeButton(i18n.T("dialog.cancel"), false);
            cancel.Click += delegate { window.Close(); };
            var confirm = MakeButton(i18n.T("batch.confirm.button"), true, 130);
            confirm.Click += delegate
            {
                result.Confirmed = true;
                result.UpdateIniPlugins = updateIniToggle != null && updateIniToggle.IsChecked == true;
                window.Close();
            };
            SetContent(window, panel, MakeFooter(cancel, confirm));
            window.ShowDialog();
            return result;
        }

        // ------------------------------------------------------------------ restore confirm

        static TextBlock BuildMonoPathText(string display, string tooltip)
        {
            var trimmed = display.TrimEnd('\\', '/');
            var cut = trimmed.LastIndexOfAny(new[] { '\\', '/' });
            var dirPart = cut >= 0 ? display.Substring(0, cut + 1) : "";
            var namePart = cut >= 0 ? display.Substring(cut + 1) : display;
            var text = new TextBlock
            {
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Top,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                ToolTip = string.IsNullOrEmpty(tooltip) ? display : tooltip
            };
            var dirRun = new Run(dirPart);
            dirRun.SetResourceReference(TextElement.ForegroundProperty, "ThemeMuted");
            var nameRun = new Run(namePart);
            nameRun.SetResourceReference(TextElement.ForegroundProperty, "ThemeInk");
            text.Inlines.Add(dirRun);
            text.Inlines.Add(nameRun);
            return text;
        }

        static DockPanel BuildRestorePathLine(I18n i18n, string labelKey, string display, string fullPath)
        {
            var line = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
            var label = new TextBlock { Text = i18n.T(labelKey), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 8, 0) };
            label.SetResourceReference(TextBlock.ForegroundProperty, "ThemeFaint");
            DockPanel.SetDock(label, Dock.Left);
            line.Children.Add(label);
            line.Children.Add(BuildMonoPathText(display, fullPath));
            return line;
        }

        static void ResolveRestoreItemTitle(RestoreItem item, I18n i18n, out string title, out string version)
        {
            if (item.Kind == "provider")
            {
                var folder = Path.GetFileName(item.Path.TrimEnd('\\', '/'));
                var parsed = ComponentNaming.ParseProviderFolder(folder);
                if (parsed.KnownPattern && !string.IsNullOrEmpty(parsed.ComponentKey))
                {
                    title = i18n.T("component." + parsed.ComponentKey);
                    version = string.IsNullOrEmpty(item.Version) ? (parsed.Tag ?? "") : item.Version;
                    return;
                }
            }
            if (item.Kind == "mfg-asi" || item.Kind == "mfg-asi-manual")
            {
                title = i18n.T("component." + ComponentKeys.MfgUnlocker);
                version = item.Kind == "mfg-asi" && !string.IsNullOrEmpty(item.Version) ? item.Version : i18n.T("restore.item.manualTag");
                return;
            }
            if (item.Kind == "manual-provider")
            {
                title = i18n.T("restore.item.manualProviderTitle");
                version = i18n.T("restore.item.manualTag");
                return;
            }
            title = Path.GetFileName(item.Path.TrimEnd('\\', '/'));
            version = "";
        }

        public static RestoreDialogResult ShowRestoreDialog(Window owner, RestorePlan plan, I18n i18n)
        {
            var result = new RestoreDialogResult();
            var window = CreateWindow(owner, i18n.T("restore.dialog.title"), 700);
            var panel = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
            var root = plan.Target != null ? plan.Target.Root : null;
            if (!string.IsNullOrEmpty(root)) panel.Children.Add(BuildTargetRootLine(i18n, root));

            var binaryBox = new Border { Margin = new Thickness(0, 0, 0, 10) };
            binaryBox.SetResourceReference(FrameworkElement.StyleProperty, "CardStyle");
            var binaryStack = new StackPanel();
            var heading = Label(i18n.T("restore.dialog.binaryHeading"), "RowTitleText", new Thickness(0, 0, 0, 6));
            binaryStack.Children.Add(heading);
            binaryStack.Children.Add(Label(i18n.T(plan.BinaryMessageKey), "BodyText", new Thickness(0, 0, 0, 4)));
            if (!string.IsNullOrEmpty(plan.TargetBinaryPath))
                binaryStack.Children.Add(BuildRestorePathLine(i18n, "restore.dialog.target", PathUnderRoot(root, plan.TargetBinaryPath), plan.TargetBinaryPath));
            if (!string.IsNullOrEmpty(plan.BinarySourcePath) && (plan.BinaryAction == "restore-snapshot" || plan.BinaryAction == "copy-from-redotter"))
                binaryStack.Children.Add(BuildRestorePathLine(i18n, "restore.dialog.source", PathUnderRoot(root, plan.BinarySourcePath), plan.BinarySourcePath));

            CheckBox optionalSnapshotBox = null;
            if (plan.OfferOptionalSnapshot && !string.IsNullOrEmpty(plan.SnapshotPath))
            {
                optionalSnapshotBox = new CheckBox { IsChecked = false, Margin = new Thickness(0, 8, 0, 0) };
                optionalSnapshotBox.Content = i18n.T("restore.dialog.useSnapshot", plan.SnapshotPath);
                optionalSnapshotBox.SetResourceReference(Control.ForegroundProperty, "ThemeInk");
                binaryStack.Children.Add(optionalSnapshotBox);
            }
            binaryBox.Child = binaryStack;
            panel.Children.Add(binaryBox);

            if (plan.Items.Count > 0)
            {
                var itemsBox = new Border { Margin = new Thickness(0, 0, 0, 6) };
                itemsBox.SetResourceReference(FrameworkElement.StyleProperty, "CardStyle");
                var itemsStack = new StackPanel();

                var headRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                var count = new TextBlock { Text = i18n.T("restore.dialog.itemsCount", plan.Items.Count.ToString()), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
                count.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
                DockPanel.SetDock(count, Dock.Right);
                headRow.Children.Add(count);
                headRow.Children.Add(Label(i18n.T("restore.dialog.itemsHeading"), "RowTitleText"));
                itemsStack.Children.Add(headRow);

                var boxes = new List<KeyValuePair<CheckBox, string>>();
                for (var i = 0; i < plan.Items.Count; i++)
                {
                    var item = plan.Items[i];
                    if (i > 0)
                    {
                        var sep = new Border { Height = 1, Margin = new Thickness(0, 4, 0, 4) };
                        sep.SetResourceReference(Border.BackgroundProperty, "ThemeHairline");
                        itemsStack.Children.Add(sep);
                    }

                    string itemTitle, itemVersion;
                    ResolveRestoreItemTitle(item, i18n, out itemTitle, out itemVersion);
                    var content = new StackPanel();
                    var titleLine = new TextBlock { FontSize = 12.5 };
                    var nameRun = new Run(itemTitle);
                    nameRun.SetResourceReference(TextElement.ForegroundProperty, "ThemeInk");
                    nameRun.FontWeight = FontWeights.SemiBold;
                    titleLine.Inlines.Add(nameRun);
                    if (!string.IsNullOrEmpty(itemVersion))
                    {
                        var verRun = new Run("  " + itemVersion);
                        verRun.FontSize = 11.5;
                        verRun.SetResourceReference(TextElement.ForegroundProperty, "ThemeMuted");
                        titleLine.Inlines.Add(verRun);
                    }
                    content.Children.Add(titleLine);

                    var rel = PathUnderRoot(root, item.Path);
                    if (item.IsDirectory && rel.Length > 0 && rel[rel.Length - 1] != '\\' && rel[rel.Length - 1] != '/') rel += "\\";
                    var pathText = BuildMonoPathText(rel, item.Path);
                    pathText.Margin = new Thickness(0, 3, 0, 0);
                    content.Children.Add(pathText);

                    var box = new CheckBox { IsChecked = true, Content = content };
                    box.SetResourceReference(Control.ForegroundProperty, "ThemeInk");
                    boxes.Add(new KeyValuePair<CheckBox, string>(box, item.Path));
                    itemsStack.Children.Add(box);
                }
                itemsBox.Child = itemsStack;
                panel.Children.Add(itemsBox);

                var cancel = MakeButton(i18n.T("dialog.cancel"), false);
                cancel.Click += delegate { window.Close(); };
                var confirm = MakeButton(i18n.T("restore.dialog.confirm"), true, 130);
                confirm.Click += delegate
                {
                    result.Confirmed = true;
                    result.UseOptionalSnapshot = optionalSnapshotBox != null && optionalSnapshotBox.IsChecked == true;
                    foreach (var pair in boxes)
                    {
                        if (pair.Key.IsChecked == true) result.SelectedPaths.Add(pair.Value);
                    }
                    window.Close();
                };
                SetContent(window, panel, MakeFooter(cancel, confirm));
            }
            else
            {
                var cancel = MakeButton(i18n.T("dialog.cancel"), false);
                cancel.Click += delegate { window.Close(); };
                var confirm = MakeButton(i18n.T("restore.dialog.confirm"), true, 130);
                confirm.Click += delegate
                {
                    result.Confirmed = true;
                    result.UseOptionalSnapshot = optionalSnapshotBox != null && optionalSnapshotBox.IsChecked == true;
                    window.Close();
                };
                SetContent(window, panel, MakeFooter(cancel, confirm));
            }
            window.ShowDialog();
            return result;
        }

        // ------------------------------------------------------------------ results

        static Border StatusBadge(bool success, bool skipped)
        {
            var badge = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            if (!success)
            {
                badge.SetResourceReference(Border.BackgroundProperty, "ThemeDangerBg");
            }
            else if (skipped)
            {
                badge.SetResourceReference(Border.BackgroundProperty, "ThemeSubtle");
                badge.SetResourceReference(Border.BorderBrushProperty, "ThemeBorder");
                badge.BorderThickness = new Thickness(1);
            }
            else
            {
                badge.SetResourceReference(Border.BackgroundProperty, "ThemeSuccessBg");
            }
            var glyph = new System.Windows.Shapes.Path
            {
                Width = 16,
                Height = 16,
                Stretch = Stretch.None,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                StrokeThickness = 1.25,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Data = !success ? UiAttach.CloseGlyph : skipped ? UiAttach.DashGlyph : UiAttach.CheckGlyph
            };
            glyph.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, !success ? "ThemeDanger" : skipped ? "ThemeMuted" : "ThemeSuccess");
            badge.Child = glyph;
            return badge;
        }

        static FrameworkElement BuildResultPathLine(ResultRow row, bool failed, Thickness margin)
        {
            var line = new DockPanel { VerticalAlignment = VerticalAlignment.Top, Margin = margin };
            if (!string.IsNullOrEmpty(row.PathLabel))
            {
                var label = new TextBlock { Text = row.PathLabel, FontSize = 11.5, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Top };
                label.SetResourceReference(TextBlock.ForegroundProperty, failed ? "ThemeMuted" : "ThemeSuccess");
                DockPanel.SetDock(label, Dock.Left);
                line.Children.Add(label);
            }
            var display = row.Path;
            var trimmed = display.TrimEnd('\\', '/');
            var cut = trimmed.LastIndexOfAny(new[] { '\\', '/' });
            var dirPart = cut >= 0 ? display.Substring(0, cut + 1) : "";
            var namePart = cut >= 0 ? display.Substring(cut + 1) : display;
            var text = new TextBlock
            {
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Top,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                ToolTip = string.IsNullOrEmpty(row.FullPath) ? row.Path : row.FullPath
            };
            var dirRun = new Run(dirPart);
            dirRun.SetResourceReference(TextElement.ForegroundProperty, "ThemeMuted");
            var nameRun = new Run(namePart);
            nameRun.SetResourceReference(TextElement.ForegroundProperty, "ThemeInk");
            text.Inlines.Add(dirRun);
            text.Inlines.Add(nameRun);
            line.Children.Add(text);
            return line;
        }

        static Border BuildResultCard(ResultRow row)
        {
            var failed = !row.Success;
            var hasBody = !string.IsNullOrEmpty(row.Detail) || !string.IsNullOrEmpty(row.Path);
            var foldable = row.Foldable && hasBody;
            var bodyVisible = !row.Foldable || failed || !hasBody;

            var card = new Border { Margin = new Thickness(0, 0, 0, 8) };
            card.SetResourceReference(FrameworkElement.StyleProperty, "CardStyle");
            card.Padding = new Thickness(0);
            var stack = new StackPanel();

            var header = new Border { Background = Brushes.Transparent, Padding = new Thickness(16, 10, 16, 10) };
            if (foldable) header.Cursor = Cursors.Hand;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var badge = StatusBadge(row.Success, row.Skipped);
            badge.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(badge, 0);
            grid.Children.Add(badge);

            var title = new TextBlock { Text = row.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            title.SetResourceReference(TextBlock.ForegroundProperty, "ThemeInk");
            Grid.SetColumn(title, 1);
            grid.Children.Add(title);

            if (!string.IsNullOrEmpty(row.Tag))
            {
                var tag = new TextBlock { Text = row.Tag, FontSize = 11.5, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                tag.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
                Grid.SetColumn(tag, 2);
                grid.Children.Add(tag);
            }

            if (!string.IsNullOrEmpty(row.Status))
            {
                var status = new TextBlock { Text = row.Status, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
                status.SetResourceReference(TextBlock.ForegroundProperty, failed ? "ThemeDanger" : row.Skipped ? "ThemeMuted" : "ThemeSuccess");
                Grid.SetColumn(status, 4);
                grid.Children.Add(status);
            }

            System.Windows.Shapes.Path chevron = null;
            if (foldable)
            {
                chevron = new System.Windows.Shapes.Path
                {
                    Width = 16,
                    Height = 16,
                    Stretch = Stretch.None,
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    StrokeThickness = 1.25,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round,
                    Data = bodyVisible ? UiAttach.ChevronUpGlyph : UiAttach.ChevronDownGlyph
                };
                chevron.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "ThemeMuted");
                Grid.SetColumn(chevron, 5);
                grid.Children.Add(chevron);
            }

            header.Child = grid;
            stack.Children.Add(header);

            if (hasBody)
            {
                var body = new StackPanel { Margin = new Thickness(42, 0, 16, 12), Visibility = bodyVisible ? Visibility.Visible : Visibility.Collapsed };
                if (!string.IsNullOrEmpty(row.Detail))
                {
                    var detail = new TextBlock { Text = row.Detail, FontSize = 12, TextWrapping = TextWrapping.Wrap, LineHeight = 18 };
                    detail.SetResourceReference(TextBlock.ForegroundProperty, failed ? "ThemeWarning" : "ThemeMuted");
                    body.Children.Add(detail);
                }
                if (!string.IsNullOrEmpty(row.Path))
                {
                    body.Children.Add(BuildResultPathLine(row, failed, new Thickness(0, string.IsNullOrEmpty(row.Detail) ? 0 : 3, 0, 0)));
                }
                stack.Children.Add(body);
                if (foldable)
                {
                    header.MouseLeftButtonUp += delegate
                    {
                        var open = body.Visibility != Visibility.Visible;
                        body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                        chevron.Data = open ? UiAttach.ChevronUpGlyph : UiAttach.ChevronDownGlyph;
                    };
                }
            }

            card.Child = stack;
            return card;
        }

        public static void ShowResultsDialog(Window owner, string title, string heading, string headingFailure, List<ResultRow> rows, I18n i18n)
        {
            var window = CreateWindow(owner, title, 660);
            var panel = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };

            var anyFailure = false;
            foreach (var row in rows) if (!row.Success) anyFailure = true;

            var summary = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            summary.Children.Add(StatusBadge(!anyFailure, false));
            var headingBlock = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            var headRun = new Run(heading ?? "");
            headRun.SetResourceReference(TextElement.ForegroundProperty, "ThemeInk");
            headingBlock.Inlines.Add(headRun);
            if (!string.IsNullOrEmpty(headingFailure))
            {
                var failRun = new Run(headingFailure);
                failRun.SetResourceReference(TextElement.ForegroundProperty, "ThemeDanger");
                headingBlock.Inlines.Add(failRun);
            }
            summary.Children.Add(headingBlock);
            panel.Children.Add(summary);

            foreach (var row in rows) panel.Children.Add(BuildResultCard(row));

            var ok = MakeButton(i18n.T("dialog.ok"), true);
            ok.Click += delegate { window.Close(); };
            SetContent(window, panel, MakeFooter(ok));
            window.ShowDialog();
        }
    }
}
