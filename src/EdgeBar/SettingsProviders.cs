using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using EdgeBar.Core;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private Guid? _expandedSource;
    private CancellationTokenSource? _sourceTestCancellation;
    private readonly Dictionary<Guid, (Border Row, FrameworkElement Detail, Button Arrow)> _sourceRows = [];

    private readonly Dictionary<Guid, string> _ringChoices = [];
    private string RingChoices(AppEntry entry)
    {
        var snapshot = DashboardUsage.Quota(entry, _app.MainPanel.Snapshots);
        return (snapshot.Metrics.Count > 0 ? "read\n" : "")
            + string.Join("\n", QuotaRing.Choices(snapshot).Select(metric => metric.Id))
            + "\n--\n"
            + string.Join("\n", QuotaRing.DetailChoices(snapshot).Select(metric => metric.Id));
    }
    internal void QuotasChanged()
    {
        if (!IsLoaded || _page != 3 || _appRows is null || _shownPopups.Count > 0) return;
        foreach (var entry in S.Apps.ToList())
        {
            if (!_ringChoices.TryGetValue(entry.InstanceId, out var built) || RingChoices(entry) == built) continue;
            var row = _appRows.Children.OfType<Border>().FirstOrDefault(border => border.Tag is AppEntry shown && shown.InstanceId == entry.InstanceId);
            if (row is null || Keyboard.FocusedElement is TextBox typing && row.IsAncestorOf(typing) || OpenCombo(row)) continue;
            RefreshAppRow(entry.InstanceId);
        }
    }
    private static bool OpenCombo(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is ComboBox { IsDropDownOpen: true } || OpenCombo(child)) return true;
        }
        return false;
    }

    private void CollapseSourceRows()
    {
        _expandedSource = null;
        foreach (var (_, view) in _sourceRows)
        { view.Detail.Visibility = Visibility.Collapsed; view.Row.Height = AppRowHeight; PointArrow(view.Arrow, false); }
    }
    private static void PointArrow(Button arrow, bool open)
    {
        if (arrow.Content is UIElement chevron) chevron.RenderTransform = new RotateTransform(open ? 0 : -90);
        AutomationProperties.SetItemStatus(arrow, open ? Loc.S("common.expanded") : Loc.S("common.collapsed"));
    }
    internal static readonly Thickness ChevronDrop = new(0, 1, 0, -1);
    internal static TextBlock Chevron() => new BrowserLabel()
    {
        Text = "", FontFamily = Fonts.Icon, FontSize = 12, Margin = ChevronDrop,
        RenderTransformOrigin = new Point(.5, .4688), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
    };
    private Button ChevronButton(string label, Action action)
    {
        var button = new Button { Content = Chevron(), Style = (Style)FindResource("SettingsGlyphButton"), Width = 18, Height = 28 };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action();
        return button;
    }
    private Button GlyphButton(string data, double width, double height, string label, Action action)
    {
        var icon = Stroke(data, width, height, TextSecondary); icon.StrokeThickness = 1.3; icon.RenderTransformOrigin = new Point(0.5, 0.5);
        icon.SetBinding(Shape.StrokeProperty, new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        var button = new Button { Content = icon, Style = (Style)FindResource("SettingsGlyphButton"), ToolTip = label };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action();
        return button;
    }
    private void AttachSourceDetails(AppEntry entry, Grid row, Border border)
    {
        var arrow = ChevronButton(Loc.S("settingsproviders.show_quota_configuration", entry.Name), () => ToggleSourceRow(entry.InstanceId));
        arrow.HorizontalAlignment = HorizontalAlignment.Right; arrow.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAutomationId(arrow, "expand-source-" + entry.InstanceId.ToString("N"));
        int handle = row.Children.OfType<UIElement>().ToList().FindIndex(child => child is GripHandle);
        row.Children.Insert(handle + 1, arrow);
        var detail = new StackPanel { Margin = new Thickness(0, 0, 0, 12) }; Grid.SetIsSharedSizeScope(detail, true);
        Grid.SetRow(detail, 1); Grid.SetColumnSpan(detail, 9);
        if (SourceDetails(entry) is { } source) { source.Margin = new Thickness(0); detail.Children.Add(source); }
        detail.Children.Add(RingDetails(entry));
        detail.Children.Add(OffPeakDetails(entry));
        bool open = _expandedSource == entry.InstanceId;
        detail.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        row.Children.Add(detail);
        if (open) border.Height = double.NaN;
        PointArrow(arrow, open);
        _sourceRows[entry.InstanceId] = (border, detail, arrow);
        row.MouseLeftButtonDown += (_, e) =>
        {
            if (_shownPopups.Count > 0) return;
            if (ReferenceEquals(e.OriginalSource, row)) { ToggleSourceRow(entry.InstanceId); e.Handled = true; }
        };
    }
    internal void ToggleSourceRow(Guid id)
    {
        bool open = _expandedSource != id;
        CollapseSourceRows();
        if (open && _sourceRows.TryGetValue(id, out var view))
        { _expandedSource = id; view.Detail.Visibility = Visibility.Visible; view.Row.Height = double.NaN; PointArrow(view.Arrow, true); }
    }

    private FrameworkElement SmallHelp(string title, Func<string> help)
    {
        var mark = Stroke("M 6,1 A 5,5 0 1 1 6,11 A 5,5 0 1 1 6,1 Z M 6,5.4 V 8.4 M 6,3.6 V 3.7", 12, 12, TextTertiary); mark.StrokeThickness = 1.1;
        var info = new HelpMark { Width = 24, Height = 24, Background = Brushes.Transparent, Margin = new Thickness(4 - 6, -6, -6, -6),
            VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Help, Focusable = true, Child = mark,
            FocusVisualStyle = (Style)FindResource("SettingsSmallHelpFocus") };
        AttachSettingHelp(info, title, help);
        return info;
    }

    private FrameworkElement OnlineQuotaDetails(AppEntry entry)
    {
        string title = Loc.S("settingsproviders.fetch_quota_online");
        string help = entry.QuotaSource switch
        {
            ProviderId.GrokBot => Loc.S("settingsproviders.on_fetches_the_weekly_allowance_online"),
            ProviderId.Codex => Loc.S("settingsproviders.on_fetches_the_quota_online_with_2"),
            _ => Loc.S("settingsproviders.on_fetches_the_quota_online_with")
        };
        string prefix = entry.QuotaSource switch { ProviderId.GrokBot => "grokbot-online-", ProviderId.Codex => "codex-online-", _ => "claude-online-" };
        return SwitchDetails(entry, title, help, prefix, e => e.QuotaOnline, (e, on) => e.QuotaOnline = on);
    }

    private FrameworkElement AntigravityCliDetails(AppEntry entry)
    {
        string title = Loc.S("settingsproviders.read_via_cli");
        string help = Loc.S("settingsproviders.on_while_neither_the_antigravity_app");
        return SwitchDetails(entry, title, help, "antigravity-cli-", e => e.AntigravityCli, (e, on) => e.AntigravityCli = on);
    }

    private FrameworkElement SwitchDetails(AppEntry entry, string title, string help, string automationPrefix,
        Func<AppEntry, bool> read, Action<AppEntry, bool> write)
    {
        var grid = AppColumns(); grid.Margin = new Thickness(0, 0, 0, 12);
        var line = new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "SourceLabel" });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition());
        var caption = TextLine(title, 12, TextSecondary);
        var heading = new HelpHeading(caption, SmallHelp(title, () => help)) { Margin = new Thickness(16, 0, 16, 0), MinWidth = 52, VerticalAlignment = VerticalAlignment.Center };
        line.Children.Add(heading);
        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = read(entry), Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, title); AutomationProperties.SetHelpText(toggle, help);
        AutomationProperties.SetAutomationId(toggle, automationPrefix + entry.InstanceId.ToString("N"));
        Grid.SetColumn(toggle, 1); line.Children.Add(toggle);
        void Set(bool on)
        {
            if (S.Entry(entry.InstanceId) is not { } current || read(current) == on) return;
            Change(s => write(s.Entry(entry.InstanceId)!, on));
        }
        toggle.Checked += (_, _) => Set(true); toggle.Unchecked += (_, _) => Set(false);
        line.Margin = new Thickness(0, 5, 0, 5);
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(line, 1); Grid.SetColumnSpan(line, 6); grid.Children.Add(line);
        return grid;
    }

    private static readonly Dictionary<Guid, CancellationTokenSource> _browserLogins = [];
    private static readonly HashSet<Guid> _readingLogins = [];
    private static event Action<Guid>? LoginChanged;

    private static void WatchLogin(FrameworkElement panel, Guid row, Action show)
    {
        void Changed(Guid id) { if (id == row) show(); }
        panel.Loaded += (_, _) => { LoginChanged -= Changed; LoginChanged += Changed; show(); };
        panel.Unloaded += (_, _) => LoginChanged -= Changed;
    }

    private FrameworkElement MuseAccountDetails(AppEntry entry)
    {
        string name = ProviderCatalog.Name(entry.QuotaSource);
        string title = Loc.S("settingsproviders.account_title", name);
        var grid = AppColumns(); grid.Margin = new Thickness(0, 0, 0, 12);
        var line = new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "SourceLabel" });
        line.ColumnDefinitions.Add(new ColumnDefinition());
        var caption = TextLine(title, 12, TextSecondary);
        caption.Margin = new Thickness(16, 0, 16, 0); caption.VerticalAlignment = VerticalAlignment.Center; caption.MinWidth = 52;
        line.Children.Add(caption);
        var controls = new StackPanel();
        var actions = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var state = TextLine("", 12, TextSecondary); state.VerticalAlignment = VerticalAlignment.Center; state.Margin = new Thickness(0, 0, 12, 0);
        Button Outline(string aid)
        {
            var button = new Button { Style = (Style)FindResource("SettingsOutlineButton"), Height = 28, MinWidth = 0, Padding = new Thickness(10, 0, 10, 0), FontSize = 12 };
            AutomationProperties.SetAutomationId(button, aid);
            return button;
        }
        var signIn = Outline("muse-sign-in-" + entry.InstanceId.ToString("N"));
        var signOut = Outline("muse-sign-out-" + entry.InstanceId.ToString("N"));
        signOut.Content = Loc.S("settingsproviders.sign_out");
        signOut.Margin = new Thickness(8, 0, 0, 0);
        var failure = TextLine("", 12, _palette.Negative); failure.TextWrapping = TextWrapping.Wrap; failure.Margin = new Thickness(0, 4, 0, 0); failure.Visibility = Visibility.Collapsed;
        void Failed(string message) { failure.Text = message; failure.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }
        void Show()
        {
            bool waiting = _browserLogins.ContainsKey(entry.InstanceId), signedIn = _app.Muse.SignedIn(Guid.Empty);
            string waitingText = _readingLogins.Contains(entry.InstanceId) ? Loc.S("settingsproviders.reading_quota")
                : Loc.S("settingsproviders.muse_sign_in_waiting");
            state.Text = waiting ? waitingText : signedIn ? Loc.S("settingsproviders.signed_in") : Loc.S("settingsproviders.not_signed_in");
            signIn.Content = waiting ? Loc.S("common.cancel") : signedIn ? Loc.S("settingsproviders.sign_in_again") : Loc.S("settingsproviders.sign_in_in_browser");
            signOut.Visibility = signedIn && !waiting ? Visibility.Visible : Visibility.Collapsed;
        }
        void Reading(CancellationTokenSource login)
        {
            if (_browserLogins.GetValueOrDefault(entry.InstanceId) != login) return;
            _readingLogins.Add(entry.InstanceId);
            LoginChanged?.Invoke(entry.InstanceId);
        }
        signIn.Click += async (_, _) =>
        {
            if (_browserLogins.TryGetValue(entry.InstanceId, out var running)) { running.Cancel(); return; }
            Failed("");
            var cancellation = new CancellationTokenSource();
            _browserLogins[entry.InstanceId] = cancellation;
            Show(); LoginChanged?.Invoke(entry.InstanceId);
            try
            {
                await Task.Run(() => _app.Muse.SignInAsync(Guid.Empty, () => Dispatcher.BeginInvoke(() => Reading(cancellation)), cancellation.Token));
                SaveStatus(Loc.S("settingsproviders.signed_in_to", name));
                _ = _app.MainPanel.RefreshAsync();
            }
            catch (OperationCanceledException) { }
            catch (Native.MuseAccount.SignInException ex) { Failed(ex.Message); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Net.WebSockets.WebSocketException or System.Net.Http.HttpRequestException or System.Text.Json.JsonException)
            { Failed(Loc.S("settingsproviders.sign_in_failed")); }
            finally { _browserLogins.Remove(entry.InstanceId); _readingLogins.Remove(entry.InstanceId); cancellation.Dispose(); Show(); LoginChanged?.Invoke(entry.InstanceId); }
        };
        signOut.Click += (_, _) => { _app.Muse.SignOut(Guid.Empty); Failed(""); Show(); LoginChanged?.Invoke(entry.InstanceId); _ = _app.MainPanel.RefreshAsync(); };
        Show();
        WatchLogin(controls, entry.InstanceId, Show);
        actions.Children.Add(state); actions.Children.Add(signIn); actions.Children.Add(signOut);
        controls.Children.Add(actions); controls.Children.Add(failure);
        controls.Margin = new Thickness(0, 5, 0, 5);
        Grid.SetColumn(controls, 1); line.Children.Add(controls);
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(line, 1); Grid.SetColumnSpan(line, 6); grid.Children.Add(line);
        return grid;
    }

    private FrameworkElement? SourceDetails(AppEntry entry)
    {
        if (ProviderCatalog.HasOnlineSwitch(entry.QuotaSource)) return OnlineQuotaDetails(entry);
        if (entry.QuotaSource == ProviderId.Antigravity) return AntigravityCliDetails(entry);
        if (entry.QuotaSource == ProviderId.Muse) return MuseAccountDetails(entry);
        if (ProviderCatalog.IsBuiltIn(entry.QuotaSource)) return null;
        var grid = AppColumns();
        var result = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(6, 4, 6, 4) };
        Func<bool> commitSite = () => true;
        Action commitScript = () => { };
        void InvalidateTest() { result.Visibility = Visibility.Collapsed; _sourceTestCancellation?.Cancel(); }
        TextBlock? Line(string label, FrameworkElement control, int span = 5)
        {
            var line = new Grid();
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "SourceLabel" });
            line.ColumnDefinitions.Add(new ColumnDefinition());
            var caption = TextLine(label, 12, TextSecondary); caption.Margin = new Thickness(16, 0, 16, 0); caption.VerticalAlignment = VerticalAlignment.Center; caption.MinWidth = 52;
            if (label.Length == 0) caption.Visibility = Visibility.Collapsed;
            line.Children.Add(caption);
            control.Margin = new Thickness(0, 5, 0, 5); Grid.SetColumn(control, 1); line.Children.Add(control);
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(line, grid.RowDefinitions.Count - 1); Grid.SetColumn(line, 1); Grid.SetColumnSpan(line, span); grid.Children.Add(line);
            return label.Length > 0 ? caption : null;
        }
        Border Field(UIElement input, TextBlock hint, UIElement? trailing = null)
        {
            var content = new Grid();
            content.ColumnDefinitions.Add(new ColumnDefinition()); content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hint.VerticalAlignment = VerticalAlignment.Center; hint.IsHitTestVisible = false; hint.TextTrimming = TextTrimming.CharacterEllipsis; hint.Margin = new Thickness(5, 0, 0, 0);
            content.Children.Add(hint); content.Children.Add(input);
            if (trailing is not null) { Grid.SetColumn(trailing, 1); content.Children.Add(trailing); }
            var field = new Border { Child = content, Height = 34, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 0, 4, 0),
                Background = UI.Brush(_palette.Input), BorderBrush = UI.Brush(_palette.InputBorder), BorderThickness = new Thickness(1) };
            FieldFocus(field, field, () => UI.Brush(_palette.InputBorder));
            return field;
        }
        TextBox Plain(string id, string name)
        {
            var box = new TextBox { Style = (Style)FindResource("SettingsNumber"), TextAlignment = TextAlignment.Left, FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center, MaxLength = 2000, Margin = new Thickness(0, 0, 6, 0) };
            AutomationProperties.SetAutomationId(box, id + "-" + entry.InstanceId.ToString("N")); AutomationProperties.SetName(box, name);
            return box;
        }

        if (ProviderCatalog.NeedsSite(entry.QuotaSource))
        {
            bool custom = entry.QuotaSource == ProviderId.Custom;
            var site = Plain("site", Loc.S("settingsproviders.site_address")); site.Text = entry.Site;
            string usage = custom ? Loc.S("settingsproviders.optional_passed_to_the_script_as")
                : Loc.S("settingsproviders.a_trailing_v1_or_console_path");
            var hint = TextLine(usage, 12.5, TextTertiary);
            var warning = TextLine(ProviderCatalog.HttpsRequired, 12, PanelTheme.WarningDefault); warning.TextWrapping = TextWrapping.Wrap;
            bool AllowsHttp() => S.Entry(entry.InstanceId)?.AllowHttp == true;
            void Hint()
            {
                hint.Visibility = site.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                bool insecure = Uri.TryCreate(site.Text.Trim(), UriKind.Absolute, out var typed) && ProviderCatalog.NeedsHttps(typed, AllowsHttp());
                warning.Visibility = insecure ? Visibility.Visible : Visibility.Collapsed;
            }
            bool CommitSite()
            {
                if (S.Entry(entry.InstanceId) is not { } current) return false;
                var normalized = ProviderCatalog.NormalizeSite(site.Text, !custom);
                if (normalized.Length > 0)
                {
                    try
                    {
                        var uri = ProviderCatalog.ValidateUrl(normalized, current.AllowHttp);
                        if (uri.Query.Length > 0) throw new InvalidDataException(Loc.S("settingsproviders.the_site_address_must_not_contain"));
                    }
                    catch (InvalidDataException ex)
                    {
                        if (!string.Equals(ex.Message, ProviderCatalog.HttpsRequired, StringComparison.Ordinal)) SaveStatus(ex.Message, true);
                        return false;
                    }
                }
                if (normalized != current.Site) Change(s => s.Entry(entry.InstanceId)!.Site = normalized);
                site.Text = normalized;
                return true;
            }
            commitSite = CommitSite;
            site.TextChanged += (_, _) => { Hint(); InvalidateTest(); };
            site.LostKeyboardFocus += (_, _) => CommitSite();
            site.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitSite(); e.Handled = true; } };
            Line(Loc.S("settingsproviders.site_address"), Field(site, hint));
            Line("", warning);

            string allowTitle = Loc.S("settingsproviders.allow_http");
            string allowHelp = Loc.S("settingsproviders.http_is_allowed_but_the_api");
            var allow = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = entry.AllowHttp, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(allow, allowTitle); AutomationProperties.SetHelpText(allow, allowHelp);
            AutomationProperties.SetAutomationId(allow, "allow-http-" + entry.InstanceId.ToString("N"));
            var allowLine = new StackPanel { Orientation = Orientation.Horizontal };
            var allowInfo = HelpIcon(allowTitle, () => allowHelp, 14); allowInfo.Margin = new Thickness(8, 0, 0, 0);
            allowLine.Children.Add(allow); allowLine.Children.Add(allowInfo);
            void SetAllowHttp(bool value)
            {
                if (S.Entry(entry.InstanceId) is not { } current || current.AllowHttp == value) return;
                Change(s => s.Entry(entry.InstanceId)!.AllowHttp = value);
                Hint(); InvalidateTest();
                if (value) CommitSite();
            }
            allow.Checked += (_, _) => SetAllowHttp(true); allow.Unchecked += (_, _) => SetAllowHttp(false);
            Line(allowTitle, allowLine);
            Hint();
        }

        const string eye = "M 1,6 C 3.5,0.5 12.5,0.5 15,6 C 12.5,11.5 3.5,11.5 1,6 Z M 8,4 A 2,2 0 1 1 8,8 A 2,2 0 1 1 8,4 Z";
        const string eyeOff = eye + " M 2.5,0.5 L 13.5,11.5";
        Func<bool> commitSecret;

        {
            var password = new PasswordBox { FontSize = 12.5, MaxLength = 4096, Padding = new Thickness(0), BorderThickness = new Thickness(0),
                Background = Brushes.Transparent, Foreground = UI.Brush(TextPrimary), CaretBrush = UI.Brush(_palette.Accent),
                VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            AutomationProperties.SetAutomationId(password, "secret-" + entry.InstanceId.ToString("N")); AutomationProperties.SetName(password, Loc.S("settingsproviders.api_key"));
            var visible = Plain("secret-text", Loc.S("settingsproviders.api_key")); visible.MaxLength = 4096; visible.Visibility = Visibility.Collapsed;
            string emptyHint = entry.QuotaSource switch
            {
                ProviderId.OpenCodeGo => Loc.S("settingsproviders.opencode_console_api_key_oc_sk"),
                ProviderId.CommandCodeApi => Loc.S("settingsproviders.command_code_api_key_stored_encrypted"),
                ProviderId.OpenRouter => Loc.S("settingsproviders.openrouter_api_key_sk_or_v1"),
                ProviderId.Custom => Loc.S("settingsproviders.optional_stored_encrypted_on_this_pc"),
                _ => Loc.S("settingsproviders.enter_the_api_key_it_is")
            };
            string savedHint = Loc.S("settingsproviders.stored_encrypted_on_this_pc_enter");
            var keyHint = TextLine(entry.SecretRevision != Guid.Empty ? savedHint : emptyHint, 12.5, TextTertiary);
            var inputs = new Grid(); inputs.Children.Add(password); inputs.Children.Add(visible);
            bool syncing = false, dirty = false, swapping = false;
            Button? reveal = null;
            reveal = GlyphButton(eyeOff, 16, 12, Loc.S("settingsproviders.show_key"), () => ToggleReveal());
            reveal.Width = 28; reveal.Height = 28; reveal.Focusable = false; reveal.ToolTip = null; ((Shape)reveal.Content).StrokeThickness = 1.2;
            void EditSecret(string value, bool fromPassword)
            {
                if (syncing) return;
                syncing = true; if (fromPassword) visible.Text = value; else password.Password = value; syncing = false;
                dirty = true; keyHint.Visibility = value.Length == 0 ? Visibility.Visible : Visibility.Collapsed; InvalidateTest();
            }
            password.PasswordChanged += (_, _) => EditSecret(password.Password, true); visible.TextChanged += (_, _) => EditSecret(visible.Text, false);
            void SaveSecret()
            {
                if (!dirty || S.Entry(entry.InstanceId) is null) return;
                try
                {
                    var secret = password.Password.Trim();
                    _app.Secrets.Write(entry.InstanceId, secret);
                    Change(s => s.Entry(entry.InstanceId)!.SecretRevision = secret.Length == 0 ? Guid.Empty : Guid.NewGuid());
                    dirty = false;
                    syncing = true; password.Clear(); visible.Clear(); syncing = false;
                    keyHint.Text = S.Entry(entry.InstanceId)!.SecretRevision == Guid.Empty ? emptyHint : savedHint;
                    keyHint.Visibility = Visibility.Visible;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or System.Text.Json.JsonException)
                { SaveStatus(Loc.S("settingsproviders.the_key_could_not_be_saved"), true); }
            }
            void ToggleReveal()
            {
                bool show = visible.Visibility != Visibility.Visible, editing = password.IsKeyboardFocused || visible.IsKeyboardFocused;
                swapping = true;
                syncing = true;
                if (!dirty && show && S.Entry(entry.InstanceId)?.SecretRevision is { } revision && revision != Guid.Empty)
                {
                    string saved = "";
                    try { saved = _app.Secrets.Read(entry.InstanceId); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or System.Text.Json.JsonException or FormatException) { }
                    password.Password = saved; visible.Text = saved;
                }
                else if (!dirty && !show) { password.Clear(); visible.Clear(); }
                syncing = false;
                keyHint.Visibility = password.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                visible.Visibility = show ? Visibility.Visible : Visibility.Collapsed; password.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
                if (editing)
                {
                    if (show) { visible.Focus(); visible.CaretIndex = visible.Text.Length; }
                    else
                    {
                        int caret = visible.CaretIndex;
                        password.Focus();
                        typeof(PasswordBox).GetMethod("Select", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, [typeof(int), typeof(int)])
                            ?.Invoke(password, [caret, 0]);
                    }
                }
                swapping = false;
                ((Shape)reveal!.Content).SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse(show ? eye : eyeOff));
                AutomationProperties.SetName(reveal, show ? Loc.S("settingsproviders.hide_key") : Loc.S("settingsproviders.show_key"));
            }
            password.LostKeyboardFocus += (_, _) => { if (!swapping) SaveSecret(); };
            visible.LostKeyboardFocus += (_, _) => { if (!swapping) SaveSecret(); };
            Line(entry.QuotaSource == ProviderId.Custom ? Loc.S("settingsproviders.api_key_optional") : Loc.S("settingsproviders.api_key"), Field(inputs, keyHint, reveal));
            commitSecret = () => { SaveSecret(); return !dirty; };
        }

        if (entry.QuotaSource == ProviderId.Custom)
        {
            var (frame, code) = ScriptEditor.Create(entry.Script, _palette);
            AutomationProperties.SetAutomationId(code, "script-" + entry.InstanceId.ToString("N")); AutomationProperties.SetName(code, Loc.S("settingsproviders.quota_script"));
            void SaveCode() { if (S.Entry(entry.InstanceId) is { } current && current.Script != code.Text) Change(s => s.Entry(entry.InstanceId)!.Script = code.Text); }
            commitScript = SaveCode;
            code.IsKeyboardFocusWithinChanged += (_, _) => { if (!code.IsKeyboardFocusWithin) SaveCode(); };
            code.TextChanged += (_, _) => InvalidateTest();
            var codeLabel = Line(Loc.S("common.code"), frame, 7)!; codeLabel.VerticalAlignment = VerticalAlignment.Top; codeLabel.Margin = new Thickness(16, 13, 16, 0);
            frame.Margin = new Thickness(0, 5, 6, 5);
        }

        var test = ActionButton(Loc.S("settingsproviders.test_connection"), () => { }); test.Style = (Style)FindResource("SettingsOutlineButton");
        test.Height = 34; test.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetAutomationId(test, "test-source-" + entry.InstanceId.ToString("N"));
        test.Click += async (_, _) =>
        {
            if (!commitSite()) return;
            commitScript();
            if (!commitSecret() || S.Entry(entry.InstanceId) is not { } current) return;
            _sourceTestCancellation?.Cancel();
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_app.Lifetime.Token); _sourceTestCancellation = cancellation;
            var configuration = current.ConfigurationKey;
            test.IsEnabled = false; test.Content = Loc.S("settingsproviders.testing"); result.Visibility = Visibility.Collapsed;
            try
            {
                var response = await _app.Usage.TestProviderAsync(current, cancellation.Token);
                if (cancellation.IsCancellationRequested || S.Entry(entry.InstanceId)?.ConfigurationKey != configuration) return;
                result.Children.Clear(); result.Visibility = Visibility.Visible;
                var snapshot = response.Snapshot;
                result.Children.Add(TextLine(snapshot.StatusLabel + Loc.S("settingsproviders.s", response.Seconds), 12, TextPrimary, FontWeights.SemiBold));
                string separator = Loc.S("common.text_8");
                var explanation = snapshot.Status.StartsWith(snapshot.StatusLabel + separator, StringComparison.Ordinal) ? snapshot.Status[(snapshot.StatusLabel.Length + separator.Length)..] : snapshot.Status;
                if (explanation.Length > 0 && explanation != snapshot.StatusLabel)
                { var description = TextLine(explanation, 11.5, TextSecondary); description.TextWrapping = TextWrapping.Wrap; description.Margin = new Thickness(0, 3, 0, 0); result.Children.Add(description); }
                if (snapshot.LiveQuota && snapshot.Details.Count > 0)
                { var details = TextLine(string.Join("\n", snapshot.Details.Select(p => p.Key + Loc.S("common.text_7") + p.Value)), 11.5, TextSecondary); details.TextWrapping = TextWrapping.Wrap; result.Children.Add(details); }
                if (response.Logs.Count > 0) { var logs = TextLine(string.Join("\n", response.Logs), 11.5, TextSecondary); logs.TextWrapping = TextWrapping.Wrap; result.Children.Add(logs); }
            }
            catch (OperationCanceledException) { }
            finally { test.Content = Loc.S("settingsproviders.test_connection"); test.IsEnabled = true; if (_sourceTestCancellation == cancellation) _sourceTestCancellation = null; cancellation.Dispose(); }
        };
        Line("", test);
        Line("", result);
        return grid;
    }

    private FrameworkElement RingDetails(AppEntry entry)
    {
        var grid = AppColumns();
        Guid id = entry.InstanceId;
        var snapshot = DashboardUsage.Quota(entry, _app.MainPanel.Snapshots);
        var choices = QuotaRing.Choices(snapshot);
        _ringChoices[id] = RingChoices(entry);
        void Line(string label, Func<string>? help, FrameworkElement control, bool top = false)
        {
            var line = new Grid();
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "SourceLabel" });
            line.ColumnDefinitions.Add(new ColumnDefinition());
            var caption = TextLine(label, 12, TextSecondary);
            FrameworkElement heading = help is null ? caption : new HelpHeading(caption, SmallHelp(label, help));
            heading.Margin = new Thickness(16, 0, 16, 0); heading.MinWidth = 52; heading.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(top ? new Grid { Height = 38, VerticalAlignment = VerticalAlignment.Top, Children = { heading } } : heading);
            Grid.SetColumn(control, 1); line.Children.Add(control);
            line.Margin = new Thickness(0, 5, 0, 5);
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(line, grid.RowDefinitions.Count - 1); Grid.SetColumn(line, 1); Grid.SetColumnSpan(line, 6); grid.Children.Add(line);
        }
        string Name(UsageMetric metric) => metric.Kind == MetricKind.Text ? metric.Label : UI.QuotaLabel(new Quota(metric.Label, 0, null, metric.Window));
        string Label(string quota) => choices.FirstOrDefault(metric => metric.Id == quota) is { } metric ? Name(metric)
            : UI.QuotaLabel(new Quota(quota, 0, null)) + Loc.S("settingsproviders.no_data");
        ComboBox Combo(string name, List<(string Id, string Label)> options, string selected, Action<string> choose)
        {
            var box = new ComboBox { Width = 140, Style = (Style)FindResource("SettingsCombo"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left,
                ItemsSource = options.Select(option => option.Label).ToList(), SelectedIndex = Math.Max(0, options.FindIndex(option => option.Id == selected)) };
            AutomationProperties.SetName(box, entry.Name + " " + name); PopupMotion.Attach(box);
            box.DropDownClosed += (_, _) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, QuotasChanged);
            box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0 && options[box.SelectedIndex].Id != selected) choose(options[box.SelectedIndex].Id); };
            return box;
        }
        TextBlock Note(string text) { var note = TextLine(text, 11.5, TextTertiary); note.VerticalAlignment = VerticalAlignment.Center; note.TextWrapping = TextWrapping.Wrap; return note; }

        bool hasAccount = ProviderCatalog.HasAccountBalance(entry.QuotaSource);
        void Targets()
        {
            var items = choices.Where(metric => QuotaRing.IsAccountBalance(metric) && hasAccount || QuotaRing.TakesTarget(metric))
                .Select(metric => (Account: QuotaRing.IsAccountBalance(metric) && hasAccount, metric.Id, Name: Name(metric))).ToList();
            if (hasAccount && snapshot.Metrics.Count == 0) items.Insert(0, (true, "", Loc.S("settingsproviders.account_balance")));
            if (items.Count == 0) return;
            var panel = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var item in items)
            {
                var pair = new Grid { Margin = new Thickness(0, 2, 24, 2) };
                pair.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "TargetName" });
                pair.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var name = Note(item.Name); name.Margin = new Thickness(0, 0, 8, 0);
                var field = Field(item.Account, item.Id, item.Name); Grid.SetColumn(field, 1);
                pair.Children.Add(name); pair.Children.Add(field);
                panel.Children.Add(pair);
            }
            Line(Loc.S("settingsproviders.targets"), () => Loc.S("settingsproviders.the_amount_entered_counts_as_100"), panel, top: true);
        }
        FrameworkElement Field(bool account, string quota, string name)
        {
            static string Format(decimal? value) => value?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";
            decimal? Saved() => S.Entry(id) is not { } current ? null : account ? current.BalanceTarget : current.QuotaTargets.TryGetValue(quota, out var value) ? value : null;
            var input = new TextBox { Style = (Style)FindResource("SettingsNumber"), TextAlignment = TextAlignment.Left, FontSize = 12.5, MaxLength = 20,
                VerticalAlignment = VerticalAlignment.Center, Text = Format(Saved()) };
            AutomationProperties.SetName(input, entry.Name + " " + name + (account ? Loc.S("settingsproviders.target_balance") : Loc.S("settingsproviders.target")));
            var hint = TextLine(Loc.S("settingshotkeys.not_set"), 12.5, TextTertiary);
            hint.VerticalAlignment = VerticalAlignment.Center; hint.IsHitTestVisible = false; hint.Margin = new Thickness(5, 0, 0, 0);
            var content = new Grid(); content.Children.Add(hint); content.Children.Add(input);
            var field = new Border { Child = content, Width = 110, Height = 34, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 0, 10, 0),
                Background = UI.Brush(_palette.Input), BorderBrush = UI.Brush(_palette.InputBorder), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
            FieldFocus(field, field, () => UI.Brush(_palette.InputBorder));
            field.MouseLeftButtonDown += (_, e) => { input.Focus(); e.Handled = true; };
            void Hint() => hint.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            void Commit()
            {
                if (S.Entry(id) is null) return;
                var text = input.Text.Trim().TrimStart('¥', '￥', '$').Replace(",", "").Replace("，", "").Replace('．', '.').Trim();
                decimal? value = null;
                if (text.Length > 0)
                {
                    if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed) || parsed <= 0 || parsed > AppPresets.MaximumBalanceTarget)
                    {
                        SaveStatus(account ? Loc.S("settingsproviders.the_target_balance_must_be_an")
                            : Loc.S("settingsproviders.the_target_must_be_an_amount"), true);
                        input.Text = Format(Saved()); Hint();
                        return;
                    }
                    value = decimal.Round(parsed, 2, MidpointRounding.AwayFromZero);
                }
                if (value != Saved())
                    Change(s =>
                    {
                        var changed = s.Entry(id)!;
                        if (account) { changed.BalanceTarget = value; return; }
                        var targets = new Dictionary<string, decimal>(changed.QuotaTargets);
                        if (value is { } amount) targets[quota] = amount; else targets.Remove(quota);
                        changed.QuotaTargets = targets;
                    });
                input.Text = Format(value); Hint();
            }
            input.TextChanged += (_, _) => Hint();
            input.LostKeyboardFocus += (_, _) => Commit();
            input.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
                else if (e.Key == Key.Escape) { input.Text = Format(Saved()); Hint(); e.Handled = true; }
            };
            Hint();
            return field;
        }
        Targets();

        void BesideRing()
        {
            if (!S.ShowsQuotaDetails) return;
            List<(string Id, string Label)> options = [.. QuotaRing.DetailChoices(snapshot).Select(metric => (metric.Id, Name(metric)))];
            foreach (var saved in entry.CompactQuotas)
                if (options.All(option => !string.Equals(option.Id, saved, StringComparison.Ordinal))) options.Add((saved, Label(saved)));
            if (options.Count <= 1 && entry.CompactQuotas.Count == 0) return;
            var chips = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var selected = entry.CompactQuotas.ToHashSet(StringComparer.Ordinal);
            foreach (var (metricId, metricLabel) in options)
            {
                var chip = new ToggleButton { Style = (Style)FindResource("SettingsPickChip"), Content = new BrowserLabel { Text = metricLabel, VerticalAlignment = VerticalAlignment.Center },
                    IsChecked = selected.Contains(metricId), Margin = new Thickness(0, 3, 8, 3) };
                AutomationProperties.SetName(chip, entry.Name + Loc.S("settingsproviders.beside_the_ring") + metricLabel);
                void Choose(bool on) => Change(s =>
                {
                    if (s.Entry(id) is not { } target) return;
                    var next = target.CompactQuotas.Where(quota => !string.Equals(quota, metricId, StringComparison.Ordinal)).ToList();
                    if (on) next.Add(metricId);
                    target.CompactQuotas = next;
                });
                chip.Checked += (_, _) => Choose(true); chip.Unchecked += (_, _) => Choose(false);
                chips.Children.Add(chip);
            }
            if (S.ShowsQuotaRings)
                Line(Loc.S("settingsproviders.beside_the_ring_2"), () => Loc.S("settingsproviders.chooses_which_quotas_are_written_beside"), chips, top: true);
            else
                Line(Loc.S("settingsproviders.quotas_shown"), () => Loc.S("settingsproviders.chooses_which_quotas_are_written_in"), chips, top: true);
        }

        void GroupOrder()
        {
            if (entry.QuotaSource is not (ProviderId.Claude or ProviderId.Antigravity)) return;
            var groups = QuotaRing.OrderGroups(choices, m => m.Label, entry.QuotaGroupOrder, entry.QuotaSource, m => m.Window)
                .Select(g => QuotaRing.GroupName(g[0].Label)).Where(name => name.Length > 0).ToList();
            if (groups.Count <= 1) return;
            const double gap = 8;
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            void Save(int from, int to)
            {
                if (from == to) return;
                var shown = groups.ToList();
                Change(s => { if (s.Entry(id) is { } target) target.QuotaGroupOrder = QuotaRing.MoveGroupOrder(target.QuotaGroupOrder, shown, from, to); });
                var moved = groups[from]; groups.RemoveAt(from); groups.Insert(to, moved);
            }
            foreach (var group in groups)
            {
                var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                content.Children.Add(Grip(TextTertiary));
                content.Children.Add(new BrowserLabel { Text = group, FontSize = 12.5, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                var chip = new GripHandle { Height = 32, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), Padding = new Thickness(8, 0, 10, 0),
                    Margin = new Thickness(0, 0, gap, 0), Child = content, Background = Brushes.Transparent, Cursor = Cursors.SizeWE, Focusable = true,
                    FocusVisualStyle = (Style)FindResource("SettingsFocus"), RenderTransform = new TranslateTransform() };
                chip.SetResourceReference(Border.BorderBrushProperty, "SettingsInputBorder");
                AutomationProperties.SetName(chip, Loc.S("settingsproviders.drag_or_press_alt_left_right", group));
                Border[] chips = []; double[] lefts = [], widths = [];
                int from = -1, target = -1; double grab = 0;
                void Begin(MouseButtonEventArgs e)
                {
                    chips = [.. row.Children.OfType<Border>()];
                    widths = [.. chips.Select(c => c.ActualWidth)];
                    lefts = new double[chips.Length];
                    for (int i = 1; i < chips.Length; i++) lefts[i] = lefts[i - 1] + widths[i - 1] + gap;
                    from = target = Array.IndexOf(chips, chip);
                    grab = e.GetPosition(row).X - lefts[from];
                    chip.Focus(); Panel.SetZIndex(chip, 2);
                    if (!chip.CaptureMouse()) { from = -1; Panel.SetZIndex(chip, 0); }
                }
                void Place(int to)
                {
                    var others = chips.Where((_, i) => i != from).ToList();
                    others.Insert(to, chips[from]);
                    double x = 0;
                    foreach (var other in others)
                    {
                        int i = Array.IndexOf(chips, other);
                        if (i != from) ((TranslateTransform)other.RenderTransform).X = x - lefts[i];
                        x += widths[i] + gap;
                    }
                }
                void End(bool commit)
                {
                    if (from < 0) return;
                    int start = from, end = target; from = -1;
                    if (chip.IsMouseCaptured) chip.ReleaseMouseCapture();
                    foreach (var other in chips) ((TranslateTransform)other.RenderTransform).X = 0;
                    Panel.SetZIndex(chip, 0);
                    if (!commit || end == start) return;
                    row.Children.Remove(chip); row.Children.Insert(end, chip);
                    Save(start, end);
                }
                chip.MouseLeftButtonDown += (_, e) => { Begin(e); e.Handled = true; };
                chip.MouseMove += (_, e) =>
                {
                    if (from < 0 || !chip.IsMouseCaptured) return;
                    double left = Math.Clamp(e.GetPosition(row).X - grab, 0, lefts[^1] + widths[^1] - widths[from]);
                    ((TranslateTransform)chip.RenderTransform).X = left - lefts[from];
                    int to = Enumerable.Range(0, chips.Length).Count(i => i < from ? left >= lefts[i] + widths[i] / 2 : i > from && left + widths[from] > lefts[i] + widths[i] / 2);
                    if (to != target) { target = to; Place(to); }
                };
                chip.MouseLeftButtonUp += (_, e) => { if (from >= 0) { End(true); e.Handled = true; } };
                chip.LostMouseCapture += (_, e) => { if (e.OriginalSource == chip) End(false); };
                chip.PreviewKeyDown += (_, e) =>
                {
                    if (Keyboard.Modifiers != ModifierKeys.Alt || e.Key != Key.System || e.SystemKey is not (Key.Left or Key.Right)) return;
                    int at = row.Children.IndexOf(chip), to = at + (e.SystemKey == Key.Right ? 1 : -1);
                    e.Handled = true;
                    if (to < 0 || to >= row.Children.Count) return;
                    row.Children.Remove(chip); row.Children.Insert(to, chip); chip.Focus();
                    Save(at, to);
                };
                row.Children.Add(chip);
            }
            Line(Loc.S("settingsproviders.group_order"), () => Loc.S("settingsproviders.drag_the_groups_to_set_their"), row);
        }

        if (!S.ShowsQuotaRings)
        {
            BesideRing();
            GroupOrder();
            return grid;
        }
        if (S.QuotaRingStyle == QuotaRingStyle.Single)
        {
            var account = choices.FirstOrDefault(QuotaRing.IsAccountBalance);
            List<(string Id, string Label)> options = [("", account is not null ? Name(account) : hasAccount && snapshot.Metrics.Count == 0 ? Loc.S("settingsproviders.account_balance") : Loc.S("settingsproviders.most_used")),
                .. choices.Where(metric => metric != account).Select(metric => (metric.Id, Name(metric)))];
            if (entry.SingleRingQuota.Length > 0 && choices.All(metric => metric.Id != entry.SingleRingQuota)) options.Add((entry.SingleRingQuota, Label(entry.SingleRingQuota)));
            string title = Loc.S("settingsproviders.ring_quota");
            Line(title, null, Combo(title, options, account is not null && entry.SingleRingQuota == account.Id ? "" : entry.SingleRingQuota,
                quota => { Change(s => s.Entry(id)!.SingleRingQuota = quota); RefreshAppRow(id); }));
            BesideRing();
            GroupOrder();
            return grid;
        }

        bool automatic = entry.RingQuotas.Count == 0;
        var slots = (automatic ? QuotaRing.Automatic(snapshot) : entry.RingQuotas).Take(QuotaRing.MaximumRings).ToList();
        List<(string Id, string Label)> quotas = [.. choices.Select(metric => (metric.Id, Name(metric)))];
        foreach (var saved in entry.RingQuotas) if (choices.All(metric => metric.Id != saved)) quotas.Add((saved, Label(saved)));
        if (quotas.Count == 0)
        {
            Line(Loc.S("settingsproviders.outer_ring"), null, Note(snapshot.Metrics.Count == 0 ? Loc.S("settingsproviders.can_be_chosen_once_quotas_are")
                : Loc.S("settingsproviders.this_source_has_no_quota_with")));
            BesideRing();
            return grid;
        }
        while (slots.Count < QuotaRing.MaximumRings) slots.Add("");
        string[] names = [Loc.S("settingsproviders.outer_ring"), Loc.S("settingsproviders.middle_ring"), Loc.S("settingsproviders.inner_ring")];
        for (int i = 0; i < QuotaRing.MaximumRings; i++)
        {
            int slot = i;
            List<(string Id, string Label)> options = [("", Loc.S("settingsproviders.none")), .. quotas];
            var box = Combo(names[slot], options, slots[slot], quota =>
            {
                var chosen = slots.ToList();
                int other = quota.Length > 0 ? chosen.IndexOf(quota) : -1;
                if (other >= 0 && other != slot) chosen[other] = chosen[slot];
                chosen[slot] = quota;
                var kept = QuotaRing.Slots(chosen);
                Change(s => s.Entry(id)!.RingQuotas = kept);
                RefreshAppRow(id);
            });
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(box);
            if (slot == 0)
            {
                var reset = ActionButton(Loc.S("settingsproviders.restore_defaults"), () =>
                {
                    if (S.Entry(id)?.RingQuotas.Count is not > 0) return;
                    Change(s => s.Entry(id)!.RingQuotas = []); RefreshAppRow(id);
                });
                reset.FontSize = 11; reset.Margin = new Thickness(12, 0, 0, 0); reset.VerticalAlignment = VerticalAlignment.Center;
                AutomationProperties.SetName(reset, entry.Name + Loc.S("settingsproviders.quota_rings_restore_defaults"));
                line.Children.Add(reset);
            }
            Line(names[slot], null, line);
        }
        BesideRing();
        GroupOrder();
        return grid;
    }

    private FrameworkElement OffPeakDetails(AppEntry entry)
    {
        var grid = AppColumns();
        string id = entry.InstanceId.ToString("N");
        void Line(string label, FrameworkElement control)
        {
            var line = new Grid();
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "SourceLabel" });
            line.ColumnDefinitions.Add(new ColumnDefinition());
            var heading = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 5, 16, 0), Height = 34, MinWidth = 52, VerticalAlignment = VerticalAlignment.Top };
            var caption = TextLine(label, 12, TextSecondary); caption.VerticalAlignment = VerticalAlignment.Center; heading.Children.Add(caption);
            line.Children.Add(heading);
            Grid.SetColumn(control, 1); line.Children.Add(control);
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(line, grid.RowDefinitions.Count - 1); Grid.SetColumn(line, 1); Grid.SetColumnSpan(line, 5); grid.Children.Add(line);
        }
        string Span(int start, int end) => OffPeakPeriod.Format(start) + " – " + (end <= start ? Loc.S("settingsproviders.next_day") : "") + OffPeakPeriod.Format(end);

        var periods = new StackPanel();
        for (int i = 0; i < entry.OffPeak.Count; i++)
        {
            int index = i;
            var saved = entry.OffPeak[index];
            var period = new Grid { Margin = new Thickness(0, 5, 0, 5), Height = 34 };
            period.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 380 });
            period.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            period.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var bar = new OffPeakBar(saved.Start, saved.End)
            {
                Track = UI.Brush(_palette.Border), Range = UI.Brush(entry.OffPeakColor.Length > 0 ? PanelTheme.Readable(entry.OffPeakColor) : PanelTheme.AppTheme(entry)), Knobs = Brushes.White,
                Outline = UI.Brush(_palette.Border), FocusRing = UI.Brush(_palette.Accent), Scale = UI.Brush(TextTertiary),
                VerticalAlignment = VerticalAlignment.Bottom
            };
            AutomationProperties.SetAutomationId(bar, "offpeak-bar-" + index + "-" + id);
            var times = TextLine(Span(saved.Start, saved.End), 12.5, TextPrimary); times.VerticalAlignment = VerticalAlignment.Center;
            times.Margin = new Thickness(16, 0, 0, 0);
            void Describe() => AutomationProperties.SetName(bar, Loc.S("settingsproviders.off_peak_period", index + 1) + Span(bar.Start, bar.End));
            Describe();
            bar.Moved += () => { times.Text = Span(bar.Start, bar.End); Describe(); };
            bar.Committed += () =>
            {
                if (S.Entry(entry.InstanceId)?.OffPeak.ElementAtOrDefault(index) is not { } current || current.Start == bar.Start && current.End == bar.End) return;
                Change(s => { var changed = s.Entry(entry.InstanceId)!.OffPeak[index]; changed.Start = bar.Start; changed.End = bar.End; });
            };
            Grid.SetColumn(times, 1);
            var cross = Stroke("M 0,0 L 8,8 M 8,0 L 0,8", 8, 8, TextSecondary);
            cross.SetBinding(Shape.StrokeProperty, new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1) });
            var remove = new Button { Style = (Style)FindResource("SettingsGlyphButton"), Content = cross, Width = 24, Height = 26, Padding = new Thickness(0),
                Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(remove, Loc.S("settingsproviders.remove_off_peak_period", index + 1));
            AutomationProperties.SetAutomationId(remove, "offpeak-remove-" + index + "-" + id);
            remove.Click += (_, _) => { Change(s => s.Entry(entry.InstanceId)!.OffPeak.RemoveAt(index)); RefreshAppRow(entry.InstanceId); };
            Grid.SetColumn(remove, 2);
            period.Children.Add(bar); period.Children.Add(times); period.Children.Add(remove);
            periods.Children.Add(period);
        }
        bool full = entry.OffPeak.Count >= AppPresets.MaximumOffPeakPeriods;
        var add = ActionButton("", () =>
        {
            Change(s => s.Entry(entry.InstanceId)!.OffPeak.Add(new OffPeakPeriod()));
            RefreshAppRow(entry.InstanceId);
        });
        add.HorizontalAlignment = HorizontalAlignment.Left; add.Height = 34; add.Margin = new Thickness(-10, 5, 0, 5); add.Padding = new Thickness(10, 0, 12, 0); add.IsEnabled = !full;
        var addContent = new StackPanel { Orientation = Orientation.Horizontal };
        addContent.Children.Add(Stroke("M 5,0 L 5,10 M 0,5 L 10,5", 10, 10, TextSecondary));
        var addLabel = TextLine(Loc.S("settingsproviders.add_period"), 12.5, TextSecondary); addLabel.Margin = new Thickness(8, 0, 0, 0); addLabel.VerticalAlignment = VerticalAlignment.Center;
        addContent.Children.Add(addLabel); add.Content = addContent;
        if (full) { add.ToolTip = Loc.S("settingsproviders.up_to_periods", AppPresets.MaximumOffPeakPeriods); ToolTipService.SetShowOnDisabled(add, true); }
        AutomationProperties.SetName(add, Loc.S("settingsproviders.add_off_peak_period")); AutomationProperties.SetAutomationId(add, "offpeak-add-" + id);
        periods.Children.Add(add);
        Line(Loc.S("settingsproviders.off_peak_time"), periods);

        if (entry.OffPeak.Count > 0)
        {
            var swatchLine = new StackPanel { Orientation = Orientation.Horizontal, Height = 34, Margin = new Thickness(0, 5, 0, 5) };
            void Swatch(string label, string key, string chosen, string shown, Action<AppEntry, string> apply)
            {
                var caption = TextLine(label, 12, TextSecondary); caption.VerticalAlignment = VerticalAlignment.Center;
                caption.Margin = new Thickness(swatchLine.Children.Count == 0 ? 0 : 20, 0, 8, 0);
                var swatch = ColorSwatch(entry.Name, Loc.S("settingsproviders.off_peak") + label, chosen.Length > 0 ? chosen : shown, chosen.Length == 0,
                    value => Change(s => apply(s.Entry(entry.InstanceId)!, value)), owner: entry.InstanceId);
                swatch.VerticalAlignment = VerticalAlignment.Center;
                AutomationProperties.SetAutomationId(swatch, "offpeak-" + key + "-" + id);
                swatchLine.Children.Add(caption); swatchLine.Children.Add(swatch);
            }
            Swatch(Loc.S("common.theme"), "theme", entry.OffPeakColor, entry.ThemeColor.Length > 0 ? entry.ThemeColor : PanelTheme.AppDefault(entry.QuotaSource), (e, v) => e.OffPeakColor = v);
            Swatch(Loc.S("common.warning_2"), "warning", entry.OffPeakWarningColor, entry.WarningColor.Length > 0 ? entry.WarningColor : PanelTheme.WarningDefault, (e, v) => e.OffPeakWarningColor = v);
            Swatch(Loc.S("common.critical"), "critical", entry.OffPeakCriticalColor, entry.CriticalColor.Length > 0 ? entry.CriticalColor : PanelTheme.CriticalDefault, (e, v) => e.OffPeakCriticalColor = v);
            Line(Loc.S("settingsproviders.off_peak_colors"), swatchLine);
        }
        return grid;
    }
}
