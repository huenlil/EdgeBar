using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using EdgeBar.Core;
namespace EdgeBar;

public sealed partial class SettingsWindow
{
    internal const int WeatherSettingsPage = 24;
    private Window? _addCity;

    internal void OpenWeatherAddCity()
    {
        if (FrontDialog() || _page != WeatherSettingsPage) return;
        Dispatcher.BeginInvoke(() => ShowAddCity(true), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void WeatherSettings()
    {
        var state = WeatherData.Load(() => S);
        var lifetime = new CancellationTokenSource();
        void Save() { try { _app.QueueSave(); } catch { } }
        void Notify() { foreach (var panel in _app.Panels) panel.WeatherSelectionChanged(); }

        SectionTitle(Loc.S("settingsweather.location"));
        var located = TextLine("", 11.5, TextSecondary);
        located.TextWrapping = TextWrapping.Wrap;
        bool failed = false;
        void ShowLocated()
        {
            if (failed) { located.Text = Loc.S("settingsweather.the_current_location_could_not_be"); return; }
            var city = state.LocatedCity ?? (state.TrySnapshot(state.AutoKey, out var cached) ? new City(cached.Name, 0, 0) : null);
            string how = WeatherData.LocatedByWindows ? Loc.S("settingsweather.found_by_windows_location") : Loc.S("settingsweather.estimated_from_the_network_address");
            bool known = state.LocatedCity is not null || WeatherData.Located;
            if (city is null || City.FirstOf(city.Name) is "" or "当前位置")
            {
                located.Text = state.LocatedCity is not null ? Loc.S("common.current_location") + " · " + how : Loc.S("settingsweather.not_located_yet");
                return;
            }
            var (name, parent) = WeatherView.PlaceNames(city.Name);
            string place = Loc.T(parent.Length > 0 ? parent + " " + name : name, parent.Length > 0 ? name + ", " + parent : name);
            located.Text = known ? place + " · " + how : place;
        }
        ShowLocated();
        var useLocation = SwitchRow(Loc.S("settingsweather.use_current_location"), located, S.Weather.UseLocation, value =>
        {
            Change(s => { s.Weather.UseLocation = value; if (!value && s.WeatherSelected < 0 && s.WeatherCities.Count > 0) s.WeatherSelected = 0; }, PanelRefresh.None);
            Notify();
        });
        var cityRows = new StackPanel();
        var add = ActionButton(Loc.S("settingsweather_addcity.add_city"), ShowAddCity);
        add.Style = (Style)FindResource("SettingsOutlineButton");
        add.HorizontalAlignment = HorizontalAlignment.Left;
        var addRow = new Border { Child = add, Padding = new Thickness(0, 10, 0, 10) };
        void FillCities()
        {
            cityRows.Children.Clear();
            var movable = new StackPanel();
            const double height = 45;
            foreach (var city in state.Cities.ToList())
            {
                var row = new Grid { Height = height, Background = Brushes.Transparent };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var grip = new GripHandle { Width = 22, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, HorizontalAlignment = HorizontalAlignment.Left, Child = Grip(TextTertiary) };
                row.Children.Add(grip);
                var levels = City.SplitLevels(city.Name);
                var words = new StackPanel { Orientation = Orientation.Horizontal };
                var named = new WeatherInkText(TextLine(levels.FirstOrDefault() ?? city.Name, 13, TextPrimary, FontWeights.SemiBold));
                words.Children.Add(named);
                string above = string.Join(" · ", levels.Skip(1).Take(Math.Max(0, levels.Length - 2)));
                if (above.Length > 0)
                {
                    var parent = TextLine(above, 12, TextSecondary); parent.TextTrimming = TextTrimming.CharacterEllipsis;
                    words.Children.Add(new WeatherInkText(parent) { Margin = new Thickness(12, 0, 0, 0), BaselineWith = named });
                }
                Grid.SetColumn(words, 1); row.Children.Add(words);
                var remove = new Button { Style = (Style)FindResource("SettingsGlyphButton"), ToolTip = Loc.S("settingsweather.remove_city"), Width = 28, Height = 28, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
                var cross = Stroke("M 0,0 L 9,9 M 9,0 L 0,9", 9, 9, TextSecondary);
                cross.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
                remove.Content = cross;
                AutomationProperties.SetName(remove, Loc.S("settingsweather.remove") + city.Name);
                remove.Click += (_, _) =>
                {
                    int at = state.Cities.IndexOf(city);
                    if (at < 0) return;
                    state.Cities.RemoveAt(at);
                    if (state.Selected == at) state.Selected = S.Weather.UseLocation || state.Cities.Count == 0 ? -1 : 0;
                    else if (state.Selected > at) state.Selected--;
                    Save(); Notify(); FillCities();
                };
                Grid.SetColumn(remove, 2); row.Children.Add(remove);
                var frame = new Border { Child = row, Height = height, Tag = city, RenderTransform = new TranslateTransform(), BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 1, 0, 0), Background = Brushes.Transparent };
                movable.Children.Add(frame);
                AttachDrag(grip, city.Name, () => movable, height, list =>
                {
                    var current = state.Selected >= 0 && state.Selected < state.Cities.Count ? state.Cities[state.Selected] : null;
                    state.Cities = list.Children.OfType<Border>().Select(item => (City)item.Tag).ToList();
                    state.Selected = current is null ? -1 : state.Cities.IndexOf(current);
                    Save(); Notify();
                });
            }
            cityRows.Children.Add(movable);
            add.IsEnabled = state.Cities.Count < AppSettings.MaxWeatherCities;
            ToolTipService.SetShowOnDisabled(add, true);
            add.ToolTip = add.IsEnabled ? null : Loc.S("settingsweather_addcity.at_most_cities_can_be_saved", AppSettings.MaxWeatherCities);
            addRow.BorderBrush = UI.Brush(_palette.RowDivider); addRow.BorderThickness = new Thickness(0, state.Cities.Count > 0 ? 1 : 0, 0, 0);
        }
        Action fillRows = FillCities;
        _fillWeatherCities = fillRows;
        FillCities();
        var group = new StackPanel();
        group.Children.Add(useLocation);
        group.Children.Add(cityRows);
        group.Children.Add(addRow);
        Target.Children.Add(new Border { Child = group, BorderBrush = UI.Brush(Divider), BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 0, 0, 28) });

        var preview = new Border { Height = 64, CornerRadius = new CornerRadius(8), Background = UI.Brush(_palette.Inset), Margin = new Thickness(0, 0, 0, 8), IsHitTestVisible = false };

        SectionTitle(Loc.S("settingsweather.display"));
        string[] backdropOptions =
        [
            Loc.S("settingsweather.auto_infer_from_location"),
            Loc.S("settingsweather.classic_hills"),
            Loc.S("settingsweather.alpine_peaks"),
            Loc.S("settingsweather.karst_hills"),
            Loc.S("settingsweather.coastal_bay"),
            Loc.S("settingsweather.riverside_lake"),
            Loc.S("settingsweather.city_skyline"),
            Loc.S("settingsweather.pine_ridge"),
            Loc.S("settingsweather.desert_dunes"),
            Loc.S("settingsweather.open_plain"),
            Loc.S("settingsweather.volcanic_cone"),
            Loc.S("settingsweather.tropical_bay"),
            Loc.S("settingsweather.historic_roofs"),
            Loc.S("settingsweather.canyon_mesa"),
            Loc.S("settingsweather.savanna_steppe"),
            Loc.S("settingsweather.polar_icefield"),
        ];
        Group(WeatherStyleRow(() => { Notify(); FillPreview(); }),
            Row(Loc.S("settingsweather.dot_matrix_sky_backdrop"),
                ProfileCombo(Loc.S("settingsweather.dot_matrix_sky_backdrop"), backdropOptions,
                    (int)S.Weather.DotBackdrop,
                    index => { Change(s => s.Weather.DotBackdrop = (WeatherDotBackdropMode)index); Notify(); }, 188),
                Note(Loc.S("settingsweather.dot_matrix_sky_style_automatically_adapt"))),
            Row(Loc.S("settingsweather.temperature_unit"), ProfileCombo(Loc.S("settingsweather.temperature_unit"), [Loc.S("settingsweather.celsius_c"), Loc.S("settingsweather.fahrenheit_f")],
                (int)S.Weather.Temperature, index => { Change(s => s.Weather.Temperature = (TemperatureUnit)index); FillPreview(); }, 160)),
            Row(Loc.S("settingsweather.wind_speed_unit"), ProfileCombo(Loc.S("settingsweather.wind_speed_unit"), [Loc.S("settingsweather.beaufort_scale"), "km/h", "m/s", "mph"],
                (int)S.Weather.Wind, index => Change(s => s.Weather.Wind = (WindUnit)index), 160)));

        SectionTitle(Loc.S("common.when_collapsed"), ActionButton(Loc.S("settingsweather.add_weather_in_collapsed_view"), () => ShowPage(1)));
        AutomationProperties.SetName(preview, Loc.S("settingsagenda.preview_of_the_island"));
        void FillPreview()
        {
            var look = PanelTheme.Main;
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var clock = UI.Centered(DateTime.Now.ToString("HH:mm"), 12.5, look.Secondary);
            row.Children.Add(new WeatherInkText(clock) { Height = 16 });
            var badge = CompactWeatherBadge.Build(Loc.S("settingsweather.san_francisco_california"), 13, 12, 2, true, S.Weather, 1, look.Primary, look.Secondary, new WeatherInks(look));
            badge.Margin = new Thickness(14, 0, 0, 0);
            row.Children.Add(badge);
            preview.Child = new Border
            {
                Background = UI.Brush(look.Hex("surface")), CornerRadius = new CornerRadius(16), Height = 32, Padding = new Thickness(14, 0, 14, 0),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = row
            };
        }
        FillPreview();
        Target.Children.Add(preview);
        Group(Toggle(Loc.S("settingsweather.place_name"), S.Weather.CompactCity, value => { Change(s => s.Weather.CompactCity = value); FillPreview(); }),
            Toggle(Loc.S("settingsweather.condition"), S.Weather.CompactCondition, value => { Change(s => s.Weather.CompactCondition = value); FillPreview(); }),
            Row(Loc.S("common.temperature"), ProfileCombo(Loc.S("common.temperature"), [Loc.S("settingsweather.actual"), Loc.S("settingsweather.feels_like")],
                S.Weather.CompactFeelsLike ? 1 : 0, index => { Change(s => s.Weather.CompactFeelsLike = index == 1); FillPreview(); }, 160)));

        SectionTitle(Loc.S("settingsweather.alerts"));
        Group(SwitchRow(Loc.S("settingsweather.weather_warnings"), Note(Loc.S("settingsweather.when_a_new_warning_is_issued")),
                S.Weather.Warnings, value => { Change(s => s.Weather.Warnings = value, PanelRefresh.None); Notify(); }),
            SwitchRow(Loc.S("settingsweather.rain_alerts"), Note(Loc.S("settingsweather.once_when_rain_or_snow_is")),
                S.Weather.RainAlerts, value => { Change(s => s.Weather.RainAlerts = value, PanelRefresh.None); Notify(); }));

        SectionTitle(Loc.S("settingsweather.data_source"));
        string ReadSavedCwaKey()
        {
            try { return _app.Secrets.Read(CwaSource.SecretId).Trim(); }
            catch { return ""; }
        }
        bool hasCwaKey = ReadSavedCwaKey().Length > 0;
        string cwaEmptyHint = Loc.S("settingsweather.enter_your_cwa_api_key_cwa");
        string cwaSavedHint = Loc.S("settingsweather.stored_encrypted_locally_enter_a_new");

        var cwaPassword = new PasswordBox
        {
            FontSize = 12.5, MaxLength = 512, Padding = new Thickness(0), BorderThickness = new Thickness(0),
            Background = Brushes.Transparent, Foreground = UI.Brush(TextPrimary), CaretBrush = UI.Brush(_palette.Accent),
            VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0)
        };
        AutomationProperties.SetName(cwaPassword, Loc.S("settingsweather.cwa_api_key"));
        var cwaVisible = new TextBox
        {
            FontSize = 12.5, MaxLength = 512, Padding = new Thickness(0), BorderThickness = new Thickness(0),
            Background = Brushes.Transparent, Foreground = UI.Brush(TextPrimary), CaretBrush = UI.Brush(_palette.Accent),
            VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0),
            Visibility = Visibility.Collapsed
        };
        AutomationProperties.SetName(cwaVisible, Loc.S("settingsweather.cwa_api_key"));
        var cwaHint = TextLine(hasCwaKey ? cwaSavedHint : cwaEmptyHint, 12, TextTertiary);
        cwaHint.VerticalAlignment = VerticalAlignment.Center;
        cwaHint.IsHitTestVisible = false;
        cwaHint.TextTrimming = TextTrimming.CharacterEllipsis;
        var cwaInputs = new Grid();
        cwaInputs.Children.Add(cwaPassword);
        cwaInputs.Children.Add(cwaVisible);
        cwaInputs.Children.Add(cwaHint);

