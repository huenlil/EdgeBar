using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using EdgeBar.Core;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private Border? _updateBadge;
    private UpdateView? _aboutUpdateView;
    private Window? _updateDialog;
    private int _updateOpenGeneration;

    internal async Task CheckUpdatesOnOpenAsync()
    {
        int generation = ++_updateOpenGeneration;
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        if (!IsLoaded || !IsVisible) return;
        await _app.Updates.CheckAsync(false, _app.Lifetime.Token);
        if (generation != _updateOpenGeneration || _app.Exiting || _updateDialog is not null) return;
        if (_app.Updates.ShouldPrompt(IsLoaded && IsVisible && WindowState != WindowState.Minimized, IsActive)) ShowUpdateDialog();
    }

    internal async Task ShowUpdateNoticeAsync()
    {
        const int aboutPage = 7;
        int generation = ++_updateOpenGeneration;
        ShowPage(aboutPage);
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        if (!IsLoaded || !IsVisible) return;
        if (!_app.Updates.HasUpdate) await _app.Updates.CheckAsync(true, _app.Lifetime.Token);
        if (generation != _updateOpenGeneration || _app.Exiting || _updateDialog is not null) return;
        ShowUpdateDialog();
    }

    private void UpdatesChanged()
    {
        if (Dispatcher.HasShutdownStarted) return;
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(UpdatesChanged); return; }
        if (_updateBadge is not null) _updateBadge.Visibility = _app.Updates.HasUpdate ? Visibility.Visible : Visibility.Collapsed;
        _aboutUpdateView?.Refresh();
    }

    private Border UpdateBadge()
    {
        var badge = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 2, 5, 2), Margin = new Thickness(9, 0, 0, 0),
            Background = UI.Brush(Inset), VerticalAlignment = VerticalAlignment.Center, Visibility = _app.Updates.HasUpdate ? Visibility.Visible : Visibility.Collapsed,
            Child = TextLine(Loc.S("settingsupdates.new"), 9, _palette.Accent, FontWeights.Medium) };
        AutomationProperties.SetName(badge, Loc.S("settingsupdates.a_new_version_is_available")); return badge;
    }

    internal void ShowUpdateDialog()
    {
        if (_updateDialog is not null || !_app.Updates.HasUpdate || !IsVisible) return;
        var dialog = new Window { Title = Loc.S("settingsupdates.edgebar_update"), Owner = this, Width = 510, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = SettingsFont(UiFontRole.Panel),
            Background = UI.Brush(Surface), Foreground = UI.Brush(TextPrimary) };
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/EdgeBar;component/SettingsResources.xaml", UriKind.Relative) });
        _palette.Apply(dialog.Resources); Native.SettingsChrome.Apply(dialog); dialog.ResizeMode = ResizeMode.NoResize;
        dialog.SourceInitialized += (_, _) => Native.SettingsChrome.SetTheme(dialog, _palette.Dark);
        var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 24) };
        var title = TextLine(Loc.S("settingsupdates.software_update"), 21, TextPrimary, FontWeights.SemiBold); title.Margin = new Thickness(0, 0, 0, 22); panel.Children.Add(title);
        var view = CreateUpdateView(false); panel.Children.Add(view.Root);
        var close = ActionButton(Loc.S("settingsdata.later"), dialog.Close); close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Margin = new Thickness(0, 18, 0, 0); close.IsCancel = true; panel.Children.Add(close);
        void Refresh() { if (!dialog.Dispatcher.HasShutdownStarted) dialog.Dispatcher.InvokeAsync(view.Refresh); }
        void Theme()
        {
            _palette.Apply(dialog.Resources); dialog.Background = UI.Brush(Surface); dialog.Foreground = UI.Brush(TextPrimary);
            Native.SettingsChrome.SetTheme(dialog, _palette.Dark);
        }
        _app.Updates.Changed += Refresh; PaletteChanged += Theme;
        dialog.Closed += (_, _) => { _app.Updates.Changed -= Refresh; PaletteChanged -= Theme; _updateDialog = null; };
        var frame = new Border { BorderThickness = new Thickness(1), Child = panel };
        frame.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");
        frame.SetResourceReference(Border.BackgroundProperty, "SettingsSurface"); dialog.Content = frame;
        _updateDialog = dialog; _app.Updates.MarkPromptShown(); dialog.ShowModal();
    }

    private sealed record UpdateView(FrameworkElement Root, Action Refresh);
    private UpdateView CreateUpdateView(bool inline)
    {
        var updates = _app.Updates;
        var title = TextLine("", inline ? 13 : 15, TextPrimary, FontWeights.SemiBold);
        AutomationProperties.SetLiveSetting(title, AutomationLiveSetting.Polite);
        var detail = TextLine("", 12, TextSecondary); detail.TextWrapping = TextWrapping.Wrap; detail.Margin = new Thickness(0, inline ? 3 : 7, 0, 0);
        var notes = new StackPanel { Margin = new Thickness(0, 0, 10, 0) }; string? notesText = null;
        var noteScroll = new ScrollViewer { Content = notes, MaxHeight = 170, Margin = inline ? new Thickness(0, 2, 0, 16) : new Thickness(0, 16, 0, 0), Style = (Style)FindResource("SettingsScrollViewer") };
        var progress = new ProgressBar { Minimum = 0, Maximum = 100, Height = 5, Margin = inline ? new Thickness(0, 2, 0, 16) : new Thickness(0, 18, 0, 0), Style = (Style)FindResource("SettingsUpdateProgress") };
        AutomationProperties.SetName(progress, Loc.S("settingsupdates.update_download_progress"));
        var error = TextLine("", 12, _palette.Dark ? "#F0A6AA" : "#B12E3A"); error.Margin = inline ? new Thickness(0, 0, 0, 14) : new Thickness(0, 12, 0, 0); error.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Assertive);
        var primary = ActionButton(Loc.S("settingsupdates.download_update"), () =>
        {
            if (updates.Stage == AppUpdateStage.Ready) _app.InstallUpdate();
            else if (updates.CanInstall) _ = updates.DownloadAsync(_app.Lifetime.Token);
            else UI.OpenUrl(Updates.GitHubUpdates.RepositoryUrl + "/releases/latest");
        }, true);
        var check = ActionButton(Loc.S("settingsupdates.check_for_updates"), () => { _ = updates.CheckAsync(true, _app.Lifetime.Token); });
        var skip = ActionButton(Loc.S("settingsupdates.skip_this_version"), updates.SkipVersion);
        var cancel = ActionButton(Loc.S("settingsupdates.cancel_download"), updates.CancelDownload);
        check.Style = cancel.Style = skip.Style = (Style)FindResource("SettingsOutlineButton");
        foreach (var button in new[] { primary, check, cancel, skip }) { button.Padding = new Thickness(14, 6, 14, 6); button.MinWidth = 96; }
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        FrameworkElement root;
        if (inline)
        {
            var header = new Grid { MinHeight = 44 };
            header.ColumnDefinitions.Add(new ColumnDefinition()); header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 10, 16, 10) };
            labels.Children.Add(title); labels.Children.Add(detail); header.Children.Add(labels);
            primary.Margin = new Thickness(8, 0, 0, 0); skip.Margin = new Thickness(0, 0, 8, 0); actions.Children.Add(skip); actions.Children.Add(check); actions.Children.Add(cancel); actions.Children.Add(primary);
            actions.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(actions, 1); header.Children.Add(actions);
            var panel = new StackPanel(); panel.Children.Add(header); panel.Children.Add(progress); panel.Children.Add(error); panel.Children.Add(noteScroll);
            panel.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            panel.Children.Add(Toggle(Loc.S("settingsupdates.check_for_updates_automatically"), updates.AutoCheck, value => updates.AutoCheck = value));
            panel.Children.Add(Toggle(Loc.S("settingsupdates.receive_beta_updates"), updates.Beta, value =>
            {
                updates.Beta = value;
                if (value) _ = updates.CheckAsync(true, _app.Lifetime.Token);
            }, help: Loc.S("settingsupdates.receives_beta_updates_as_well_as")));
            root = panel;
        }
        else
        {
            var content = new StackPanel { Margin = new Thickness(20, 18, 20, 18) };
            content.Children.Add(title); content.Children.Add(detail); content.Children.Add(noteScroll); content.Children.Add(progress); content.Children.Add(error);
            actions.Margin = new Thickness(0, 18, 0, 0); content.Children.Add(actions);
            primary.MinWidth = 112; primary.Margin = new Thickness(0, 0, 8, 0); actions.Children.Add(primary); actions.Children.Add(check); actions.Children.Add(cancel);
            skip.Margin = new Thickness(8, 0, 0, 0); actions.Children.Add(skip);
            var card = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Child = content };
            card.SetResourceReference(Border.BackgroundProperty, "SettingsInput"); card.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");
            root = card;
        }
        void Refresh()
        {
            var stage = updates.Stage; var release = updates.Release;
            title.Text = stage switch
            {
                AppUpdateStage.Checking => Loc.S("settingsupdates.checking_for_updates"), AppUpdateStage.Downloading => Loc.T($"正在下载 {release?.Version}", $"Downloading {release?.Version}"),
                AppUpdateStage.Ready => Loc.S("settingsupdates.the_update_is_ready"), AppUpdateStage.Installing => Loc.S("settingsupdates.installing_the_update"),
                _ when release is not null => Loc.S("settingsupdates.version_is_available", release.Version),
                _ when updates.LastChecked is not null && updates.Error is null && updates.NoticeVersion is null => Loc.S("settingsupdates.edgebar_is_up_to_date"), _ => Loc.S("settingsupdates.keep_edgebar_up_to_date")
            };
            detail.Text = stage switch
            {
                AppUpdateStage.Downloading => Loc.S("settingsupdates.when_the_download_finishes_edgebar_can", updates.Progress),
                AppUpdateStage.Ready => Loc.T($"{updates.CurrentVersion} → {release?.Version} · 重启后生效，现有设置将保留。", $"{updates.CurrentVersion} → {release?.Version} · Takes effect after a restart. Your settings are kept."),
                AppUpdateStage.Installing => Loc.S("settingsupdates.edgebar_is_closing_and_will_open"),
                _ when release is not null && updates.IsSkipped(release.Version) => Loc.S("settingsupdates.this_version_is_skipped_and_will"),
                _ when release is not null && !updates.CanInstall => Loc.S("settingsupdates.this_copy_did_not_come_from"),
                _ when release is not null => Loc.S("settingsupdates.about_mb", updates.CurrentVersion, release.Version, release.Size / 1048576d),
                _ when updates.LastChecked is { } time => Loc.S("settingsupdates.last_checked") + time.ToLocalTime().ToString("MM-dd HH:mm"),
                _ => updates.AutoCheck ? Loc.S("settingsupdates.edgebar_checks_for_a_new_version")
                    : Loc.S("settingsupdates.automatic_update_checks_are_off_you")
            };
            var text = release?.Notes.For(Loc.Language) ?? "";
            if (text != notesText) { notesText = text; FillNotes(notes, text); }
            noteScroll.Visibility = text.Length > 0 && stage is not AppUpdateStage.Checking ? Visibility.Visible : Visibility.Collapsed;
            progress.Value = updates.Progress; progress.Visibility = stage == AppUpdateStage.Downloading ? Visibility.Visible : Visibility.Collapsed;
            error.Text = updates.Error ?? ""; error.Visibility = updates.Error is null ? Visibility.Collapsed : Visibility.Visible;
            primary.Content = stage == AppUpdateStage.Ready ? Loc.S("settingsupdates.install_and_restart") : updates.CanInstall ? Loc.S("settingsupdates.download_update") : Loc.S("settingsupdates.open_download_page");
            primary.Visibility = release is not null && stage != AppUpdateStage.Downloading ? Visibility.Visible : Visibility.Collapsed; primary.IsEnabled = !updates.IsBusy;
            check.IsEnabled = !updates.IsBusy; check.Visibility = stage is AppUpdateStage.Downloading or AppUpdateStage.Ready or AppUpdateStage.Installing ? Visibility.Collapsed : Visibility.Visible;
            check.Style = (Style)FindResource(inline && release is null ? "SettingsPrimaryButton" : "SettingsOutlineButton");
            cancel.Visibility = stage == AppUpdateStage.Downloading ? Visibility.Visible : Visibility.Collapsed;
            skip.Visibility = release is not null && stage == AppUpdateStage.Available && !updates.IsSkipped(release.Version) ? Visibility.Visible : Visibility.Collapsed;
            skip.IsEnabled = !updates.IsBusy;
            AutomationProperties.SetName(primary, primary.Content.ToString());
        }
        Refresh(); return new UpdateView(root, Refresh);
    }
}
