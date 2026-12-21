using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using EdgeBar.Core;

namespace EdgeBar;

internal interface IKeepsAppFonts { }

internal static class Fonts
{
    private static readonly object Sync = new();
    private static string _custom = "";
    private static bool _traditional = Loc.IsTraditional;
    private static readonly FontFamily?[] Families = new FontFamily?[Enum.GetValues<UiFontRole>().Length];
    private static readonly string?[] ActiveChains = new string?[Enum.GetValues<UiFontRole>().Length];
    private static readonly Dictionary<(UiFontRole, int), Typeface> Faces = [];
    [ThreadStatic] private static bool _plain;
    private static readonly FontFamily?[] PlainFamilies = new FontFamily?[Enum.GetValues<UiFontRole>().Length];

    public static int Version { get; private set; }
    public static string Custom => _custom;
    public static event Action? Changed;

    public static FontFamily Text => Of(UiFontRole.Text);
    public static FontFamily Panel => Of(UiFontRole.Panel);
    public static FontFamily Display => Of(UiFontRole.Display);
    public static FontFamily Menu => Of(UiFontRole.Menu);
    public static FontFamily Label => Of(UiFontRole.Label);

    public static readonly FontFamily Icon = new(UiFonts.IconChain);
    public static readonly FontFamily IconMdl2 = new(UiFonts.IconMdl2Chain);
    public static readonly FontFamily Mono = new(UiFonts.MonoChain);

    public static string ResourceKey(UiFontRole role) => role switch
    {
        UiFontRole.Text => "AppTextFont",
        UiFontRole.Display => "FontDisplay",
        UiFontRole.Menu => "FontMenu",
        UiFontRole.Label => "FontLabel",
        _ => "FontPanel"
    };

    public static FontFamily PlainOf(UiFontRole role) { lock (Sync) return PlainFamilies[(int)role] ??= new FontFamily(UiFonts.Chain(role, "")); }

    public static FontFamily Of(UiFontRole role)
    {
        lock (Sync)
        {
            if (_plain) return PlainFamilies[(int)role] ??= new FontFamily(UiFonts.Chain(role, ""));
            int index = (int)role;
            if (Families[index] is { } existing) return existing;
            string chain = UiFonts.Chain(role, _custom);
            ActiveChains[index] = chain;
            return Families[index] = new FontFamily(chain);
        }
    }

    public static Typeface Face(UiFontRole role, FontWeight? weight = null)
    {
        var w = weight ?? FontWeights.Normal;
        if (_plain) return new Typeface(Of(role), FontStyles.Normal, w, FontStretches.Normal);
        var key = (role, w.ToOpenTypeWeight());
        lock (Sync)
        {
            if (!Faces.TryGetValue(key, out var face))
                Faces[key] = face = new Typeface(Of(role), FontStyles.Normal, w, FontStretches.Normal);
            return face;
        }
    }

    public static double InkRise
    {
        get
        {
            if (_inkRiseFont == Version) return _inkRise;
            const double size = 100;
            var text = new FormattedText("提前 0123456789 分钟", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face(UiFontRole.Panel), size, Brushes.Black, 1);
            var ink = text.BuildGeometry(new Point()).Bounds;
            _inkRise = ink.IsEmpty || ink.Height <= 0 ? .35 : Math.Clamp((text.Baseline - (ink.Top + ink.Bottom) / 2) / size, .2, .5);
            _inkRiseFont = Version;
            return _inkRise;
        }
    }
    private static double _inkRise;
    private static int _inkRiseFont = -1;

    public static FontFamily Sample(string? name) => new(UiFonts.Chain(UiFontRole.Panel, name));

    public static IDisposable Plain() { var was = _plain; _plain = true; return new PlainScope(was); }
    public static bool IsPlain => _plain;
    private sealed class PlainScope(bool was) : IDisposable { public void Dispose() => _plain = was; }

