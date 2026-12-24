using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using EdgeBar.Core;

namespace EdgeBar;

internal enum PowerIcon { Bolt }

internal static class PowerIcons
{
    private static readonly Dictionary<PowerIcon, Geometry> Lines = new()
    {
        [PowerIcon.Bolt] = Frozen("M9.2,1.5 L3.8,9 H7.6 L7,14.5 L12.2,7 H8.4 Z"),
    };
    private static bool Solid(PowerIcon icon) => icon is PowerIcon.Bolt;

    private static readonly Dictionary<PowerIcon, string[][]> Pixels = new()
    {
        [PowerIcon.Bolt] =
        [
            ["....##.", "...##..", "...##..", "..###..", ".####..", ".######", "######.", "..####.", "..###..", "..##...", "..##...", ".##...."],
            ["...#.", "..##.", ".##..", "####.", ".####", "..##.", ".##..", ".#..."]
        ],
    };

    private static Geometry Frozen(string data) { var geometry = Geometry.Parse(data); geometry.Freeze(); return geometry; }

    private enum Treatment { Plain, Round, Angular, Pixel }
    private static Treatment TreatmentOf(PowerStyle style) => style.Look.Gauge switch
    {
        PowerGauge.Round => Treatment.Round, PowerGauge.Blocks => Treatment.Pixel, PowerGauge.Chamfer => Treatment.Angular, _ => Treatment.Plain
    };

    private static readonly Dictionary<PowerIcon, Geometry> Angles = [];
    private static Geometry Angular(PowerIcon icon) => Angles.TryGetValue(icon, out var known) ? known : Angles[icon] = Flat(Lines[icon]);
    private static Geometry Flat(Geometry geometry) { var flat = geometry.GetFlattenedPathGeometry(.05, ToleranceType.Absolute); flat.Freeze(); return flat; }

    private static readonly Dictionary<(string Color, double Thickness, Treatment Kind, bool Dashed), Pen> Pens = [];
    internal static void ClearStaticCaches() => Pens.Clear();
    private static Pen Stroke(string color, double thickness, Treatment kind, bool dashed)
    {
        if (Pens.TryGetValue((color, thickness, kind, dashed), out var known)) return known;
        bool square = kind == Treatment.Angular;
        var pen = new Pen(UI.Brush(color), thickness)
        {
            StartLineCap = square ? PenLineCap.Square : PenLineCap.Round, EndLineCap = square ? PenLineCap.Square : PenLineCap.Round,
            LineJoin = square ? PenLineJoin.Miter : PenLineJoin.Round, MiterLimit = 3
        };
        if (dashed) pen.DashStyle = new DashStyle([1.7, 1.5], 0);
        pen.Freeze();
        if (Pens.Count > 96) Pens.Clear();
        return Pens[(color, thickness, kind, dashed)] = pen;
    }

    public static void Draw(DrawingContext drawing, PowerIcon icon, Rect box, string color, PowerStyle style, double ppd, bool dashed = false, double least = double.NegativeInfinity)
    {
        double size = Math.Min(box.Width, box.Height);
        if (size < 3) return;
        var kind = TreatmentOf(style);
        double x = box.X + (box.Width - size) / 2, y = box.Y + (box.Height - size) / 2;
        if (kind == Treatment.Pixel) { Pixel(drawing, icon, new Rect(x, y, size, size), color, ppd, dashed, least); return; }
        double scale = size / 16;
        double dip = kind switch { Treatment.Round => 1.55, Treatment.Angular => 1.25, _ => 1.35 };
        drawing.PushTransform(MonitorDraw.Placed(new Matrix(scale, 0, 0, scale, x, y)));
        var geometry = kind == Treatment.Angular ? Angular(icon) : Lines[icon];
        if (Solid(icon)) drawing.DrawGeometry(UI.Brush(color), null, geometry);
        else drawing.DrawGeometry(null, Stroke(color, dip / scale, kind, dashed), geometry);
        drawing.Pop();
    }

    private static void Pixel(DrawingContext drawing, PowerIcon icon, Rect box, string color, double ppd, bool dashed, double least)
    {
        double wanted = box.Height * 6 / 7 * ppd;
        int Square(string[] art) => Math.Max(1, (int)Math.Round(wanted / art.Length, MidpointRounding.AwayFromZero));
        var rows = Pixels[icon].MinBy(art => Math.Abs(art.Length * Square(art) - wanted))!;
        double cell = Square(rows) / ppd;
        double left = CompactLine.Snap(box.X + (box.Width - rows[0].Length * cell) / 2, ppd), top = CompactLine.Snap(box.Y + (box.Height - rows.Length * cell) / 2, ppd);
        if (left < least) left = Math.Ceiling(least * ppd - 1e-6) / ppd;
        var brush = UI.Brush(color);
        for (int row = 0; row < rows.Length; row++)
            for (int column = 0; column < rows[row].Length; column++)
            {
                if (rows[row][column] != '#') continue;
                if (dashed && (row + column) % 2 == 1) continue;
                drawing.DrawRectangle(brush, null, new Rect(left + column * cell, top + row * cell, cell, cell));
            }
    }
}

internal static class PowerWarm
{
    public static void Start(Dispatcher dispatcher) => dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => ThreadPool.QueueUserWorkItem(_ => Run()));

    private static void Prepare(MethodBase method)
    {
        if (!method.IsAbstract && !method.ContainsGenericParameters && method.GetMethodBody() is not null) RuntimeHelpers.PrepareMethod(method.MethodHandle);
    }

    private static void Run()
    {
        try
        {
            RuntimeHelpers.RunClassConstructor(typeof(PowerIcons).TypeHandle);
            const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (var type in new[] { typeof(PowerBlock), typeof(PowerGlyphs), typeof(PowerIcons), typeof(PowerStyle), typeof(PowerText), typeof(PowerResolver), typeof(BatteryModel), typeof(PowerFormat) })
                foreach (var method in type.GetMethods(All)) Prepare(method);
            var sample = new PowerSample(20, PowerOrigin.Estimated, PowerSource.Components, [new PowerPart("cpu", "CPU", 12, "RAPL")]);
            var battery = BatteryModel.Build(new BatteryInputs([new BatteryCell("warm", 30_000, 60_000, 66_000, -10_000, false, true)], false, false, PowerMode.Balanced));
            PowerText.Table(Reading<PowerSample>.Of(sample), new PowerSummary(30, 20, 3), PowerTrack.None, PowerTrack.None);
            PowerText.Battery(battery);
            PowerText.Spoken(Reading<PowerSample>.Of(sample), battery, true);
            PowerFormat.Clock(TimeSpan.FromMinutes(90)); PowerFormat.Duration(TimeSpan.FromMinutes(90)); PowerFormat.Watts(12.3);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(ex); }
    }
}
