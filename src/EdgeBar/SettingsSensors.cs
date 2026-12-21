using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Shapes;
using EdgeBar.Core;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    internal const int SensorsPage = 10;
    private Action? _refreshSensors;
    private enum SensorOperation { None, InstallDriver, RemoveDriver, Service }
    private static SensorOperation _sensorOperation;
    private static string? _installFailure, _uninstallFailure, _sensorsFailure;
    private static event Action? SensorOperationChanged;
    private void RefreshSensorSettings() => _refreshSensors?.Invoke();
    private int _sensorsGeneration;

    private void SensorsSettings()
    {
        var intro = TextLine(Loc.S("settingssensors.with_pawnio_installed_and_this_turned"), 12.5, TextSecondary);
        intro.TextWrapping = TextWrapping.Wrap; intro.Margin = new Thickness(0, 0, 0, 24);
        intro.Inlines.Add(new Run(" "));
        intro.Inlines.Add(InlineLink(Loc.S("settingssensors.learn_more"), Updates.GitHubUpdates.RepositoryUrl + Loc.S("settingssensors.blob_main_docs_en_us_enhanced")));
        _content.Children.Add(intro);

        var pawnIo = new StepState(this);
        var service = new StepState(this);
        var reading = TextLine("", 12.5, TextSecondary);
        var readingRow = Row(Loc.S("settingssensors.reading_now"), reading);
        SectionTitle(Loc.S("settingssensors.step_1_pawnio_driver"));
        Group(Row("PawnIO", pawnIo.Root, pawnIo.Detail));
        SectionTitle(Loc.S("settingssensors.step_2_sensor_service"));
        Group(Row(Loc.S("settingssensors.sensor_service"), service.Root, service.Detail), readingRow);
        var fallback = TextLine(Loc.S("settingssensors.until_then_a_running_hwinfo_with"), 12, TextTertiary);
        fallback.TextWrapping = TextWrapping.Wrap;
        _content.Children.Add(fallback);

        void Fill()
        {
            int generation = ++_sensorsGeneration;
            string? version = Native.SensorSetup.PawnIoVersion;
            if (version is null) _uninstallFailure = null;
            else _installFailure = null;
            bool busy = _sensorOperation != SensorOperation.None;
            bool installing = _sensorOperation == SensorOperation.InstallDriver;
            bool removing = _sensorOperation == SensorOperation.RemoveDriver;
            if (installing || (version is null && !removing))
            {
                var install = ActionButton(Loc.S("settingssensors.install"), InstallPawnIo, primary: true);
                AutomationProperties.SetName(install, Loc.S("settingssensors.install_pawnio"));
                install.IsEnabled = !busy;
                pawnIo.Show(Step.Off, installing ? Loc.S("settingssensors.installing") : Loc.S("settingssensors.not_installed"), install, _installFailure, Step.Failed);
                if (_installFailure is not null)
                {
                    pawnIo.Detail.Inlines.Add(new Run("  "));
                    pawnIo.Detail.Inlines.Add(InlineLink(Loc.S("settingssensors.open_official_download"), Native.SensorSetup.PawnIoDownload));
                }
            }
            else
            {
                var remove = ActionButton(Loc.S("settingssensors.uninstall"), UninstallPawnIo); remove.Style = (Style)FindResource("SettingsOutlineButton");
                AutomationProperties.SetName(remove, Loc.S("settingssensors.uninstall_pawnio"));
                remove.IsEnabled = !busy;
                string? detail = version is { Length: > 0 } ? Loc.S("settingssensors.version") + version : null;
                pawnIo.Show(removing ? Step.Off : Step.Done, removing ? Loc.S("settingssensors.uninstalling") : Loc.S("settingssensors.installed"), remove,
                    _uninstallFailure ?? detail, _uninstallFailure is null ? Step.Off : Step.Failed);
            }

            bool installed = Native.SensorSetup.ServiceInstalled;
            Button action;
            if (installed)
            {
                action = ActionButton(Loc.S("settingssensors.turn_off"), DisableSensors); action.Style = (Style)FindResource("SettingsOutlineButton");
                AutomationProperties.SetName(action, Loc.S("settingssensors.turn_off_the_sensor_service"));
            }
            else
            {
                action = ActionButton(Loc.S("settingssensors.turn_on"), EnableSensors, primary: true);
                AutomationProperties.SetName(action, Loc.S("settingssensors.turn_on_the_sensor_service"));
            }
            action.IsEnabled = !busy && (installed || version is not null);
            if (_sensorOperation == SensorOperation.Service) service.Show(Step.Off, Loc.S("settingssensors.working"), action);
            else if (_sensorsFailure is { } failure)
                service.Show(installed ? Step.Done : Step.Off, installed ? Loc.S("settingssensors.on") : Loc.S("settingssensors.off"), action, failure, Step.Failed);
            else if (installed && version is null)
                service.Show(Step.Caution, Loc.S("settingssensors.not_reading"), action, Loc.S("settingssensors.pawnio_is_not_installed"), Step.Caution);
            else if (installed) service.Show(Step.Done, Loc.S("settingssensors.on"), action);
            else if (version is null)
                service.Show(Step.Off, Loc.S("settingssensors.off"), action, Loc.S("settingssensors.install_pawnio_first"));
            else service.Show(Step.Off, Loc.S("settingssensors.off"), action);

            readingRow.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
            if (installed)
            {
                reading.Text = Loc.S("settingssensors.reading");
                reading.SetResourceReference(TextBlock.ForegroundProperty, "SettingsTextSecondary");
                _ = Task.Run(Native.SensorClient.ReadOnce).ContinueWith(task =>
                {
                    if (generation != _sensorsGeneration || !IsLoaded) return;
                    var (text, read) = ReadingText(task.IsCompletedSuccessfully ? task.Result : null);
                    reading.Text = text;
                    if (!read) reading.Foreground = UI.Brush(_palette.Negative);
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
        }
        Fill();
        _refreshSensors = Fill;
    }

    private enum Step { Off, Done, Caution, Failed }

    private sealed class StepState
    {
        private readonly SettingsWindow _owner;
        private readonly Ellipse _dot = new() { Width = 7, Height = 7 };
        private readonly TextBlock _word;
        private readonly Border _action = new() { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        public StackPanel Root { get; } = new() { Orientation = Orientation.Horizontal };
        public TextBlock Detail { get; }

        public StepState(SettingsWindow owner)
        {
            _owner = owner;
            _word = owner.TextLine("", 12.5, owner.TextSecondary);
            Detail = owner.TextLine("", 12, owner.TextTertiary); Detail.TextWrapping = TextWrapping.Wrap; Detail.Margin = new Thickness(0, 4, 0, 0);
            Root.Children.Add(new MarkedLine(_dot, _word, 6)); Root.Children.Add(_action);
        }

        public void Show(Step step, string word, Button button, string? detail = null, Step detailTone = Step.Off)
        {
            _dot.Fill = UI.Brush(Color(step));
            _word.Text = word;
            button.MinWidth = 64;
            _action.Child = button;
            Detail.Text = detail ?? "";
            Detail.Visibility = detail is null ? Visibility.Collapsed : Visibility.Visible;
            Detail.Foreground = UI.Brush(detailTone == Step.Off ? _owner.TextTertiary : Color(detailTone));
        }

        private string Color(Step step) => step switch
        {
            Step.Done => _owner._palette.Positive,
            Step.Caution => _owner.CautionColor,
            Step.Failed => _owner._palette.Negative,
            _ => _owner.TextTertiary
        };
    }

    private Hyperlink InlineLink(string text, string url)
    {
        var link = new Hyperlink(new Run(text)) { Foreground = UI.Brush(_palette.Link), TextDecorations = null, ToolTip = url, Cursor = System.Windows.Input.Cursors.Hand };
        void Underline() => link.TextDecorations = link.IsMouseOver || link.IsKeyboardFocused ? TextDecorations.Underline : null;
        link.MouseEnter += (_, _) => Underline(); link.MouseLeave += (_, _) => Underline();
        link.GotKeyboardFocus += (_, _) => Underline(); link.LostKeyboardFocus += (_, _) => Underline();
        link.Click += (_, _) => UI.OpenUrl(url);
        AutomationProperties.SetName(link, text.TrimEnd(' ', '↗'));
        return link;
    }

    private static (string Text, bool Read) ReadingText(SensorReport? report)
    {
        if (report is null) return (Loc.S("settingssensors.the_service_did_not_answer"), false);
        if (report.Version < SensorReport.CurrentVersion) return (Loc.S("settingssensors.the_service_is_out_of_date"), false);
        return report.Status switch
        {
            SensorStatus.NoDriver => (Loc.S("settingssensors.the_pawnio_driver_is_not_running"), false),
            SensorStatus.NoModule => (Loc.S("settingssensors.pawnio_s_modules_are_missing_turn"), false),
            SensorStatus.Unsupported => (Loc.S("settingssensors.this_processor_is_not_supported"), false),
            SensorStatus.Failed => (Loc.S("settingssensors.could_not_read"), false),
            _ => string.Join(" · ", new[]
            {
                report.Package is { } celsius ? "CPU " + Temperatures.Format(celsius) + "°C" : null,
                report.PackageWatts is { } watts ? PowerFormat.Watts(watts) + " W" : null,
                report.Cores.Count > 0 ? (report.CoresAreCcds ? "CCD " : Loc.S("settingssensors.cores")) + Temperatures.Format(report.Cores.Min()) + "–" + Temperatures.Format(report.Cores.Max()) + "°C" : null
            }.Where(part => part is not null)) is { Length: > 0 } text ? (text, true) : (Loc.S("settingssensors.the_processor_gave_no_reading"), false)
        };
    }

    private void InstallPawnIo() => _ = ChangePawnIoAsync(true);

    private static Task ChangePawnIoAsync(bool install)
    {
        return RunSensorSetupAsync(install ? SensorOperation.InstallDriver : SensorOperation.RemoveDriver, async _ =>
        {
            if (!await Native.SensorSetup.RunWingetAsync(install))
                UI.OpenUrl(install ? Native.SensorSetup.PawnIoDownload : "ms-settings:appsfeatures");
        });
    }

    private void UninstallPawnIo()
    {
        if (!Confirm(Loc.S("settingssensors.uninstall_pawnio"),
            Loc.S("settingssensors.other_software_such_as_fancontrol_or"),
            Loc.S("settingssensors.uninstall"))) return;
        _ = ChangePawnIoAsync(false);
    }

    private void EnableSensors() => _ = RunSensorSetupAsync(SensorOperation.Service, Native.SensorSetup.EnableAsync);

    private void DisableSensors()
    {
        if (Confirm(Loc.S("settingssensors.turn_off_the_sensor_service"),
            Loc.S("settingssensors.removes_the_sensor_service_and_its"),
            Loc.S("settingssensors.turn_off")))
            _ = RunSensorSetupAsync(SensorOperation.Service, Native.SensorSetup.DisableAsync);
    }

    private static async Task RunSensorSetupAsync(SensorOperation operation, Func<CancellationToken, Task> step)
    {
        if (_sensorOperation != SensorOperation.None) return;
        _sensorOperation = operation;
        _sensorsFailure = _installFailure = _uninstallFailure = null;
        SensorOperationChanged?.Invoke();
        string? failure = null;
        try { await step(CancellationToken.None); }
        catch (OperationCanceledException) { failure = Loc.S("settingssensors.timed_out"); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or System.IO.IOException or UnauthorizedAccessException)
        { failure = ex.Message; }
        finally
        {
            if (operation == SensorOperation.Service) _sensorsFailure = failure;
            else if (operation == SensorOperation.InstallDriver) _installFailure = failure;
            else _uninstallFailure = failure;
            _sensorOperation = SensorOperation.None;
            SensorOperationChanged?.Invoke();
        }
    }
}