        bool cwaSyncing = false;
        void EditCwa(string value, bool fromPassword)
        {
            if (cwaSyncing) return;
            cwaSyncing = true;
            if (fromPassword) cwaVisible.Text = value; else cwaPassword.Password = value;
            cwaSyncing = false;
            cwaHint.Visibility = value.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        cwaPassword.PasswordChanged += (_, _) => EditCwa(cwaPassword.Password, true);
        cwaVisible.TextChanged += (_, _) => EditCwa(cwaVisible.Text, false);

        const string eye = "M 1,6 C 3.5,0.5 12.5,0.5 15,6 C 12.5,11.5 3.5,11.5 1,6 Z M 8,4 A 2,2 0 1 1 8,8 A 2,2 0 1 1 8,4 Z";
        const string eyeOff = eye + " M 2.5,0.5 L 13.5,11.5";
        Button? cwaReveal = null;
        cwaReveal = GlyphButton(eyeOff, 16, 12, Loc.S("settingsweather.show_key"), () =>
        {
            bool show = cwaVisible.Visibility != Visibility.Visible;
            cwaSyncing = true;
            if (cwaPassword.Password.Length == 0 && show && ReadSavedCwaKey() is { Length: > 0 } existing)
            {
                cwaPassword.Password = existing;
                cwaVisible.Text = existing;
            }
            else if (!show && cwaPassword.Password == ReadSavedCwaKey())
            {
                cwaPassword.Clear();
                cwaVisible.Clear();
            }
            cwaSyncing = false;
            cwaHint.Visibility = cwaPassword.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            cwaVisible.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            cwaPassword.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            if (cwaReveal!.Content is Shape glyph) glyph.SetValue(Path.DataProperty, Geometry.Parse(show ? eye : eyeOff));
        });
        cwaReveal.Width = 28; cwaReveal.Height = 28; cwaReveal.Focusable = false; cwaReveal.ToolTip = null;
        if (cwaReveal.Content is Shape revealShape) revealShape.StrokeThickness = 1.2;

        var cwaBox = new Grid { Height = 32 };
        cwaBox.ColumnDefinitions.Add(new ColumnDefinition());
        cwaBox.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cwaBox.Children.Add(cwaInputs);
        Grid.SetColumn(cwaReveal, 1);
        cwaBox.Children.Add(cwaReveal);
        var cwaField = new Border
        {
            Background = UI.Brush(_palette.Input), BorderBrush = UI.Brush(_palette.InputBorder), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 0, 4, 0), Child = cwaBox
        };