    public static bool Use(string? name)
    {
        var clean = UiFonts.Normalize(name);
        bool traditional = Loc.IsTraditional;
        Dictionary<string, FontFamily> follow = [];
        lock (Sync)
        {
            if (clean == _custom && traditional == _traditional) return false;
            var before = Enum.GetValues<UiFontRole>().ToDictionary(role => role, role => ActiveChains[(int)role] ?? UiFonts.Chain(role, _custom));
            _custom = clean; _traditional = traditional; Array.Clear(Families); Array.Clear(PlainFamilies); Faces.Clear(); Version++;
            foreach (var (role, chain) in before)
            {
                string next = UiFonts.Chain(role, clean);
                ActiveChains[(int)role] = next;
                if (!string.Equals(chain, next, StringComparison.Ordinal)) follow[chain] = Of(role);
            }
        }
        if (Application.Current is { } app) { Publish(app.Resources); Retarget(app, follow); }
        Changed?.Invoke();
        return true;
    }

    internal static void Retarget(Application app, IReadOnlyDictionary<string, FontFamily> follow)
    {
        var seen = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<DependencyObject>();
        foreach (Window window in app.Windows) if (window is not IKeepsAppFonts) pending.Push(window);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (!seen.Add(node)) continue;
            if (node.ReadLocalValue(TextElement.FontFamilyProperty) is FontFamily { Source: { } source } && follow.TryGetValue(source, out var next))
                node.SetValue(TextElement.FontFamilyProperty, next);
            if (node is UIElement element) { element.InvalidateMeasure(); element.InvalidateVisual(); }
            if (node is Visual or System.Windows.Media.Media3D.Visual3D)
                for (int i = VisualTreeHelper.GetChildrenCount(node) - 1; i >= 0; i--) pending.Push(VisualTreeHelper.GetChild(node, i));
            if (node is FrameworkElement or FrameworkContentElement)
                foreach (var child in LogicalTreeHelper.GetChildren(node)) if (child is DependencyObject logical) pending.Push(logical);
            if (node is FrameworkElement { ContextMenu: { } menu }) pending.Push(menu);
            if (node is FrameworkElement { ToolTip: DependencyObject tip }) pending.Push(tip);
        }
    }

    public static List<string> Installed()
    {
        var names = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var family in System.Windows.Media.Fonts.SystemFontFamilies)
        {
            string? name = null;
            foreach (var (language, value) in family.FamilyNames)
                if (language == System.Windows.Markup.XmlLanguage.GetLanguage("en-us")) { name = value; break; }
            name ??= family.FamilyNames.Values.FirstOrDefault() ?? family.Source;
            if (UiFonts.Normalize(name).Length > 0 && !UiFonts.IsSymbolFamily(name)) names.Add(name);
        }
        return [.. names];
    }

    public static void Publish(ResourceDictionary resources)
    {
        foreach (var role in Enum.GetValues<UiFontRole>()) resources[ResourceKey(role)] = Of(role);
    }

    internal static FontFamily Bundled(string name) => new(new Uri("pack://application:,,,/EdgeBar;component/"), "./Assets/Fonts/#" + name);

    public static FontFamily Code => _code.Value;
    private static readonly Lazy<FontFamily> _code = new(() =>
    {
        var consolas = new FontFamily("Consolas");
        var family = new FontFamily { Baseline = consolas.Baseline, LineSpacing = consolas.LineSpacing };
        family.FamilyNames[System.Windows.Markup.XmlLanguage.GetLanguage("en-us")] = "EdgeBar Code";
        family.FamilyMaps.Add(new FontFamilyMap { Unicode = "2E80-9FFF,F900-FAFF,FE30-FE4F,FF00-FF60,FFE0-FFE6", Target = "Microsoft YaHei UI", Scale = 2 * 0.5498046875 });
        family.FamilyMaps.Add(new FontFamilyMap { Unicode = "0000-10FFFF", Target = "Consolas" });
        return family;
    });
}
