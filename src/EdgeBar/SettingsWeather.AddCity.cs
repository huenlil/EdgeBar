using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using EdgeBar.Core;
namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private const double AddCityListHeight = 340, AddCityRow = 50, AddCityCell = 30;

    private void ShowAddCity() => ShowAddCity(false);

    private void ShowAddCity(bool select)
    {
        if (FrontDialog()) return;
        _addCitySelects = select;
        var shell = SyncDialog(Loc.S("settingsweather_addcity.add_city"), 520);
        _addCity = shell.Window;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_app.Lifetime.Token);
        shell.Window.Closed += (_, _) => { stop.Cancel(); _addCity = null; };
        var box = FillAddCity(shell.Body, shell.Window.Close, stop.Token);
        shell.Window.Loaded += (_, _) => box.Focus();
        shell.Window.ShowModal();
    }

    private bool _addCitySelects;

    internal bool FrontDialog()
    {
        if (OwnedWindows.OfType<Window>().LastOrDefault(window => window.IsVisible) is not { } open) return false;
        if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
        open.Activate();
        return true;
    }

    private TextBox FillAddCity(StackPanel body, Action close, CancellationToken stop, string typed = "", PlaceAnswer? found = null)
    {
        var box = new TextBox { Style = (Style)FindResource("SettingsField"), Height = 34, Padding = new Thickness(30, 0, 30, 1.8), VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, Loc.S("settingsweather_addcity.search_for_a_city"));
        var glass = new Path { Data = Geometry.Parse("M 6.4,0.6 A 5.8,5.8 0 1 1 6.39,0.6 Z M 10.6,10.6 L 13.2,13.2"), Width = 14, Height = 14, Stretch = Stretch.None,
            Stroke = UI.Brush(TextTertiary), StrokeThickness = 1.2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), IsHitTestVisible = false };
        var turn = new RotateTransform();
        var spinner = new Path { Data = Geometry.Parse("M 8,1.6 A 6.4,6.4 0 1 1 1.6,8"), Stroke = (Brush)FindResource("SettingsAccent"), StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round,
            Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
            IsHitTestVisible = false, Visibility = Visibility.Collapsed, RenderTransformOrigin = new Point(.5, .5), RenderTransform = turn };
        body.Children.Add(new Grid { Children = { box, glass, spinner } });

        var list = new StackPanel();
        var results = new ScrollViewer { Style = (Style)FindResource("SettingsScrollViewer"), Content = list, Height = AddCityListHeight, Focusable = false, Margin = new Thickness(-8, 10, -8, 0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        NoticeFade.Foot(results, 28);
        body.Children.Add(results);

        var state = WeatherData.Load(() => S);
        var choices = new List<(Place Place, Action<bool> Choose, FrameworkElement Face)>();
        int rowCount = 0, chosen = -1;
        bool composing = false;
        void Searching(bool on)
        {
            spinner.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on && Soft.Enabled) turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(750)) { RepeatBehavior = RepeatBehavior.Forever });
            else { turn.BeginAnimation(RotateTransform.AngleProperty, null); turn.Angle = 0; }
        }
        void Message(string text)
        {
            list.Children.Clear(); choices.Clear(); rowCount = 0; chosen = -1;
            var words = TextLine(text, 12, TextSecondary); words.Margin = new Thickness(8, 8, 8, 0); words.TextWrapping = TextWrapping.Wrap;
            list.Children.Add(words);
        }
        bool Saved(Place place)
        {
            string name = place.ToCity().Name;
            return state.Cities.Any(city => string.Equals(city.Name, name, StringComparison.OrdinalIgnoreCase));
        }
        bool Addable(Place place) => place.Kind != PlaceKind.Province && !Saved(place);
        bool full = state.Cities.Count >= AppSettings.MaxWeatherCities;
        string fullNote = Loc.S("settingsweather_addcity.at_most_cities_can_be_saved", AppSettings.MaxWeatherCities);

        void Show(PlaceAnswer answer)
        {
            if (answer.Unavailable) { Message(Loc.S("settingsweather_addcity.search_is_unavailable_for_now")); return; }
            if (answer.Results.Places.Count == 0) { Message(Loc.S("settingsweather_addcity.no_place_of_this_name_was")); return; }
            list.Children.Clear(); choices.Clear(); chosen = -1;
            foreach (var place in answer.Results.Places) list.Children.Add(Row(place));
            rowCount = choices.Count;
            if (answer.Results.Below.Count > 0)
            {
                list.Children.Add(new Border { Height = 1, Margin = new Thickness(8), Background = UI.Brush(Divider) });
                var grid = new Grid();
                for (int column = 0; column < 5; column++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = column % 2 == 1 ? new GridLength(4) : new GridLength(1, GridUnitType.Star) });
                for (int i = 0; i < answer.Results.Below.Count; i++)
                {
                    if (i % 3 == 0) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(AddCityCell) });
                    var cell = Cell(answer.Results.Below[i]);
                    Grid.SetRow(cell, i / 3); Grid.SetColumn(cell, i % 3 * 2);
                    grid.Children.Add(cell);
                }
                list.Children.Add(grid);
            }
            int first = choices.FindIndex(choice => Addable(choice.Place));
            Choose(full ? -1 : first);
            results.ScrollToTop();
        }

        FrameworkElement Row(Place place)
        {
            bool saved = place.Kind != PlaceKind.Province && Saved(place);
            var grid = new Grid { Height = AddCityRow };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = TextLine(place.Name, 13, TextPrimary, FontWeights.SemiBold);
            var above = place.AboveLine.Length > 0 ? TextLine(place.AboveLine, 11.5, TextTertiary) : null;
            grid.Children.Add(TwoLines(name, above));
            var kind = new WeatherInkText(TextLine(saved ? Loc.S("settingsnotices_apps.added") : KindName(place), 11.5, TextTertiary)) { Margin = new Thickness(10, 0, 0, 0) };
            Grid.SetColumn(kind, 1); grid.Children.Add(kind);
            var enter = EnterKey();
            enter.Margin = new Thickness(10, 0, 0, 0); enter.Visibility = Visibility.Collapsed;
            Grid.SetColumn(enter, 2); grid.Children.Add(enter);
            var face = Face(grid, place, new Thickness(8, 0, 8, 0));
            AutomationProperties.SetName(face, (saved ? Loc.S("settingsnotices_apps.added_2") : "") + place.Name + (place.AboveLine.Length > 0 ? "，" + place.AboveLine : ""));
            choices.Add((place, on => enter.Visibility = on ? Visibility.Visible : Visibility.Collapsed, face));
            return face;
        }

        FrameworkElement Cell(Place place)
        {
            bool saved = Saved(place);
            var words = TextLine(place.Name, 13, saved ? TextTertiary : TextPrimary); words.TextTrimming = TextTrimming.CharacterEllipsis;
            var face = Face(new WeatherInkText(words) { Height = AddCityCell }, place, new Thickness(8, 0, 8, 0));
            AutomationProperties.SetName(face, (saved ? Loc.S("settingsnotices_apps.added_2") : "") + place.Name);
            if (saved) face.ToolTip = Loc.S("settingsnotices_apps.added");
            choices.Add((place, _ => { }, face));
            return face;
        }

        Border Face(FrameworkElement content, Place place, Thickness padding)
        {
            var face = new Border { Child = content, Padding = padding, CornerRadius = new CornerRadius(6), Background = Brushes.Transparent };
            if (!Addable(place)) return face;
            if (full) { face.Opacity = .5; face.ToolTip = fullNote; return face; }
            face.Cursor = Cursors.Hand;
            face.MouseEnter += (_, _) => Paint(face, true);
            face.MouseLeave += (_, _) => Paint(face, false);
            face.MouseLeftButtonUp += (_, _) => Add(place);
            return face;
        }
        void Paint(Border face, bool hover)
        {
            bool on = hover || chosen >= 0 && chosen < choices.Count && ReferenceEquals(choices[chosen].Face, face);
            if (on) face.SetResourceReference(Border.BackgroundProperty, "SettingsFillHover"); else face.Background = Brushes.Transparent;
        }
        void Choose(int index)
        {
            int before = chosen;
            chosen = index;
            if (before >= 0 && before < choices.Count) { choices[before].Choose(false); Paint((Border)choices[before].Face, choices[before].Face.IsMouseOver); }
            if (index < 0 || index >= choices.Count) return;
            choices[index].Choose(true);
            Paint((Border)choices[index].Face, true);
            choices[index].Face.BringIntoView();
        }

        void Add(Place place)
        {
            if (!Addable(place) || state.Cities.Count >= AppSettings.MaxWeatherCities) return;
            state.Cities.Add(place.ToCity());
            if (_addCitySelects) state.Selected = state.Cities.Count - 1;
            _app.QueueSave();
            foreach (var panel in _app.Panels) panel.WeatherSelectionChanged();
            _fillWeatherCities?.Invoke();
            close();
        }

        int Step(int from, bool down) => down
            ? from < 0 ? 0 : from < rowCount ? from + 1 : from + 3 < choices.Count ? from + 3 : from
            : from < 0 ? 0 : from <= rowCount ? from - 1 : from - 3 >= rowCount ? from - 3 : rowCount - 1;
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.ImeProcessed) composing = false;
            if (choices.Count == 0 || full) return;
            if (e.Key == Key.Enter) { if (chosen >= 0) Add(choices[chosen].Place); e.Handled = true; return; }
            if (e.Key is not (Key.Down or Key.Up)) return;
            e.Handled = true;
            int next = chosen;
            while (true)
            {
                int step = Step(next, e.Key == Key.Down);
                if (step == next || step < 0 || step >= choices.Count) return;
                next = step;
                if (Addable(choices[next].Place)) break;
            }
            if (next != chosen) Choose(next);
        };

        if (found is not null) { box.Text = typed; box.CaretIndex = typed.Length; Show(found); return box; }
        CancellationTokenSource? pending = null;
        TextCompositionManager.AddPreviewTextInputStartHandler(box, (_, _) => { composing = true; pending?.Cancel(); Searching(false); });
        TextCompositionManager.AddPreviewTextInputUpdateHandler(box, (_, _) => { composing = true; pending?.Cancel(); });
        TextCompositionManager.AddPreviewTextInputHandler(box, (_, _) =>
        {
            composing = false;
            Dispatcher.BeginInvoke(Search, System.Windows.Threading.DispatcherPriority.Input);
        });
        box.TextChanged += (_, _) => Search();
        async void Search()
        {
            pending?.Cancel(); pending?.Dispose(); pending = null;
            if (composing) return;
            pending = CancellationTokenSource.CreateLinkedTokenSource(stop);
            var token = pending.Token;
            string words = box.Text.Trim();
            if (words.Length == 0) { list.Children.Clear(); choices.Clear(); chosen = -1; rowCount = 0; Searching(false); return; }
            Searching(true);
            try
            {
                await Task.Delay(400, token);
                var answer = await PlaceFinder.Shared.SearchAsync(words, token);
                if (token.IsCancellationRequested) return;
                Show(answer);
            }
            catch (OperationCanceledException) { return; }
            catch { if (!token.IsCancellationRequested) Show(PlaceAnswer.Failed); }
            finally { if (!token.IsCancellationRequested) Searching(false); }
        }
        return box;
    }

    private static string KindName(Place place) => place.Kind switch
    {
        PlaceKind.City => Loc.S("settingsweather_addcity.city"),
        PlaceKind.County => Loc.S("settingsweather_addcity.district"),
        PlaceKind.Street => Loc.S("settingsweather_addcity.subdistrict"),
        PlaceKind.Town => Loc.S("settingsweather_addcity.town"),
        PlaceKind.Village => Loc.S("settingsweather_addcity.village"),
        PlaceKind.Province => place.Name.EndsWith("自治区", StringComparison.Ordinal) ? Loc.S("settingsweather_addcity.region") : Loc.S("settingsweather_addcity.province"),
        _ => place.Country
    };

    private Border EnterKey()
    {
        var words = TextLine("Enter", 11, TextSecondary);
        var key = new Border { Child = new WeatherInkText(words) { Height = 18 }, Padding = new Thickness(6, 0, 6, 0), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        key.SetResourceReference(Border.BackgroundProperty, "SettingsInput");
        key.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");
        return key;
    }

    private static FrameworkElement TwoLines(TextBlock name, TextBlock? under)
    {
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        if (under is null) return new WeatherInkText(name);
        under.TextTrimming = TextTrimming.CharacterEllipsis;
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, under } };
        var (nameTop, _, nameHeight) = InkLine(name);
        var (_, underBottom, underHeight) = InkLine(under);
        double height = nameHeight + underHeight, ink = (nameTop + nameHeight + underBottom) / 2;
        stack.RenderTransform = new TranslateTransform(0, height / 2 - ink);
        return stack;
    }

    private static (double Top, double Bottom, double Height) InkLine(TextBlock text)
    {
        var metrics = WeatherInkText.MeasureGeometry(text.Text.Length == 0 ? "0" : text.Text, text.FontFamily, text.FontSize, text.FontWeight, text.FontStyle, CultureInfo.CurrentUICulture, 1);
        return double.IsFinite(metrics.Top) ? (metrics.Top, metrics.Bottom, metrics.Height) : (0, metrics.Height, metrics.Height);
    }
}