        var cwaStatus = TextLine(hasCwaKey ? Loc.S("settingsweather.api_key_saved_taiwan_locations_prioritiz") : "", 11.5, TextSecondary);
        cwaStatus.TextWrapping = TextWrapping.Wrap;
        cwaStatus.Visibility = hasCwaKey ? Visibility.Visible : Visibility.Collapsed;
        void ShowCwaStatus(string message, bool isError = false)
        {
            cwaStatus.Text = message;
            cwaStatus.Foreground = UI.Brush(isError ? (_palette.Dark ? "#F0A6AA" : "#B12E3A") : TextSecondary);
            cwaStatus.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        }

        void CommitCwaKey(string raw)
        {
            try
            {
                string trimmed = raw.Trim();
                _app.Secrets.Write(CwaSource.SecretId, trimmed);
                CwaSource.NotifyKeyChanged();
                WeatherData.ReleaseCachedSnapshots();
                hasCwaKey = trimmed.Length > 0;
                cwaSyncing = true;
                cwaPassword.Clear();
                cwaVisible.Clear();
                cwaSyncing = false;
                cwaVisible.Visibility = Visibility.Collapsed;
                cwaPassword.Visibility = Visibility.Visible;
                cwaHint.Text = hasCwaKey ? cwaSavedHint : cwaEmptyHint;
                cwaHint.Visibility = Visibility.Visible;
                ShowCwaStatus(hasCwaKey
                    ? Loc.S("settingsweather.api_key_saved_taiwan_locations_will")
                    : Loc.S("settingsweather.api_key_cleared_reverted_to_open"));
                Notify();
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException)
            {
                ShowCwaStatus(Loc.S("settingsweather.failed_to_save_api_key_check"), isError: true);
            }
        }

