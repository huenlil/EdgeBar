using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using EdgeBar.Core;

namespace EdgeBar;

internal sealed partial class WeatherView
{
    private const double DayRow = 33, BarWidth = 120, TemperatureColumn = 40;
    private static double NarrowBar(double width) => Math.Max(40, width - 258 - 64);
    internal Action<int>? HoverDay { get; private set; }

    private FrameworkElement Days(WeatherSnapshot s, DateTimeOffset now, double width, double height, out int count)
    {
        int today = TodayIndex(s, now);
        var days = s.Days.Skip(Math.Max(0, today)).Where(day => day.HighC is not null || day.LowC is not null || day.Code is not null).Take(15).ToList();
        count = Math.Max(1, days.Count);
        if (days.Count == 0) return Words(Loc.S("weatherview_days.the_source_gives_no_daily_forecast"), 12, 18, Look.Tertiary);
        var lows = days.Select(day => day.LowC ?? day.HighC).Where(value => value is not null).Select(value => value!.Value).ToList();
        var highs = days.Select(day => day.HighC ?? day.LowC).Where(value => value is not null).Select(value => value!.Value).ToList();
        double min = lows.Count > 0 ? lows.Min() : 0, max = highs.Count > 0 ? highs.Max() : 1;
        if (max - min < 1) max = min + 1;
        string todayKey = WeatherClock.DateKey(now.DateTime);
        var cold = (Color)ColorConverter.ConvertFromString(Look.Accent);
        var warm = (Color)ColorConverter.ConvertFromString(Look.Hex("caution"));
        var middle = (Color)ColorConverter.ConvertFromString(AgendaDraw.Mix(Look.Accent, Look.Hex("caution"), .5));
        var rangeColors = (Cold: Color.FromRgb(cold.R, cold.G, cold.B), Middle: Color.FromRgb(middle.R, middle.G, middle.B), Warm: Color.FromRgb(warm.R, warm.G, warm.B));
        var list = new StackPanel();
        var hovers = new List<Action>();
        foreach (var day in days) list.Children.Add(DayLine(s, day, day.Date == todayKey, min, max, width, rangeColors, hovers));
        HoverDay = index => { if (index >= 0 && index < hovers.Count) hovers[index](); };
        var scroll = new ScrollViewer
        {
            Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false, Background = Brushes.Transparent, Margin = new Thickness(-8, 0, -8, 0)
        };
        NoticeFade.Foot(scroll, 16);
        scroll.MouseLeave += (_, _) => SetNote(null);
        return scroll;
    }

