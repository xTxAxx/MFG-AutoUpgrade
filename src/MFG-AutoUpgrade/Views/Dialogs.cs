using System;
using System.Collections.Generic;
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

    public class ResultRow
    {
        public string Label = "";
        public bool Success;
        public bool Skipped;
        public string Text = "";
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
        public static void ShowSections(Window owner, string title, string intro, string[] headings, string[] bodies)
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

        public static ConflictDialogResult ShowConflictDialog(Window owner, InstallPlan plan, I18n i18n)
        {
            var window = CreateWindow(owner, i18n.T("dialog.conflict.title"), 680);
            var panel = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
            panel.Children.Add(Label(i18n.T("dialog.conflict.intro"), "BodyText", new Thickness(0, 0, 0, 12)));

            var optionalBoxes = new List<KeyValuePair<CheckBox, string>>();
            var optionalConflicts = new List<ConflictItem>();
            var seenOptional = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var requiredPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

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
                if (!hasRequiredConflict) continue;

                var card = new Border { Margin = new Thickness(0, 0, 0, 10) };
                card.SetResourceReference(FrameworkElement.StyleProperty, "CardStyle");
                var stack = new StackPanel();
                stack.Children.Add(Label(i18n.T("component." + comp.ComponentKey) + "  ->  " + comp.Tag, "RowTitleText"));
                var targetText = comp.Conflicts[0].Kind == "replace-binary" ? comp.Conflicts[0].Path : comp.TargetPath;
                stack.Children.Add(Label(targetText, "MonoText", new Thickness(0, 4, 0, 6)));
                foreach (var conflict in comp.Conflicts)
                {
                    if (conflict.Optional) continue;
                    requiredPaths.Add(conflict.Path);
                    string line;
                    if (conflict.Kind == "replace-binary")
                    {
                        var existing = string.IsNullOrEmpty(comp.ExistingVersion) ? i18n.T("version.unknown") : comp.ExistingVersion;
                        line = i18n.T("dialog.conflict.replaceBinary", existing, comp.Tag);
                    }
                    else if (conflict.Kind == "old-provider")
                    {
                        line = i18n.T("dialog.conflict.oldProvider", conflict.Path, string.IsNullOrEmpty(conflict.ExistingVersion) ? i18n.T("version.unknown") : conflict.ExistingVersion);
                    }
                    else
                    {
                        var existing = conflict.ExistingManual ? i18n.T("version.manual") : conflict.ExistingVersion;
                        line = i18n.T("dialog.conflict.oldAsi", conflict.Path, existing);
                    }
                    stack.Children.Add(Label(line, "CaptionText", new Thickness(0, 2, 0, 2)));
                }
                if (comp.ComponentKey == ComponentKeys.OptiCompanion)
                {
                    var warn = Label(i18n.T("companion.replaceWarning"), "CaptionText", new Thickness(0, 6, 0, 0));
                    warn.SetResourceReference(TextBlock.ForegroundProperty, "ThemeWarning");
                    stack.Children.Add(warn);
                }
                card.Child = stack;
                panel.Children.Add(card);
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
                var updateIniRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 4) };
                updateIniToggle = new CheckBox
                {
                    IsChecked = false,
                    Style = Application.Current != null ? Application.Current.TryFindResource("ToggleSwitch") as Style : null,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center
                };
                updateIniRow.Children.Add(updateIniToggle);
                var updateIniLabel = Label(i18n.T("dialog.conflict.updateIni"), "BodyText");
                updateIniLabel.VerticalAlignment = VerticalAlignment.Center;
                updateIniRow.Children.Add(updateIniLabel);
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

        // ------------------------------------------------------------------ restore confirm

        public static RestoreDialogResult ShowRestoreDialog(Window owner, RestorePlan plan, I18n i18n)
        {
            var result = new RestoreDialogResult();
            var window = CreateWindow(owner, i18n.T("restore.dialog.title"), 700);
            var panel = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };

            var binaryBox = new Border { Margin = new Thickness(0, 0, 0, 10) };
            binaryBox.SetResourceReference(FrameworkElement.StyleProperty, "CardStyle");
            var binaryStack = new StackPanel();
            var heading = Label(i18n.T("restore.dialog.binaryHeading"), "RowTitleText", new Thickness(0, 0, 0, 6));
            binaryStack.Children.Add(heading);
            binaryStack.Children.Add(Label(i18n.T(plan.BinaryMessageKey), "BodyText", new Thickness(0, 0, 0, 4)));
            if (!string.IsNullOrEmpty(plan.TargetBinaryPath))
                binaryStack.Children.Add(Label(i18n.T("restore.dialog.target", plan.TargetBinaryPath), "MonoText", new Thickness(0, 2, 0, 0)));
            if (!string.IsNullOrEmpty(plan.BinarySourcePath) && (plan.BinaryAction == "restore-snapshot" || plan.BinaryAction == "copy-from-redotter"))
                binaryStack.Children.Add(Label(i18n.T("restore.dialog.source", plan.BinarySourcePath), "MonoText", new Thickness(0, 2, 0, 0)));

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
                itemsStack.Children.Add(Label(i18n.T("restore.dialog.itemsHeading"), "RowTitleText", new Thickness(0, 0, 0, 6)));
                var boxes = new List<KeyValuePair<CheckBox, string>>();
                foreach (var item in plan.Items)
                {
                    string line;
                    if (item.Kind == "mfg-asi") line = i18n.T("restore.item.mfgAsi", item.Path, item.Version);
                    else if (item.Kind == "mfg-asi-manual") line = i18n.T("restore.item.mfgAsiManual", item.Path);
                    else if (item.Kind == "provider") line = i18n.T("restore.item.provider", item.Path, item.Version);
                    else line = i18n.T("restore.item.manualProvider", item.Path);
                    var box = new CheckBox { IsChecked = true, Content = line, Margin = new Thickness(0, 2, 0, 2) };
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

        public static void ShowResultsDialog(Window owner, string title, string heading, List<ResultRow> rows, I18n i18n)
        {
            var window = CreateWindow(owner, title, 660);
            var panel = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
            panel.Children.Add(Label(heading, "BodyText", new Thickness(0, 0, 0, 10)));
            foreach (var row in rows)
            {
                var card = new Border { Margin = new Thickness(0, 0, 0, 8) };
                card.SetResourceReference(FrameworkElement.StyleProperty, "CardStyle");
                card.Padding = new Thickness(12, 10, 12, 10);
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 10, 0) };
                string colorKey = row.Success ? "ThemeSuccess" : "ThemeDanger";
                dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, colorKey);
                Grid.SetColumn(dot, 0);
                grid.Children.Add(dot);
                var stack = new StackPanel();
                stack.Children.Add(Label(row.Label, "RowTitleText"));
                if (!string.IsNullOrEmpty(row.Text))
                    stack.Children.Add(Label(row.Text, "CaptionText", new Thickness(0, 3, 0, 0)));
                Grid.SetColumn(stack, 1);
                grid.Children.Add(stack);
                card.Child = grid;
                panel.Children.Add(card);
            }
            var ok = MakeButton(i18n.T("dialog.ok"), true);
            ok.Click += delegate { window.Close(); };
            SetContent(window, panel, MakeFooter(ok));
            window.ShowDialog();
        }
    }
}