        var cwaSave = ActionButton(Loc.S("settingsmonitor.save"), () => CommitCwaKey(cwaPassword.Password), primary: true);
        var cwaClear = ActionButton(Loc.S("settingsfilter_ui.clear"), () => CommitCwaKey(""));
        cwaClear.Style = (Style)FindResource("SettingsOutlineButton");
        Button? cwaTest = null;
        cwaTest = ActionButton(Loc.S("settingsweather.test"), async () =>
        {
            string key = cwaPassword.Password.Trim();
            if (key.Length == 0) key = ReadSavedCwaKey();
            if (key.Length == 0)
            {
                ShowCwaStatus(Loc.S("settingsweather.enter_or_save_a_cwa_api"), isError: true);
                return;
            }
            cwaTest!.IsEnabled = false;
            ShowCwaStatus(Loc.S("settingsweather.testing_connection"));
            try
            {
                var (ok, status, station) = await CwaSource.TestKeyAsync(key, lifetime.Token);
                if (lifetime.IsCancellationRequested) return;
                if (ok)
                    ShowCwaStatus(station is { Length: > 0 }
                        ? Loc.S("settingsweather.connected_station", station)
                        : Loc.S("settingsweather.connected"));
                else
                    ShowCwaStatus(status is 401 or 403
                        ? Loc.S("settingsweather.invalid_or_unauthorized_key_http", status)
                        : Loc.S("settingsweather.connection_failed_status", status), isError: true);
            }
            catch (OperationCanceledException) { }
            finally { if (cwaTest is not null) cwaTest.IsEnabled = true; }
        });
        cwaTest.Style = (Style)FindResource("SettingsOutlineButton");
        cwaPassword.KeyDown += (_, e) => { if (e.Key == Key.Enter) CommitCwaKey(cwaPassword.Password); };
        cwaVisible.KeyDown += (_, e) => { if (e.Key == Key.Enter) CommitCwaKey(cwaVisible.Text); };