    private FrameworkElement DayLine(WeatherSnapshot s, DayPoint day, bool isToday, double min, double max, double width, (Color Cold, Color Middle, Color Warm) rangeColors, List<Action> hovers)
    {
        var date = DateTime.ParseExact(day.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var grid = new Grid { Height = DayRow };
        void Column(double size) => grid.ColumnDefinitions.Add(new ColumnDefinition { Width = size > 0 ? new GridLength(size) : new GridLength(1, GridUnitType.Star) });
        bool roomy = width >= 400;
        foreach (var size in new double[] { 36, 8, 34, 8, 20, 8, 0, 8, 32, 8, TemperatureColumn, 8, roomy ? BarWidth : NarrowBar(width), 8, TemperatureColumn }) Column(size);
        void Put(FrameworkElement element, int column) { if (element is not WeatherInkText) element.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(element, column); grid.Children.Add(element); }
        WeatherInkText Right(WeatherInkText text) { text.HorizontalAlignment = HorizontalAlignment.Right; return text; }
        var weekday = Text(isToday ? Loc.S("common.today") : WeatherText.Weekday(date.DayOfWeek), 12.5, Look.Primary, FontWeights.SemiBold);
        WeatherInkText OnLine(WeatherInkText text) { text.BaselineWith = weekday; return text; }
        Put(weekday, 0);
        Put(OnLine(Text(date.ToString("M/d", CultureInfo.InvariantCulture), 11, Look.Tertiary)), 2);
        int? code = day.Code ?? day.NightCode;
        if (code is not null) Put(new WeatherIcon(WeatherIcons.For(code, true), Inks, 20), 4);
        Put(OnLine(Text(WeatherText.DayCondition(day), 12, Look.Secondary)), 6);
        if (day.RainProb is { } chance && chance >= 30) Put(Right(OnLine(Text(WeatherText.Percent(chance), 11.5, Look.Accent))), 8);
        Put(Right(OnLine(Text(Degree(day.LowC), 12.5, Look.Secondary))), 10);
        double barWidth = roomy ? BarWidth : NarrowBar(width);
        Put(RangeBar(day, isToday ? s.Temperature : null, min, max, barWidth, rangeColors), 12);
        Put(Right(OnLine(Text(Degree(day.HighC), 12.5, Look.Primary, FontWeights.SemiBold))), 14);
        var face = new Border { Height = DayRow, CornerRadius = new CornerRadius(Look.Corner(8)), Padding = new Thickness(8, 0, 8, 0), Child = grid, Background = Brushes.Transparent };
        string note = (isToday ? Loc.S("common.today") : WeatherText.Weekday(date.DayOfWeek)) + "  " + DayNote(s, day);
        void Light() { face.Background = UI.Brush(AgendaDraw.Tint(Look.Primary, .06)); SetNote(note); }
        hovers.Add(Light);
        face.MouseEnter += (_, _) => Light();
        face.MouseLeave += (_, _) => face.Background = Brushes.Transparent;
        System.Windows.Automation.AutomationProperties.SetName(face, string.Join(", ", new[] { isToday ? Loc.S("common.today") : WeatherText.Weekday(date.DayOfWeek), WeatherText.DayCondition(day), Degree(day.LowC), Degree(day.HighC) }.Where(text => text.Length > 0)));
        return face;
    }

    private string DayNote(WeatherSnapshot s, DayPoint day)
    {
        var parts = new List<string>();
        if (WeatherText.Wind(day.WindMaxKmh, day.WindDir, day.WindDirDeg, null, Prefs.Wind, wind: true) is { } wind) parts.Add(wind);
        var air = day.Aqi ?? s.Air?.HourAqi.Where(pair => pair.Key.StartsWith(day.Date, StringComparison.Ordinal)).Select(pair => pair.Value).DefaultIfEmpty(-1).Max() ?? -1;
        if (air >= 0) parts.Add(Loc.S("weatherview_days.air") + WeatherText.AirLevel(air));
        return string.Join(" · ", parts);
    }

    private FrameworkElement RangeBar(DayPoint day, double? now, double min, double max, double width, (Color Cold, Color Middle, Color Warm) colors)
    {
        var canvas = new Canvas { Width = width, Height = 8 };
        var track = new Border { Width = width, Height = 4, CornerRadius = new CornerRadius(2), Background = UI.Brush(AgendaDraw.Tint(Look.Primary, .1)) };
        Add(canvas, track, 0, 2);
        double X(double value) => Math.Clamp((value - min) / (max - min), 0, 1) * width;
        if ((day.LowC ?? day.HighC) is { } low && (day.HighC ?? day.LowC) is { } high)
        {
            double left = X(low), right = Math.Max(left + 4, X(high));
            right = Math.Min(width, right); left = Math.Min(left, right - 4);
            var brush = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(-left, 0), EndPoint = new Point(width - left, 0) };
            brush.GradientStops.Add(new GradientStop(colors.Cold, 0));
            brush.GradientStops.Add(new GradientStop(colors.Middle, .55));
            brush.GradientStops.Add(new GradientStop(colors.Warm, 1));
            brush.Freeze();
            var span = new Border { Width = right - left, Height = 4, CornerRadius = new CornerRadius(2), Background = brush };
            Add(canvas, span, left, 2);
            if (now is { } current)
            {
                double at = Math.Clamp(X(current), left, right);
                var dot = new Ellipse { Width = 8, Height = 8, Fill = UI.Brush(Look.Primary), Stroke = UI.Brush(Look.Hex("surface")), StrokeThickness = 2 };
                if (Look.Translucent)
                {
                    dot.Stroke = null; dot.Width = dot.Height = 4;
                    track.Clip = Hole(width, at, 2);
                    span.Clip = Hole(right - left, at - left, 2);
                }
                Add(canvas, dot, at - dot.Width / 2, 4 - dot.Height / 2);
            }
        }
        return canvas;
    }

    private static Geometry Hole(double width, double x, double middle)
    {
        var clip = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(-8, -8, width + 16, 20)), new EllipseGeometry(new Point(x, middle), 4, 4));
        clip.Freeze();
        return clip;
    }
}
