using System.IO;
using Path = System.Windows.Shapes.Path;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;
using EdgeBar.Core;
using EdgeBar.Core.Mail;
using EdgeBar.Core.Notices;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    internal const int MailSettingsPage = 22;
    private readonly List<Action> _mailRows = [];
    private readonly HashSet<Guid> _mailOpen = [];

    private sealed record MailDialogShell(Window Window, DockPanel Heading, StackPanel Body);

    private enum MailDot { Good, Waiting, Caution, Problem }

    private void MailSettings()
    {
        _mailRows.Clear();
        _noticeSourceRows.Clear();
        var intro = TextLine(Loc.S("settingsmail.once_a_mailbox_is_connected_its"), 12.5, TextSecondary);
        intro.TextWrapping = TextWrapping.Wrap; intro.Margin = new Thickness(0, 0, 0, 24);
        intro.Inlines.Add(new Run(" "));
        intro.Inlines.Add(InlineLink(Loc.S("settingsagents.how_it_works"), Updates.GitHubUpdates.RepositoryUrl + Loc.S("settingsmail.blob_main_docs_en_us_mail")));
        _content.Children.Add(intro);
        NoticesOffRow();

        string title = Loc.S("settingsmail.connected_mailboxes");
        string Help() => Loc.S("settingsmail.only_mail_new_to_the_inbox");
        if (S.MailAccounts.Count == 0)
        {
            SectionTitle(title, help: Help);
            Group(MailEmpty());
        }
        else
        {
            SectionTitle(title, MailAddButton(), Help);
            var rows = new List<FrameworkElement> { MailColumns() };
            foreach (var account in S.MailAccounts) rows.Add(MailRow(account));
            Group([.. rows]);
        }

        SectionTitle(Loc.S("settingsmail.verification_codes"));
        var hide = Toggle(Loc.S("settingsmail.hide_verification_codes"), S.NoticeCodes, value => Change(s => s.NoticeCodes = value, PanelRefresh.Notices),
            help: Loc.S("settingsmail.hides_a_recognized_code_with_dots"));
        hide.IsEnabled = S.NoticeCodeCopy;
        Group(Toggle(Loc.S("settingsmail.recognize_verification_codes"), S.NoticeCodeCopy, value => { Change(s => s.NoticeCodeCopy = value, PanelRefresh.Notices); hide.IsEnabled = value; },
                help: Loc.S("settingsmail.recognizes_a_verification_code_in_mail")),
            hide);

        var watcher = new Border();
        Action refresh = () => { foreach (var row in _mailRows.ToList()) row(); };
        watcher.Loaded += (_, _) => { _app.Mail.Changed += refresh; if (_app.Notices is { } center) center.Changed += refresh; };
        watcher.Unloaded += (_, _) => { _app.Mail.Changed -= refresh; if (_app.Notices is { } center) center.Changed -= refresh; };
        Target.Children.Add(watcher);
    }

    private FrameworkElement MailEmpty()
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(16, 34, 16, 38) };
        var icons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 16) };
        foreach (var id in new[] { MailProviders.Gmail, MailProviders.Outlook, MailProviders.ICloud, MailProviders.Yahoo, MailProviders.Fastmail })
        {
            var icon = MailIcon(MailProviders.Find(id), 28); icon.Margin = new Thickness(4, 0, 4, 0);
            icons.Children.Add(icon);
        }
        panel.Children.Add(icons);
        var heading = TextLine(Loc.S("settingsmail.no_mailbox_connected_yet"), 13, TextPrimary, FontWeights.SemiBold); heading.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Children.Add(heading);
        var note = TextLine(Loc.S("settingsmail.gmail_outlook_icloud_yahoo_and_other"), 12, TextSecondary);
        note.TextWrapping = TextWrapping.Wrap; note.TextAlignment = TextAlignment.Center; note.MaxWidth = 340; note.Margin = new Thickness(0, 6, 0, 0);
        panel.Children.Add(note);
        var add = ActionButton(Loc.S("settingsmail.add_mailbox"), () => ShowMailDialog(null), true);
        add.HorizontalAlignment = HorizontalAlignment.Center; add.MinWidth = 96; add.Padding = new Thickness(14, 6, 14, 6); add.Margin = new Thickness(0, 18, 0, 0);
        panel.Children.Add(add);
        return panel;
    }

    private Button MailAddButton()
    {
        var add = new Button { Style = (Style)FindResource("SettingsOutlineButton"), VerticalAlignment = VerticalAlignment.Center };
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(MailGlyph("M 6,2.5 V 9.5 M 2.5,6 H 9.5", 12, 12));
        content.Children.Add(new BrowserLabel { Text = Loc.S("settingsmail.add_mailbox"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) });
        add.Content = content;
        AutomationProperties.SetName(add, Loc.S("settingsmail.add_mailbox"));
        add.Click += (_, _) => ShowMailDialog(null);
        return add;
    }

    private Path MailGlyph(string data, double width, double height, double thickness = 1.4)
    {
        var path = Stroke(data, width, height, TextSecondary); path.StrokeThickness = thickness;
        path.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground")
        { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        return path;
    }

    private static Grid MailGrid()
    {
        var row = new Grid { MinHeight = 58, Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        return row;
    }

    private FrameworkElement MailColumns()
    {
        var row = MailGrid();
        row.MinHeight = 28;
        row.Children.Add(Heading(2, Loc.S("settingsmail.island"), () => Loc.S("settingsmail.when_off_new_mail_only_goes")));
        row.Children.Add(Heading(3, Loc.S("settingsmail.receive"), () => Loc.S("settingsmail.when_off_the_mailbox_is_disconnected")));
        return row;

        FrameworkElement Heading(int column, string title, Func<string> help)
        {
            var info = HelpIcon(title, help, 12);
            info.Margin = new Thickness(0, 0, -4, 0);
            var heading = new HelpHeading(TextLine(title, 11, TextTertiary), info) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(heading, column);
            return heading;
        }
    }

    private FrameworkElement MailIcon(MailProvider provider, double size)
    {
        if (MailIconImage(provider) is { } image)
        {
            var picture = new Image { Source = image, Width = size, Height = size, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            return picture;
        }
        var glyph = NoticeBadges.Glyph(NoticeGlyph.Mail, Math.Round(size * .62), (Color)ColorConverter.ConvertFromString(TextSecondary));
        glyph.HorizontalAlignment = HorizontalAlignment.Center; glyph.VerticalAlignment = VerticalAlignment.Center;
        var plate = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(Math.Round(size * .28)), Child = glyph };
        plate.SetResourceReference(Border.BackgroundProperty, "SettingsInset");
        return plate;
    }

    private static readonly Dictionary<string, ImageSource?> s_mailIcons = new(StringComparer.Ordinal);

    private static ImageSource? MailIconImage(MailProvider provider)
    {
        if (s_mailIcons.TryGetValue(provider.Id, out var known)) return known;
        ImageSource? image = null;
        if (MailProviders.IconRef(provider) is var reference && reference.StartsWith("brand:", StringComparison.Ordinal) && AppBrandIcons.Read(reference[6..]) is { } bytes)
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad; bitmap.StreamSource = new MemoryStream(bytes); bitmap.EndInit();
                bitmap.Freeze();
                image = bitmap;
            }
            catch (Exception ex) when (ex is NotSupportedException or IOException or FileFormatException or ArgumentException) { }
        return s_mailIcons[provider.Id] = image;
    }

    private static string MailService(MailProvider provider, MailAccount account)
        => provider.Id == MailProviders.Custom ? account.Host : provider.Name;

    private FrameworkElement MailIdentity(MailProvider provider, string address, string line)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); grid.ColumnDefinitions.Add(new ColumnDefinition());
        var icon = MailIcon(provider, 32); icon.Margin = new Thickness(0, 0, 10, 0); icon.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(icon);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = TextLine(address, 13, TextPrimary, FontWeights.SemiBold); title.TextTrimming = TextTrimming.CharacterEllipsis; title.ToolTip = address;
        var under = TextLine(line, 11.5, TextSecondary); under.TextTrimming = TextTrimming.CharacterEllipsis;
        names.Children.Add(title); names.Children.Add(under);
        Grid.SetColumn(names, 1); grid.Children.Add(names);
        return grid;
    }

    private (MailDot Dot, string Text, bool Refused) MailStateLine(MailAccount account)
    {
        if (!account.Enabled) return (MailDot.Waiting, Loc.S("settingsmail.receiving_is_off"), false);
        if (!S.NoticesEnabled) return (MailDot.Waiting, Loc.S("common.not_connected"), false);
        return _app.Mail.Status(account.Id) switch
        {
            { State: MailState.Watching } => (MailDot.Good, Loc.S("common.connected"), false),
            { State: MailState.Retrying } => (MailDot.Caution, Loc.S("settingsmail.connection_lost_trying_again_shortly"), false),
            { State: MailState.Refused } => (MailDot.Problem, Loc.S("settingsmail.sign_in_refused"), true),
            null => (MailDot.Problem, Loc.S("settingsmail.no_server_given"), true),
            _ => (MailDot.Waiting, Loc.S("settingsmail.connecting"), false)
        };
    }

    private DateTimeOffset? MailLastSeen(MailAccount account)
        => _app.Notices?.Hub.KnownApps.FirstOrDefault(app => app.Key == account.AppKey)?.LastSeen;

    private FrameworkElement MailRow(MailAccount account)
    {
        var provider = MailProviders.Find(account.Provider);
        string address = account.Address, source = MailProviders.SourceName(provider, address);
        var row = MailGrid();
        _noticeSourceRows[account.AppKey] = row;
        var icon = MailIcon(provider, 32); icon.Margin = new Thickness(0, 0, 12, 0); icon.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(icon);

        var title = account.Enabled ? TextLine(address, 13, TextPrimary, FontWeights.SemiBold) : TextLine(address, 13, TextSecondary);
        title.TextTrimming = TextTrimming.CharacterEllipsis; title.VerticalAlignment = VerticalAlignment.Center; title.ToolTip = address;
        var detail = MailDetails(account);
        Button? arrowButton = null;
        var arrow = ChevronButton(Loc.S("settingsmail.open") + address, () =>
        {
            bool open = _mailOpen.Add(account.Id) || !_mailOpen.Remove(account.Id);
            detail.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            PointArrow(arrowButton!, open);
        });
        arrowButton = arrow;
        arrow.Height = 22; arrow.Margin = new Thickness(2, 0, 0, 0);
        bool opened = _mailOpen.Contains(account.Id);
        PointArrow(arrow, opened); detail.Visibility = opened ? Visibility.Visible : Visibility.Collapsed;
        var heading = new DockPanel { LastChildFill = false };
        heading.Children.Add(title); heading.Children.Add(arrow);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 9, 12, 9) };
        labels.Children.Add(heading);
        labels.Children.Add(MailStatus(account, provider, out var readStatus));
        labels.SizeChanged += (_, e) => title.MaxWidth = Math.Max(0, e.NewSize.Width - 24);
        Grid.SetColumn(labels, 1); row.Children.Add(labels);

        var island = IslandSwitch(account.AppKey, source, S.NoticeRule(account.AppKey));
        island.IsEnabled = account.Enabled;
        AutomationProperties.SetName(island, address + " · " + Loc.S("settingsmail.on_the_island"));
        Grid.SetColumn(island, 2); row.Children.Add(island);
        var receive = NoticeToggle(address + " · " + Loc.S("settingsmail.receive"), account.Enabled, value =>
        {
            Change(s => { if (s.MailAccounts.FirstOrDefault(a => a.Id == account.Id) is { } saved) saved.Enabled = value; }, PanelRefresh.None);
            island.IsEnabled = value;
            title.SetResourceReference(TextBlock.ForegroundProperty, value ? "SettingsTextPrimary" : "SettingsTextSecondary");
            title.FontWeight = value ? FontWeights.SemiBold : FontWeights.Normal;
            readStatus();
        });
        CenterInColumn(receive);
        Grid.SetColumn(receive, 3); row.Children.Add(receive);
        var cross = RemoveButton(address, () =>
        {
            string secret = MailProviders.SecretName(provider);
            if (!Confirm(Loc.S("settingsmail.remove_this_mailbox"),
                Loc.Joined(Loc.T($"同时删除保存在本机的 {secret}。邮箱里的邮件不受影响。", $"This also deletes its {secret.ToLowerInvariant()} saved on this PC. The mail in the mailbox is not touched.")),
                Loc.S("common.remove"), subject: MailIdentity(provider, address, MailService(provider, account)))) return;
            Change(s => { s.MailAccounts.RemoveAll(a => a.Id == account.Id); s.NoticeApps.RemoveAll(rule => rule.Key == account.AppKey); });
            _mailOpen.Remove(account.Id);
            ShowPage(MailSettingsPage);
        });
        Grid.SetColumn(cross, 4); row.Children.Add(cross);

        _mailRows.Add(readStatus);
        var stack = new StackPanel();
        stack.Children.Add(row); stack.Children.Add(detail);
        return stack;
    }

    private FrameworkElement MailStatus(MailAccount account, MailProvider provider, out Action read)
    {
        var dot = new Ellipse { Width = 6, Height = 6 };
        var state = TextLine("", 11.5, TextSecondary);
        AutomationProperties.SetLiveSetting(state, AutomationLiveSetting.Polite);
        TextBlock Separator() { var dotText = TextLine("·", 11.5, TextTertiary); dotText.Margin = new Thickness(6, 0, 6, 0); return dotText; }
        var tailSeparator = Separator();
        var tail = TextLine("", 11.5, TextSecondary);
        var lastSeparator = Separator();
        var last = TextLine("", 11.5, TextSecondary);
        Button Link(string text, string name, Action act)
        {
            var link = ActionButton(text, act); link.Style = (Style)FindResource("SettingsLink"); link.FontSize = 11.5;
            link.Foreground = UI.Brush(_palette.Link); link.VerticalAlignment = VerticalAlignment.Top;
            AutomationProperties.SetName(link, text + " " + name);
            return link;
        }
        var againSeparator = Separator();
        var again = Link(provider.SignIn == MailSignIn.Microsoft ? Loc.S("settingsmail.sign_in_again") : Loc.S("settingsmail.enter_again"), account.Address, () => ShowMailDialog(account));
        var retrySeparator = Separator();
        var retry = Link(Loc.S("common.retry"), account.Address, () => _app.Mail.Retry(account.Id));
        var line = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        foreach (var part in new FrameworkElement[] { new StepLine(dot, state, 6), tailSeparator, tail, lastSeparator, last, againSeparator, again, retrySeparator, retry }) line.Children.Add(part);
        read = () =>
        {
            var current = S.MailAccounts.FirstOrDefault(a => a.Id == account.Id) ?? account;
            var (kind, text, refused) = MailStateLine(current);
            state.Text = text;
            state.SetResourceReference(TextBlock.ForegroundProperty, kind == MailDot.Problem ? "SettingsError" : "SettingsTextSecondary");
            state.ToolTip = _app.Mail.Status(current.Id) is { Detail.Length: > 0 } status && current.Enabled ? status.Detail : null;
            dot.Fill = kind switch { MailDot.Good => UI.Brush(_palette.Positive), MailDot.Problem => UI.Brush(_palette.Negative), _ => Brushes.Transparent };
            dot.Stroke = kind switch { MailDot.Caution => UI.Brush(CautionColor), MailDot.Waiting => UI.Brush(_palette.InputBorder), _ => null };
            dot.StrokeThickness = kind is MailDot.Caution or MailDot.Waiting ? 1.2 : 0;
            tail.Text = MailService(provider, account);
            last.Text = MailLastSeen(account) is { } seen ? Loc.S("settingsmail.last_mail") + NoticeText.Relative(seen, DateTimeOffset.UtcNow) : "";
            tail.Visibility = tailSeparator.Visibility = !refused && tail.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            last.Visibility = lastSeparator.Visibility = !refused && last.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            again.Visibility = againSeparator.Visibility = refused ? Visibility.Visible : Visibility.Collapsed;
            retry.Visibility = retrySeparator.Visibility = refused && _app.Mail.Status(account.Id) is not null ? Visibility.Visible : Visibility.Collapsed;
        };
        read();
        return line;
    }

    private FrameworkElement MailDetails(MailAccount account)
    {
        var list = new Grid { VerticalAlignment = VerticalAlignment.Center };
        list.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); list.ColumnDefinitions.Add(new ColumnDefinition());
        var endpoint = account.Endpoint();
        void Item(string label, string value)
        {
            int at = list.RowDefinitions.Count;
            list.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var name = TextLine(label, 12, TextSecondary); name.Margin = new Thickness(0, at == 0 ? 0 : 4, 16, 0);
            var text = TextLine(value, 12, TextPrimary); text.Margin = new Thickness(0, at == 0 ? 0 : 4, 0, 0); text.TextWrapping = TextWrapping.Wrap;
            Grid.SetRow(name, at); Grid.SetRow(text, at); Grid.SetColumn(text, 1);
            list.Children.Add(name); list.Children.Add(text);
        }
        string host = endpoint?.Host ?? account.Host;
        Item(Loc.S("settingsmail.imap_server"), host.Length > 0 ? Loc.S("settingsmail.port", host, MailProviders.Port) : Loc.S("settingsmail.not_given"));
        string user = endpoint?.UserName ?? account.Address;
        if (!string.Equals(user, account.Address, StringComparison.OrdinalIgnoreCase)) Item(Loc.S("settingsmail.sign_in_name"), user);
        var again = ActionButton(Loc.S("settingsmail.connect_again"), () => ShowMailDialog(account));
        again.Style = (Style)FindResource("SettingsOutlineButton"); again.VerticalAlignment = VerticalAlignment.Center; again.Margin = new Thickness(16, 0, 0, 0);
        AutomationProperties.SetName(again, Loc.S("settingsmail.connect_again_2") + account.Address);
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition()); content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.Children.Add(list); Grid.SetColumn(again, 1); content.Children.Add(again);
        return new Border { Child = content, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 10, 0, 10), Margin = new Thickness(44, 0, 0, 0) };
    }

    private FrameworkElement MailField(string caption, TextBox input, string? note = null, string? placeholder = null)
    {
        var label = new DockPanel { Margin = new Thickness(0, 14, 0, 6) };
        if (note is not null)
        {
            var aside = TextLine(note, 12, TextTertiary); DockPanel.SetDock(aside, Dock.Right); aside.Margin = new Thickness(12, 0, 0, 0);
            label.Children.Add(aside);
        }
        label.Children.Add(TextLine(caption, 12, TextSecondary));
        AutomationProperties.SetName(input, caption);
        if (placeholder is not null) AutomationProperties.SetHelpText(input, placeholder);
        var content = new Grid();
        content.Children.Add(input);
        if (placeholder is not null)
        {
            var words = MailPlaceholder(placeholder);
            void Follow() => words.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            input.TextChanged += (_, _) => Follow(); Follow();
            content.Children.Insert(0, words);
        }
        MailInput(input);
        var field = new StackPanel(); field.Children.Add(label); field.Children.Add(MailInputFrame(content));
        return field;
    }

    private sealed record MailSecretInput(FrameworkElement Field, Func<string> Read, Action Focus, Action<Action> Changed);

    private MailSecretInput MailSecretField(string caption, string? placeholder)
    {
        var hidden = new PasswordBox { MaxLength = 1024 };
        var plain = new TextBox { MaxLength = 1024, Visibility = Visibility.Collapsed };
        bool shown = false;
        string Read() => shown ? plain.Text : hidden.Password;
        var words = placeholder is null ? null : MailPlaceholder(placeholder);
        void Follow() { if (words is not null) words.Visibility = Read().Length == 0 ? Visibility.Visible : Visibility.Collapsed; }
        const string Eye = "M 1.8,8 Q 4.5,3.8 8,3.8 Q 11.5,3.8 14.2,8 Q 11.5,12.2 8,12.2 Q 4.5,12.2 1.8,8 Z M 9.9,8 A 1.9,1.9 0 1 1 9.89,8";
        const string Shut = Eye + " M 2.5,2.5 L 13.5,13.5";
        string Show() => Loc.Joined(Loc.T($"显示 {caption}", $"Show {caption.ToLowerInvariant()}"));
        string Hide() => Loc.Joined(Loc.T($"隐藏 {caption}", $"Hide {caption.ToLowerInvariant()}"));
        var eye = new Button { Style = (Style)FindResource("SettingsGlyphButton"), Width = 28, Height = 28, Margin = new Thickness(4, 0, -6, 0), Content = MailGlyph(Eye, 16, 16, 1.3), ToolTip = Show() };
        AutomationProperties.SetName(eye, Show());
        eye.Click += (_, _) =>
        {
            shown = !shown;
            if (shown) { plain.Text = hidden.Password; plain.Visibility = Visibility.Visible; hidden.Visibility = Visibility.Collapsed; }
            else { hidden.Password = plain.Text; hidden.Visibility = Visibility.Visible; plain.Visibility = Visibility.Collapsed; }
            ((Path)eye.Content).Data = Geometry.Parse(shown ? Shut : Eye);
            eye.ToolTip = shown ? Hide() : Show(); AutomationProperties.SetName(eye, (string)eye.ToolTip);
        };
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition()); content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (words is not null) content.Children.Add(words);
        content.Children.Add(hidden); content.Children.Add(plain);
        Grid.SetColumn(eye, 1); content.Children.Add(eye);
        var frame = MailInputFrame(content);
        foreach (var input in new Control[] { hidden, plain })
        {
            MailInput(input);
            AutomationProperties.SetName(input, caption);
            if (placeholder is not null) AutomationProperties.SetHelpText(input, placeholder);
        }
        hidden.PasswordChanged += (_, _) => Follow(); plain.TextChanged += (_, _) => Follow();
        Follow();
        var label = TextLine(caption, 12, TextSecondary); label.Margin = new Thickness(0, 14, 0, 6);
        var field = new StackPanel(); field.Children.Add(label); field.Children.Add(frame);
        return new(field, Read, () => { if (shown) plain.Focus(); else hidden.Focus(); },
            changed => { hidden.PasswordChanged += (_, _) => changed(); plain.TextChanged += (_, _) => changed(); });
    }

    private void ShowMailDialog(MailAccount? existing)
    {
        if (existing is { } account) existing = S.MailAccounts.FirstOrDefault(a => a.Id == account.Id) ?? account;
        var heading = new DockPanel();
        var sync = SyncDialog(existing is null ? Loc.S("settingsmail.add_mailbox") : Loc.S("settingsmail.connect_the_mailbox_again"), 460, heading);
        var shell = new MailDialogShell(sync.Window, heading, sync.Body);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_app.Lifetime.Token);
        shell.Window.Closed += (_, _) => stop.Cancel();
        if (existing is null) ShowMailProviders(shell, stop.Token); else ShowMailForm(shell, MailProviders.Find(existing.Provider), existing, stop.Token);
        shell.Window.ShowModal();
        ShowPage(MailSettingsPage);
    }

    private void MailHeading(MailDialogShell shell, string title, MailProvider? provider = null, Action? back = null)
    {
        shell.Heading.Children.Clear();
        shell.Window.Title = title;
        shell.Heading.Margin = new Thickness(back is null ? 24 : 10, 9, 56, 0);
        if (back is not null)
        {
            string label = Loc.S("settingsmail.back_to_the_services");
            var button = new Button { Style = (Style)FindResource("SettingsButton"), Width = 32, Height = 32, Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 0),
                HorizontalContentAlignment = HorizontalAlignment.Center, Content = MailGlyph("M 6,1.5 L 1.5,6 L 6,10.5 M 1.5,6 H 10.5", 12, 12), ToolTip = label,
                VerticalAlignment = VerticalAlignment.Center };
            WindowChrome.SetIsHitTestVisibleInChrome(button, true);
            AutomationProperties.SetName(button, label);
            button.Click += (_, _) => back();
            shell.Heading.Children.Add(button);
        }
        if (provider is not null)
        {
            var icon = MailIcon(provider, 28); icon.Margin = new Thickness(0, 0, 10, 0); icon.VerticalAlignment = VerticalAlignment.Center;
            shell.Heading.Children.Add(icon);
        }
        var text = TextLine(title, 16, TextPrimary, FontWeights.SemiBold); text.VerticalAlignment = VerticalAlignment.Center; text.TextTrimming = TextTrimming.CharacterEllipsis;
        shell.Heading.Children.Add(text);
    }

    private void ShowMailProviders(MailDialogShell shell, CancellationToken stop, string typed = "")
    {
        MailHeading(shell, Loc.S("settingsmail.add_mailbox"));
        shell.Body.Children.Clear();
        var custom = MailProviders.Find(MailProviders.Custom);
        var pick = MailProviders.Choose(typed);
        var box = new TextBox { MaxLength = 254, Text = typed };
        var field = (StackPanel)MailField(Loc.S("settingsmail.email_address"), box, placeholder: Loc.S("settingsmail.enter_your_email_address_or_search"));
        ((FrameworkElement)field.Children[0]).Margin = new Thickness(0, 0, 0, 6);
        shell.Body.Children.Add(field);
        var hint = TextLine("", 11.5, TextSecondary); hint.TextWrapping = TextWrapping.Wrap; hint.MinHeight = 17; hint.Margin = new Thickness(0, 6, 0, 0);
        AutomationProperties.SetLiveSetting(hint, AutomationLiveSetting.Polite);
        shell.Body.Children.Add(hint);
        var listCaption = TextLine("", 11, TextSecondary); listCaption.Margin = new Thickness(0, 12, 0, 8);
        shell.Body.Children.Add(listCaption);
        var tiles = new Grid();
        tiles.ColumnDefinitions.Add(new ColumnDefinition()); tiles.ColumnDefinitions.Add(new ColumnDefinition());
        var list = new ScrollViewer { Style = (Style)FindResource("SettingsScrollViewer"), Content = tiles, Focusable = false, MaxHeight = 4 * 52 + 3 * 8,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        shell.Body.Children.Add(list);
        var other = MailTile(custom, () => Open(custom), wide: true); other.Margin = new Thickness(0, 10, 0, 0);
        void Follow() => other.Margin = new Thickness(0, list.Visibility == Visibility.Visible ? 10 : 12, 0, 0);
        shell.Body.Children.Add(other);

        string Address() => pick.Address ? box.Text.Trim() : "";
        void Open(MailProvider provider) => ShowMailForm(shell, provider, null, stop, Address(), box.Text);
        void Fill()
        {
            pick = MailProviders.Choose(box.Text);
            string filter = box.Text.Trim();
            tiles.Children.Clear(); tiles.RowDefinitions.Clear();
            for (int i = 0; i < pick.Shown.Count; i++)
            {
                var provider = pick.Shown[i];
                int column = i % 2, line = i / 2;
                if (column == 0) tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var tile = MailTile(provider, () => Open(provider));
                tile.Margin = new Thickness(column == 0 ? 0 : 4, line == 0 ? 0 : 8, column == 0 ? 4 : 0, 0);
                if (pick.Match is { } match) MarkTile(tile, provider == match);
                Grid.SetRow(tile, line); Grid.SetColumn(tile, column); tiles.Children.Add(tile);
            }
            list.Visibility = listCaption.Visibility = pick.Shown.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (pick.Address && pick.Match is null) MarkTile(other, true); else ClearTile(other);
            Follow();
            hint.Inlines.Clear();
            if (pick.Address && pick.Match is { } found)
            {
                hint.Inlines.Add(new Run(Loc.S("settingsmail.recognized_as")));
                var name = new Run(found.Name) { FontWeight = FontWeights.SemiBold }; name.SetResourceReference(TextElement.ForegroundProperty, "SettingsTextPrimary");
                hint.Inlines.Add(name);
                hint.Inlines.Add(new Run(Loc.S("settingsmail.press_enter_to_continue")));
            }
            else if (pick.Address)
                hint.Inlines.Add(new Run(Loc.S("settingsmail.is_not_a_listed_service_for", pick.Domain)));
            else if (pick.Shown.Count == 0)
                hint.Inlines.Add(new Run(Loc.S("settingsmail.no_service_by_that_name_a")));
            listCaption.Text = pick.Match is not null || filter.Length > 0 && !filter.Contains('@') ? Loc.S("settingsmail.mail_services") : Loc.S("settingsmail.or_choose_your_mail_service");
        }
        box.TextChanged += (_, _) => Fill();
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            if (pick.Match is { } match) Open(match);
            else if (pick.Address) Open(custom);
            else return;
            e.Handled = true;
        };
        Fill();
        shell.Window.Dispatcher.BeginInvoke(() => { box.Focus(); box.CaretIndex = box.Text.Length; }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private Button MailTile(MailProvider provider, Action open, bool wide = false)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); grid.ColumnDefinitions.Add(new ColumnDefinition());
        var icon = MailIcon(provider, 28); icon.Margin = new Thickness(0, 0, 10, 0); icon.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(icon);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = TextLine(provider.Name, 13, TextPrimary); name.TextTrimming = TextTrimming.CharacterEllipsis;
        string domains = MailProviders.DomainNote(provider);
        var note = TextLine(domains, 11, TextTertiary); note.TextTrimming = TextTrimming.CharacterEllipsis;
        names.Children.Add(name); names.Children.Add(note);
        Grid.SetColumn(names, 1); grid.Children.Add(names);
        if (wide)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var arrow = Stroke("M 4.5,2.5 L 8,6 L 4.5,9.5", 12, 12, TextTertiary); arrow.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(arrow, 2); grid.Children.Add(arrow);
        }
        var tile = new Button { Style = (Style)FindResource("SettingsOutlineButton"), Content = grid, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 8, 10, 8), MinHeight = 52 };
        AutomationProperties.SetName(tile, provider.Name); AutomationProperties.SetHelpText(tile, domains);
        tile.Click += (_, _) => open();
        return tile;
    }

    private static void MarkTile(Button tile, bool hit)
    {
        tile.Opacity = hit ? 1 : .45;
        if (!hit) { tile.ClearValue(Control.BackgroundProperty); tile.ClearValue(Control.BorderBrushProperty); return; }
        tile.SetResourceReference(Control.BackgroundProperty, "SettingsAccentTint");
        tile.SetResourceReference(Control.BorderBrushProperty, "SettingsAccent");
    }

    private static void ClearTile(Button tile)
    {
        tile.Opacity = 1;
        tile.ClearValue(Control.BackgroundProperty); tile.ClearValue(Control.BorderBrushProperty);
    }

    private FrameworkElement MailSteps(MailProvider provider)
    {
        var panel = new StackPanel();
        var heading = TextLine(MailProviders.StepsHeading(provider), 12, TextPrimary, FontWeights.SemiBold); heading.TextWrapping = TextWrapping.Wrap; heading.Margin = new Thickness(0, 0, 0, 8);
        panel.Children.Add(heading);
        panel.Children.Add(SyncSteps(MailProviders.Steps(provider)));
        if (provider.CodePage.Length > 0)
        {
            string host = new Uri(provider.CodePage).Host;
            var open = ActionButton(Loc.S("settingsmail.open_3", host), () => UI.OpenUrl(provider.CodePage));
            open.Style = (Style)FindResource("SettingsOutlineButton"); open.HorizontalAlignment = HorizontalAlignment.Left; open.Margin = new Thickness(0, 10, 0, 0);
            open.ToolTip = provider.CodePage; AutomationProperties.SetName(open, Loc.S("settingsmail.open_2", host));
            panel.Children.Add(open);
        }
        var block = new Border { Child = panel, CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 12, 14, 12) };
        block.SetResourceReference(Border.BackgroundProperty, "SettingsInset");
        return block;
    }

    private FrameworkElement MailFormStatus(out Action<string, bool, bool> say)
    {
        var ring = new Grid { Width = 12, Height = 12, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        var track = new Ellipse { StrokeThickness = 1.5 }; track.SetResourceReference(Shape.StrokeProperty, "SettingsBorder");
        var arc = new Path { Data = Geometry.Parse("M 6,0.75 A 5.25,5.25 0 0 1 11.25,6"), StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        arc.SetResourceReference(Shape.StrokeProperty, "SettingsAccent");
        ring.Children.Add(track); ring.Children.Add(arc);
        var turn = new RotateTransform(0, 6, 6); ring.RenderTransform = turn;
        var mark = Stroke("M 7,1.4 A 5.6,5.6 0 1 1 6.99,1.4 M 7,4 V 7.6 M 7,9.8 V 9.9", 14, 14, TextSecondary);
        mark.StrokeThickness = 1.3; mark.SetResourceReference(Shape.StrokeProperty, "SettingsError");
        mark.Margin = new Thickness(0, 1, 8, 0); mark.VerticalAlignment = VerticalAlignment.Top; mark.Visibility = Visibility.Collapsed;
        var text = TextLine("", 12, TextSecondary); text.TextWrapping = TextWrapping.Wrap; text.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
        var line = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        DockPanel.SetDock(ring, Dock.Left); DockPanel.SetDock(mark, Dock.Left);
        line.Children.Add(ring); line.Children.Add(mark); line.Children.Add(text);
        say = (words, error, busy) =>
        {
            text.Text = words; text.ToolTip = null;
            text.SetResourceReference(TextBlock.ForegroundProperty, error ? "SettingsError" : "SettingsTextSecondary");
            text.VerticalAlignment = error ? VerticalAlignment.Top : VerticalAlignment.Center;
            mark.Visibility = error && words.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            ring.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            if (busy && Soft.Enabled) turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(.8)) { RepeatBehavior = RepeatBehavior.Forever });
            else turn.BeginAnimation(RotateTransform.AngleProperty, null);
        };
        AutomationProperties.SetAutomationId(line, "mail-status");
        return line;
    }

    private void ShowMailForm(MailDialogShell shell, MailProvider provider, MailAccount? existing, CancellationToken stop, string address = "", string typed = "")
    {
        shell.Body.Children.Clear();
        bool microsoft = provider.SignIn == MailSignIn.Microsoft, custom = provider.Id == MailProviders.Custom;
        var addressBox = new TextBox { MaxLength = 254, Text = existing?.Address ?? address };
        CancellationTokenSource? attempt = null;
        if (existing is null)
            MailHeading(shell, Loc.Joined(Loc.S("settingsmail.connect_2", provider.Name)), provider, () => { attempt?.Cancel(); ShowMailProviders(shell, stop, addressBox.Text.Length > 0 ? addressBox.Text : typed); });
        else
        {
            MailHeading(shell, Loc.S("settingsmail.connect_the_mailbox_again"));
            var mailbox = MailIdentity(provider, existing.Address, MailService(provider, existing) + " · " + MailStateLine(existing).Text);
            mailbox.Margin = new Thickness(0, 0, 0, 14);
            shell.Body.Children.Add(mailbox);
        }
        shell.Body.Children.Add(MailSteps(provider));
        if (!microsoft && existing is null) shell.Body.Children.Add(MailField(Loc.S("settingsmail.email_address"), addressBox));
        else if (microsoft && existing is not null)
        {
            var mailbox = TextLine(Loc.S("settingsmail.sign_in_to_in_the_browser", existing.Address), 12.5, TextSecondary);
            mailbox.TextWrapping = TextWrapping.Wrap; mailbox.Margin = new Thickness(0, 14, 0, 0);
            shell.Body.Children.Add(mailbox);
        }
        var host = new TextBox { MaxLength = 253, Text = existing?.Host ?? "" };
        if (custom) shell.Body.Children.Add(MailField(Loc.S("settingsmail.imap_server"), host, Loc.S("settingsmail.host_name_only")));
        var user = new TextBox { MaxLength = 254, Text = existing?.UserName ?? "" };
        if (custom) shell.Body.Children.Add(MailField(Loc.S("settingsmail.user_name"), user, Loc.S("settingsmail.optional"), Loc.S("settingsmail.the_email_address_when_empty")));
        string secretName = MailProviders.SecretName(provider);
        var code = MailSecretField(secretName, existing is null ? null : Loc.Joined(Loc.T($"填写新的 {secretName}", $"Enter the new {secretName.ToLowerInvariant()}")));
        if (!microsoft) shell.Body.Children.Add(code.Field);

        var status = MailFormStatus(out var showStatus);
        var cancel = ActionButton(Loc.S("common.cancel"), () => { });
        cancel.Style = (Style)FindResource("SettingsOutlineButton"); cancel.MinWidth = 72; cancel.Padding = new Thickness(14, 6, 14, 6); cancel.Margin = new Thickness(0, 0, 8, 0);
        cancel.Visibility = Visibility.Collapsed;
        var connect = ActionButton(microsoft ? Loc.S("settingsmail.sign_in_in_the_browser") : Loc.S("settingsmail.connect"), () => { }, true);
        connect.MinWidth = 84; connect.Padding = new Thickness(14, 6, 14, 6); connect.IsDefault = true;
        var foot = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        foot.ColumnDefinitions.Add(new ColumnDefinition()); foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foot.Children.Add(status);
        foreach (var (button, column) in new[] { (cancel, 1), (connect, 2) }) { button.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(button, column); foot.Children.Add(button); }
        shell.Body.Children.Add(foot);

        var privacy = TextLine("", 11.5, TextTertiary); privacy.TextWrapping = TextWrapping.Wrap;
        var lockMark = Stroke("M 3.6,5.4 H 8.4 A 1.2,1.2 0 0 1 9.6,6.6 V 9.2 A 1.2,1.2 0 0 1 8.4,10.4 H 3.6 A 1.2,1.2 0 0 1 2.4,9.2 V 6.6 A 1.2,1.2 0 0 1 3.6,5.4 Z M 4,5.4 V 4 A 2,2 0 0 1 8,4 V 5.4", 12, 12, TextTertiary);
        lockMark.StrokeThickness = 1.2; lockMark.VerticalAlignment = VerticalAlignment.Top; lockMark.Margin = new Thickness(0, 2, 6, 0);
        var privacyLine = new DockPanel(); DockPanel.SetDock(lockMark, Dock.Left); privacyLine.Children.Add(lockMark); privacyLine.Children.Add(privacy);
        shell.Body.Children.Add(new Border { Child = privacyLine, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 12, 0, 0), Margin = new Thickness(0, 16, 0, 0) });
        void Privacy()
        {
            const string zhRead = "只读取新到的邮件，不改变已读状态。", enRead = " Only new mail is read, and nothing is marked as read.";
            if (microsoft) { privacy.Text = Loc.T("只保存 Microsoft 给出的登录凭据，不保存账户密码。" + zhRead, "Only the sign-in credential Microsoft gives is saved, never the account password." + enRead); return; }
            string server = string.Join(Loc.S("settingsmail.or"), MailProviders.HostsFor(provider, addressBox.Text));
            privacy.Text = custom
                ? Loc.Joined(Loc.T($"{secretName}加密保存在本机，只发往你填写的服务器。" + zhRead, $"The {secretName.ToLowerInvariant()} is stored encrypted on this PC and sent only to the server you enter." + enRead))
                : Loc.T($"{secretName}加密保存在本机，只发往 {server}。" + zhRead, $"The {secretName.ToLowerInvariant()} is stored encrypted on this PC and sent only to {server}." + enRead);
        }
        Privacy();

        bool busy = false;
        cancel.Click += (_, _) => attempt?.Cancel();
        void Say(string text, bool error = false) { showStatus(text, error, false); status.ToolTip = null; cancel.Visibility = Visibility.Collapsed; }
        void Wait(string text) { showStatus(text, false, true); status.ToolTip = null; cancel.Visibility = Visibility.Visible; }
        status.Tag = (Action<string, bool, bool>)((text, error, waiting) => { if (waiting) { Wait(text); connect.IsEnabled = false; } else Say(text, error); });
        void Ready() => connect.IsEnabled = !busy && (microsoft || addressBox.Text.Trim().Length > 0 && code.Read().Length > 0 && (!custom || host.Text.Trim().Length > 0));
        addressBox.TextChanged += (_, _) => { Ready(); Privacy(); }; host.TextChanged += (_, _) => Ready(); code.Changed(Ready);
        Ready();
        if (!microsoft) shell.Window.Dispatcher.BeginInvoke(() => { if (existing is null && addressBox.Text.Length == 0) addressBox.Focus(); else code.Focus(); }, System.Windows.Threading.DispatcherPriority.Input);

        connect.Click += async (_, _) =>
        {
            if (busy) return;
            bool Added(string mail) => existing is null && S.MailAccounts.Any(a => string.Equals(a.Address, mail, StringComparison.OrdinalIgnoreCase));
            var draft = new MailAccount { Id = existing?.Id ?? Guid.NewGuid(), Provider = provider.Id, Address = addressBox.Text.Trim(), Enabled = true, Secret = Guid.NewGuid(),
                Host = custom ? "" : existing?.Host ?? "" };
            if (!microsoft)
            {
                if (MailProviders.Domain(draft.Address) is null) { Say(Loc.S("settingsmail.enter_the_whole_address_such_as"), true); return; }
                if (MailProviders.ForAddress(draft.Address) is { SignIn: MailSignIn.Microsoft })
                { Say(Loc.S("settingsmail.outlook_and_hotmail_mailboxes_need_the"), true); return; }
                if (Added(draft.Address)) { Say(Loc.S("settingsmail.this_mailbox_is_already_added"), true); return; }
            }
            if (custom)
            {
                if (MailProviders.Host(host.Text) is not { } server) { Say(Loc.S("settingsmail.enter_the_server_s_host_name"), true); return; }
                draft.Host = server;
                draft.UserName = user.Text.Trim();
            }
            busy = true; connect.IsEnabled = false;
            using var trying = CancellationTokenSource.CreateLinkedTokenSource(stop);
            attempt = trying;
            var token = trying.Token;
            try
            {
                string saved;
                (bool Refused, string Detail)? failed;
                if (microsoft)
                {
                    Wait(Loc.S("settingsmail.waiting_for_the_sign_in_in"));
                    var tokens = await _app.Mail.SignInMicrosoftAsync(existing?.Address, url => { try { UI.OpenUrl(url); return true; } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; } }, token);
                    if (tokens is null) { Say(Loc.S("settingsmail.the_sign_in_was_not_completed_2"), true); return; }
                    if (tokens.Address is not { } signedIn)
                    { Say(Loc.S("settingsmail.this_account_s_email_address_could"), true); return; }
                    if (existing is not null && !string.Equals(signedIn, existing.Address, StringComparison.OrdinalIgnoreCase))
                    { Say(Loc.S("settingsmail.you_signed_in_to_sign_in", signedIn, existing.Address), true); return; }
                    if (Added(signedIn)) { Say(Loc.S("settingsmail.is_already_added", signedIn), true); return; }
                    draft.Address = signedIn;
                    Wait(Loc.S("settingsmail.connecting_to", draft.Endpoint()!.Host));
                    saved = tokens.Refresh;
                    failed = await MailWatch.CheckAsync(draft.Endpoint()!, new MailSecret(null, tokens.Access), token);
                }
                else
                {
                    Wait(Loc.S("settingsmail.connecting_to", draft.Endpoint()!.Host));
                    saved = code.Read().Trim();
                    failed = await MailWatch.CheckAsync(draft.Endpoint()!, new MailSecret(saved), token);
                    if (failed is { Refused: true } && provider.LocalUser)
                    {
                        draft.UserName = draft.Address;
                        failed = await MailWatch.CheckAsync(draft.Endpoint()!, new MailSecret(saved), token);
                    }
                    if (failed is { Refused: true } first && MailProviders.HostsFor(provider, draft.Address) is { Count: > 1 } hosts)
                    {
                        string tried = draft.Endpoint()!.Host;
                        foreach (string other in hosts.Where(other => other != tried))
                        {
                            draft.Host = other;
                            Wait(Loc.S("settingsmail.connecting_to", other));
                            failed = await MailWatch.CheckAsync(draft.Endpoint()!, new MailSecret(saved), token);
                            if (failed is null) break;
                        }
                        if (failed is not null) { failed = first; draft.Host = tried; }
                    }
                }
                if (token.IsCancellationRequested) { if (!stop.IsCancellationRequested) Say(""); return; }
                if (failed is { } problem)
                {
                    Say(problem.Refused
                        ? microsoft ? Loc.S("settingsmail.the_mail_server_refused_the_sign")
                            : Loc.Joined(Loc.T($"登录被拒绝。请确认 {secretName} 正确，并且已开启 IMAP 服务。", $"The mail server refused the sign-in. Check the {secretName.ToLowerInvariant()} and that IMAP is turned on."))
                        : Loc.T($"无法连接 {draft.Endpoint()!.Host}，请检查网络{(custom ? "和服务器地址" : "")}。",
                            $"Cannot reach {draft.Endpoint()!.Host}. Check the network{(custom ? " and the server name" : "")}."), true);
                    status.ToolTip = problem.Detail.Length > 0 ? problem.Detail : null;
                    return;
                }
                try { _app.Secrets.Write(draft.Id, saved); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or System.Text.Json.JsonException)
                { Say(Loc.S("settingsmail.it_could_not_be_saved_on"), true); return; }
                Change(s =>
                {
                    int at = s.MailAccounts.FindIndex(a => a.Id == draft.Id);
                    if (at < 0) s.MailAccounts.Add(draft); else { draft.Enabled = s.MailAccounts[at].Enabled; s.MailAccounts[at] = draft; }
                });
                shell.Window.Close();
            }
            catch (OperationCanceledException) { if (!stop.IsCancellationRequested) Say(""); }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or System.Text.Json.JsonException or MailSecretException or System.Net.Sockets.SocketException)
            { Say(Loc.S("settingsmail.the_sign_in_was_not_completed"), true); }
            finally { attempt = null; busy = false; if (shell.Window.IsLoaded) Ready(); }
        };
    }
}