        var cwaActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        cwaSave.Margin = new Thickness(0, 0, 8, 0);
        cwaTest.Margin = new Thickness(0, 0, 8, 0);
        cwaActions.Children.Add(cwaSave);
        cwaActions.Children.Add(cwaTest);
        cwaActions.Children.Add(cwaClear);

        var cwaPortal = Link(Loc.S("settingsweather.get_free_api_key"), CwaSource.ApiPortalUrl);
        cwaPortal.HorizontalAlignment = HorizontalAlignment.Left;
        var cwaControlRow = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        cwaControlRow.ColumnDefinitions.Add(new ColumnDefinition());
        cwaControlRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cwaControlRow.Children.Add(cwaField);
        cwaActions.Margin = new Thickness(10, 0, 0, 0);
        Grid.SetColumn(cwaActions, 1);
        cwaControlRow.Children.Add(cwaActions);

        var cwaHeaderRow = new Grid();
        cwaHeaderRow.ColumnDefinitions.Add(new ColumnDefinition());
        cwaHeaderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cwaHeaderRow.Children.Add(TextLine(Loc.S("settingsweather.taiwan_cwa_api_key"), 13, TextPrimary, FontWeights.SemiBold));
        Grid.SetColumn(cwaPortal, 1);
        cwaHeaderRow.Children.Add(cwaPortal);

