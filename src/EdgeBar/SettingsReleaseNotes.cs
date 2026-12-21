using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using EdgeBar.Core;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private Window? _notesDialog;

    internal async Task ShowReleaseNotesAsync()
    {
        const int aboutPage = 7;
        int generation = ++_updateOpenGeneration;
        ShowPage(aboutPage);
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        if (generation != _updateOpenGeneration || !IsLoaded || !IsVisible || _app.Exiting) return;
        ShowReleaseNotes();
    }

    private void ShowReleaseNotes()
    {
        if (_notesDialog is not null || _updateDialog is not null || !IsVisible) return;
        var updates = _app.Updates;
        string? updatedFrom = updates.UpdatedFrom;
        var dialog = new Window { Title = Loc.S("settingsreleasenotes.what_s_new_in_edgebar"), Owner = this, Width = 560, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = SettingsFont(UiFontRole.Panel),
            Background = UI.Brush(Surface), Foreground = UI.Brush(TextPrimary) };
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/EdgeBar;component/SettingsResources.xaml", UriKind.Relative) });
        _palette.Apply(dialog.Resources); Native.SettingsChrome.Apply(dialog); dialog.ResizeMode = ResizeMode.NoResize;
        dialog.SourceInitialized += (_, _) => Native.SettingsChrome.SetTheme(dialog, _palette.Dark);
        var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 24) };
        var title = TextLine(Loc.S("settingsreleasenotes.what_s_new"), 21, TextPrimary, FontWeights.SemiBold); title.Margin = new Thickness(0, 0, 0, 16); panel.Children.Add(title);

        var list = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
        var entries = ReleaseHistory.Shown(ReleaseHistory.Bundled, updates.CurrentVersion, updates.Beta);
        foreach (var entry in entries)
        {
            if (list.Children.Count > 0) list.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider), Margin = new Thickness(0, 18, 0, 18) });
            list.Children.Add(ReleaseSection(entry, ReleaseHistory.IsNew(entry.Version, updatedFrom, updates.CurrentVersion)));
        }
        if (entries.Count == 0) list.Children.Add(TextLine(Loc.S("settingsreleasenotes.this_version_has_no_release_notes"), 12, TextSecondary));
        var scroll = new ScrollViewer { Content = list, MaxHeight = 480, Style = (Style)FindResource("SettingsScrollViewer") };
        AutomationProperties.SetName(scroll, Loc.S("settingsreleasenotes.what_s_new"));
        panel.Children.Add(scroll);

        var close = ActionButton(Loc.S("common.close"), dialog.Close); close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Margin = new Thickness(0, 18, 0, 0); close.IsCancel = true; panel.Children.Add(close);
        void Theme()
        {
            _palette.Apply(dialog.Resources); dialog.Background = UI.Brush(Surface); dialog.Foreground = UI.Brush(TextPrimary);
            Native.SettingsChrome.SetTheme(dialog, _palette.Dark);
        }
        PaletteChanged += Theme;
        dialog.Closed += (_, _) => { PaletteChanged -= Theme; _notesDialog = null; };
        var frame = new Border { BorderThickness = new Thickness(1), Child = panel };
        frame.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");
        frame.SetResourceReference(Border.BackgroundProperty, "SettingsSurface"); dialog.Content = frame;
        _notesDialog = dialog; updates.MarkNotesSeen(); dialog.ShowModal();
    }

    private StackPanel ReleaseSection(ReleaseEntry entry, bool fresh)
    {
        var section = new StackPanel();
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        header.Children.Add(TextLine(entry.Version, 15, TextPrimary, FontWeights.SemiBold));
        if (fresh)
        {
            var badge = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 2, 5, 2), Margin = new Thickness(9, 0, 0, 0),
                Background = UI.Brush(Inset), VerticalAlignment = VerticalAlignment.Center, Child = TextLine(Loc.S("settingsreleasenotes.just_updated"), 9, _palette.Accent, FontWeights.Medium) };
            header.Children.Add(badge);
        }
        section.Children.Add(header);
        var body = new StackPanel { Margin = new Thickness(0, 8, 0, 0) }; FillNotes(body, entry.Notes.For(Loc.Language)); section.Children.Add(body);
        return section;
    }

    private void FillNotes(Panel target, string text)
    {
        target.Children.Clear();
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            var content = line.TrimStart();
            if (content.Length == 0) continue;
            if (content.StartsWith("- ", StringComparison.Ordinal) || content.StartsWith("* ", StringComparison.Ordinal))
            {
                int level = (line.Length - content.Length) / 2;
                var item = new Grid { Margin = new Thickness(level * 14, 3, 0, 0) };
                item.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) }); item.ColumnDefinitions.Add(new ColumnDefinition());
                item.Children.Add(TextLine(level == 0 ? "•" : "◦", 12, TextSecondary));
                var words = Inline(content[2..].Trim(), 12, TextSecondary); words.LineHeight = 18;
                Grid.SetColumn(words, 1); item.Children.Add(words);
                target.Children.Add(item);
            }
            else
            {
                var heading = Inline(content.TrimStart('#').Trim(), 12.5, TextPrimary, FontWeights.SemiBold);
                heading.Margin = new Thickness(0, target.Children.Count == 0 ? 0 : 12, 0, 2); target.Children.Add(heading);
            }
        }
        if (target.Children.Count > 0) target.Children[0].SetValue(MarginProperty, ((FrameworkElement)target.Children[0]).Margin with { Top = 0 });
    }

    private TextBlock Inline(string text, double size, string color, FontWeight? weight = null)
    {
        var block = TextLine("", size, color, weight); block.TextWrapping = TextWrapping.Wrap;
        var parts = text.Split("**");
        for (int i = 0; i < parts.Length; i++)
        {
            bool bold = i % 2 == 1 && i < parts.Length - 1;
            string part = i % 2 == 1 && !bold ? "**" + parts[i] : parts[i];
            if (part.Length > 0) block.Inlines.Add(new System.Windows.Documents.Run(part) { FontWeight = bold ? FontWeights.SemiBold : block.FontWeight });
        }
        return block;
    }
}
