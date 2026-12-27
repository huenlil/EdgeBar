using System.IO;
using System.Reflection;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using EdgeBar.Core;

namespace EdgeBar;

internal static class PageWarm
{
    private static readonly bool IsReadyToRun = DetectReadyToRun();

    private static bool DetectReadyToRun()
    {
        try
        {
            var assembly = typeof(PageWarm).Assembly;
            foreach (var meta in assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
                if (meta.Key == "PublishReadyToRun" && string.Equals(meta.Value, "true", StringComparison.OrdinalIgnoreCase))
                    return true;
            var name = assembly.GetName().Name;
            if (string.IsNullOrEmpty(name)) return false;
            var path = Path.Combine(AppContext.BaseDirectory, name + ".dll");
            if (!File.Exists(path)) return false;
            using var stream = File.OpenRead(path);
            using var reader = new PEReader(stream);
            return reader.PEHeaders.CorHeader is { ManagedNativeHeaderDirectory.Size: > 0 };
        }
        catch { return false; }
    }

    public static void Start(Dispatcher dispatcher, AppSettings settings)
    {
        if (IsReadyToRun) return;
        var due = Enumerable.Range(0, Groups.Length).Where(i => !Started[i] && Groups[i].Wanted(settings)).ToArray();
        if (due.Length == 0) return;
        foreach (int i in due) Started[i] = true;
        dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => ThreadPool.QueueUserWorkItem(_ => { foreach (int i in due) Run(Groups[i]); }));
    }

    private sealed record Group(Func<AppSettings, bool> Wanted, Type[] Types, Type[] Prepared);

    private static readonly Group[] Groups =
    [
        new(_ => true,
        [
            typeof(MainWindow), typeof(PageHandover), typeof(UI),
            typeof(MonitorView), typeof(FigureGauge), typeof(ColumnGraph), typeof(BlockGauge), typeof(MemoryBlock), typeof(NetworkBlock), typeof(StorageBlock),
            typeof(FramesBlock), typeof(ProcessListView), typeof(ProcessCard), typeof(MonitorDraw), typeof(PowerBlock),
            typeof(MusicVisuals), typeof(MusicEqualizer), typeof(MusicMarquee), typeof(MusicControlButton), typeof(MusicSeekSlider),
#if ENABLE_CLIPBOARD
            typeof(ShelfRowList), typeof(DevicesView), typeof(QuotaBar), typeof(OffPeakBar),
#else
            typeof(DevicesView), typeof(QuotaBar), typeof(OffPeakBar),
#endif
            typeof(MusicLayout), typeof(MonitorLayout), typeof(PanelHeader), typeof(PanelPages),
            typeof(NoticeLetter), typeof(FitLine), typeof(FitLineBox), typeof(ViewportStack), typeof(NoticeRowTexts), typeof(NoticeButtons), typeof(NoticeFade),
            typeof(NoticeHead), typeof(EdgeBar.Core.Notices.RowBatches<EdgeBar.Core.Notices.Notice>),
        ], []),
        new(settings => PanelPages.Shown(settings, PanelPage.Agenda),
        [
            typeof(PlannerPage), typeof(PlannerTimeline), typeof(PlannerOverlay), typeof(AgendaEditor), typeof(AgendaWrapRow), typeof(AgendaDayChip),
            typeof(AgendaFields), typeof(AgendaDraw), typeof(AgendaDateField), typeof(AgendaTimeField), typeof(AgendaRepeatField), typeof(AgendaRemindField),
        ], []),
        new(settings => PanelPages.Shown(settings, PanelPage.Weather),
            [typeof(WeatherView), typeof(WeatherIcons), typeof(WeatherIcon), typeof(WeatherInkText)], []),
        new(settings => settings.NoticesOn, [typeof(IslandNotice)], []),
    ];

    private static readonly bool[] Started = new bool[Groups.Length];

    private static void Run(Group group)
    {
        const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var type in group.Types) Prepare(type);
        foreach (var type in group.Prepared)
        {
            try { RuntimeHelpers.RunClassConstructor(type.TypeHandle); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(ex); }
        }

        static void Prepare(Type type)
        {
            if (type.ContainsGenericParameters) return;
            foreach (var method in type.GetMethods(All)) PrepareMethod(method);
            foreach (var constructor in type.GetConstructors(All)) PrepareMethod(constructor);
            foreach (var nested in type.GetNestedTypes(All)) Prepare(nested);
        }
        static void PrepareMethod(MethodBase method)
        {
            if (method.IsAbstract || method.ContainsGenericParameters || method.GetMethodBody() is null) return;
            try { RuntimeHelpers.PrepareMethod(method.MethodHandle); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { System.Diagnostics.Debug.WriteLine(ex); }
        }
    }
}