        var cwaPanel = new StackPanel { Margin = new Thickness(0, 12, 0, 12) };
        cwaPanel.Children.Add(cwaHeaderRow);
        var cwaDesc = Note(Loc.S("settingsweather.when_configured_taiwan_locations_automat"));
        cwaDesc.Margin = new Thickness(0, 4, 0, 0);
        cwaPanel.Children.Add(cwaDesc);
        cwaPanel.Children.Add(cwaControlRow);
        cwaStatus.Margin = new Thickness(0, 8, 0, 0);
        cwaPanel.Children.Add(cwaStatus);
        Group(cwaPanel);

        async Task LocateAsync()
        {
            try
            {
                var city = await WeatherData.LocateAsync(S.Weather, lifetime.Token);
                if (lifetime.IsCancellationRequested) return;
                if (city is null) { failed = true; ShowLocated(); return; }
                state.LocatedCity = city;
                WeatherLive.Located(city);
                ShowLocated();
            }
            catch (Exception) when (!lifetime.IsCancellationRequested) { failed = true; ShowLocated(); }
            catch { }
        }
        if (S.Weather.UseLocation) _ = LocateAsync();
        cityRows.Unloaded += (_, _) => { lifetime.Cancel(); lifetime.Dispose(); if (ReferenceEquals(_fillWeatherCities, fillRows)) _fillWeatherCities = null; };
    }

    private Action? _fillWeatherCities;

    private TextBlock Note(string text)
    {
        var note = TextLine(text, 11.5, TextSecondary);
        note.TextWrapping = TextWrapping.Wrap;
        return note;
    }

    private Grid SwitchRow(string title, TextBlock note, bool value, Action<bool> changed)
    {
        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = value, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, title);
        toggle.Checked += (_, _) => changed(true); toggle.Unchecked += (_, _) => changed(false);
        return Row(title, toggle, note);
    }

    private FrameworkElement WeatherStyleRow(Action notify)
    {
        var title = Loc.S("settingsweather.view_style");
        var options = new UniformGrid { Columns = 2, Width = 216 };
        foreach (var (style, label) in new[] { (WeatherViewStyle.Standard, Loc.S("settingsweather.classic")), (WeatherViewStyle.DotMatrix, Loc.S("settingsweather.dot_matrix")) })
        {
            var option = new RadioButton { Content = label, Style = (Style)FindResource("SettingsSegment"), GroupName = "WeatherStyle", IsChecked = S.Weather.Style == style };
            AutomationProperties.SetName(option, title + " · " + label);
            option.Checked += (_, _) => { Change(s => s.Weather.Style = style); notify(); };
            options.Children.Add(option);
        }
        return Row(title, SegmentBorder(options));
    }

    private void WeatherSizeControls()
    {
        bool dot = S.Weather.Style == WeatherViewStyle.DotMatrix;
        var dimensions = new Grid { Margin = new Thickness(0, 8, 0, 0) }; dimensions.ColumnDefinitions.Add(new()); dimensions.ColumnDefinitions.Add(new());
        var width = Dimension(Loc.S("common.width"), dot ? S.WeatherDotWidth : S.WeatherWidth, 440, 1200,
            value => Resize(s => { if (s.Weather.Style == WeatherViewStyle.DotMatrix) s.WeatherDotWidth = value; else s.WeatherWidth = value; }, PanelPage.Weather));
        width.Margin = new Thickness(0, 0, 20, 0); dimensions.Children.Add(width);
        var height = Dimension(Loc.S("common.height"), dot ? S.WeatherDotHeight : S.WeatherHeight, 140, 400,
            value => Resize(s => { if (s.Weather.Style == WeatherViewStyle.DotMatrix) s.WeatherDotHeight = value; else s.WeatherHeight = value; }, PanelPage.Weather));
        height.Margin = new Thickness(20, 0, 0, 0); Grid.SetColumn(height, 1); dimensions.Children.Add(height);
        Target.Children.Add(dimensions);
    }
}
