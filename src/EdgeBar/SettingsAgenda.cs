using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;
using EdgeBar.Core;
using EdgeBar.Core.Agenda;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    internal const int AgendaSettingsPage = 23;
    private (string Text, bool Problem)? _agendaResult;

    private void AgendaSettings()
    {
        var intro = TextLine(Loc.S("settingsagenda.the_planner_page_s_month_events"), 12.5, TextSecondary);
        intro.TextWrapping = TextWrapping.Wrap; intro.Margin = new Thickness(0, 0, 0, 24);
        _content.Children.Add(intro);

        AgendaStripSection();

        SectionTitle(Loc.S("settingsagenda.month"));
        Group(MusicChoice(Loc.S("settingsagenda.week_starts_on"), S.AgendaWeekStart,
            [(AgendaWeekStart.Monday, Loc.S("settingsagenda.monday")), (AgendaWeekStart.Sunday, Loc.S("settingsagenda.sunday"))],
            value => Change(s => s.AgendaWeekStart = value), width: 216));

        SectionTitle(Loc.S("common.events"));
        var lengths = AgendaCalendar.EventLengths;
        Group(Row(Loc.S("settingsagenda.a_new_event_lasts"), ProfileCombo(Loc.S("settingsagenda.a_new_event_lasts"), [.. lengths.Select(AgendaText.Length)],
            Math.Max(0, lengths.ToList().IndexOf(S.AgendaEventMinutes)), index => Change(s => s.AgendaEventMinutes = lengths[index]), 150)));

        SectionTitle(Loc.S("settingsagenda.reminders"));
        Group(RemindRow(Loc.S("settingsagenda.a_new_event_reminds"), false, S.AgendaRemindTimed, value => Change(s => s.AgendaRemindTimed = value)),
            RemindRow(Loc.S("settingsagenda.a_new_all_day_event_reminds"), true, S.AgendaRemindAllDay, value => Change(s => s.AgendaRemindAllDay = value)),
            Row(Loc.S("settingsagenda.remind_again_after"), ProfileCombo(Loc.S("settingsagenda.remind_again_after"),
                    [.. AgendaReminders.SnoozeChoices.Select(minutes => Loc.T($"{minutes} 分钟后", Loc.Count(minutes, "minute", "minutes")))],
                    Math.Max(0, AgendaReminders.SnoozeChoices.ToList().IndexOf(S.AgendaSnoozeMinutes)), index => Change(s => s.AgendaSnoozeMinutes = AgendaReminders.SnoozeChoices[index]), 150),
                help: () => Loc.S("settingsagenda.how_long_the_island_s_remind")),
            Toggle(Loc.S("settingsagenda.remind_of_other_calendars_events"), S.AgendaRemindOthers, value => Change(s => s.AgendaRemindOthers = value),
                help: Loc.S("settingsagenda.events_of_the_other_calendars_a")));

        SectionTitle(Loc.S("common.to_dos"));
        Group(MusicChoice(Loc.S("settingsagenda.unfinished_to_dos_of_earlier_days"), S.AgendaLeftTodos,
                [(AgendaLeftTodos.Stay, Loc.S("settingsagenda.stay_on_their_day")), (AgendaLeftTodos.Move, Loc.S("settingsagenda.move_to_today"))],
                value => Change(s => s.AgendaLeftTodos = value), width: 280,
                help: Loc.S("settingsagenda.stay_on_their_day_the_day")),
            MusicChoice(Loc.S("settingsagenda.ticked_to_dos"), S.AgendaDoneTodos,
                [(AgendaDoneTodos.Stay, Loc.S("settingsagenda.stay_in_place")), (AgendaDoneTodos.Last, Loc.S("settingsagenda.move_to_the_end")), (AgendaDoneTodos.Hidden, Loc.S("settingsagenda.hide"))],
                value => Change(s => s.AgendaDoneTodos = value), width: 324));

        SectionTitle(Loc.S("common.notices"));
        Group(Toggle(Loc.S("settingsagenda.find_event_times_in_notices"), S.AgendaFromNotices, value => Change(s => s.AgendaFromNotices = value),
            help: Loc.S("settingsagenda.a_notice_whose_time_is_recognized")));

        AgendaDataSection();
    }

    private void AgendaStripSection()
    {
        SectionTitle(Loc.S("settingsagenda.on_the_island"), ActionButton(Loc.S("common.collapsed_view"), () => ShowPage(1)),
            () => Loc.S("settingsagenda.turn_on_and_place_planner_in"));
        _content.Children.Add(AgendaPreview());
        Group(MusicChoice(Loc.S("settingsagenda.shows"), S.AgendaStripMode,
                [(AgendaStripMode.Auto, Loc.S("settingsagenda.auto")), (AgendaStripMode.All, Loc.S("common.all"))],
                value => { Change(s => s.AgendaStripMode = value); FillAgendaPreview(); }, width: 216,
                help: Loc.S("settingsagenda.auto_one_kind_at_a_time")),
            KindRow(Loc.S("common.events"), S.AgendaStripEvents, value => { Change(s => s.AgendaStripEvents = value); FillAgendaPreview(); }, S.AgendaStripEventForm,
                [(AgendaStripEventForm.Title, Loc.S("settingsagenda.time_and_title")), (AgendaStripEventForm.Time, Loc.S("settingsagenda.time_only"))],
                value => { Change(s => s.AgendaStripEventForm = value); FillAgendaPreview(); },
                Loc.S("settingsagenda.today_s_next_event_while_it")),
            KindRow(Loc.S("common.to_dos"), S.AgendaStripTodos, value => { Change(s => s.AgendaStripTodos = value); FillAgendaPreview(); }, S.AgendaStripTodoForm,
                [(AgendaStripTodoForm.Count, Loc.S("settingsagenda.number_unfinished")), (AgendaStripTodoForm.Text, Loc.S("settingsagenda.first_one_s_words"))],
                value => { Change(s => s.AgendaStripTodoForm = value); FillAgendaPreview(); },
                Loc.S("settingsagenda.today_s_unfinished_to_dos_not")),
            Toggle(Loc.S("common.note"), S.AgendaStripNote, value => { Change(s => s.AgendaStripNote = value); FillAgendaPreview(); },
                help: Loc.S("settingsagenda.the_start_of_today_s_note")));
    }

    private Border? _agendaPreview;
    private FrameworkElement AgendaPreview()
    {
        _agendaPreview = new Border { Height = 64, CornerRadius = new CornerRadius(8), Background = UI.Brush(_palette.Inset), Margin = new Thickness(0, 0, 0, 8), IsHitTestVisible = false };
        AutomationProperties.SetName(_agendaPreview, Loc.S("settingsagenda.preview_of_the_island"));
        FillAgendaPreview();
        return _agendaPreview;
    }

    private void FillAgendaPreview()
    {
        if (_agendaPreview is not { } preview) return;
        var now = new DateTime(2026, 11, 22, 16, 10, 0);
        var parcel = new AgendaEvent { Id = "preview", Title = Loc.S("settingsagenda.pick_up_the_parcel"), Start = now.AddMinutes(20), End = now.AddMinutes(50) };
        var content = new AgendaStripContent(new AgendaStripEvent(parcel, AgendaStripState.Soon, 0), new AgendaStripTodos(3, 0, Loc.S("settingsagenda.pay_the_rent"), 0), Loc.S("settingsagenda.report_to_chen"));
        var shown = AgendaStrip.Shown(content, S.AgendaStripMode, S.AgendaStripEvents, S.AgendaStripTodos, S.AgendaStripNote);
        if (shown.Count == 0)
        {
            var none = TextLine(Loc.S("settingsagenda.nothing_of_the_planner_shows_on"), 12, TextTertiary);
            none.HorizontalAlignment = HorizontalAlignment.Center; none.VerticalAlignment = VerticalAlignment.Center;
            preview.Child = none;
            return;
        }
        var look = PanelTheme.Main;
        var part = AgendaStripView.Row(content, shown, now, S.AgendaStripEventForm, S.AgendaStripTodoForm, 0, 0, 1, VisualTreeHelper.GetDpi(this).DpiScaleX, look).Element;
        part.VerticalAlignment = VerticalAlignment.Center;
        preview.Child = new Border
        {
            Background = UI.Brush(look.Hex("surface")), CornerRadius = new CornerRadius(16), Height = 32, Padding = new Thickness(14, 0, 14, 0),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = part
        };
    }

    private FrameworkElement KindRow<T>(string title, bool on, Action<bool> show, T form, (T Value, string Label)[] forms, Action<T> choose, string help) where T : notnull
    {
        var strip = new UniformGrid { Columns = forms.Length, Width = 260 };
        foreach (var option in forms)
        {
            var choice = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = option.Label, GroupName = "AgendaStrip" + title, IsChecked = EqualityComparer<T>.Default.Equals(option.Value, form) };
            AutomationProperties.SetName(choice, title + " " + option.Label); choice.Checked += (_, _) => choose(option.Value); strip.Children.Add(choice);
        }
        var segments = SegmentBorder(strip); segments.IsEnabled = on; segments.Margin = new Thickness(0, 4, 16, 4); segments.VerticalAlignment = VerticalAlignment.Center;
        var toggle = new CheckBox { Style = (Style)FindResource("SettingsToggle"), IsChecked = on, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toggle, title);
        toggle.Checked += (_, _) => { segments.IsEnabled = true; show(true); };
        toggle.Unchecked += (_, _) => { segments.IsEnabled = false; show(false); };
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        controls.Children.Add(segments); controls.Children.Add(toggle);
        return Row(title, controls, help: () => help);
    }

    private FrameworkElement RemindRow(string title, bool allDay, int? value, Action<int?> choose)
    {
        List<int?> choices = [null, .. AgendaReminders.Choices(allDay).Select(minutes => (int?)minutes)];
        return Row(title, ProfileCombo(title, [.. choices.Select(choice => AgendaReminders.Text(choice, allDay))], Math.Max(0, choices.IndexOf(value)),
            index => choose(choices[index]), 200));
    }

    private void AgendaDataSection()
    {
        AgendaCenter? agenda = _app.Agenda;
        Button Action(string text, Action action) { var button = ActionButton(text, action); button.Style = (Style)FindResource("SettingsOutlineButton"); button.IsEnabled = agenda is not null; return button; }
        SectionTitle(Loc.S("settingsagenda.data"));
        var open = Action(Loc.S("settingsagenda.open_folder"), () =>
        {
            if (agenda is null) return;
            OpenFolder(Directory.Exists(agenda.FolderPath) ? agenda.FolderPath : Path.GetDirectoryName(agenda.FolderPath)!);
        });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(Action(Loc.S("settingsagenda.export"), ExportAgenda));
        var import = Action(Loc.S("settingsagenda.import"), ImportAgenda); import.Margin = new Thickness(6, 0, 0, 0);
        buttons.Children.Add(import);
        TextBlock? result = null;
        if (_agendaResult is { } done)
        {
            result = TextLine(done.Text, 11.5, done.Problem ? _palette.Negative : TextSecondary);
            result.TextWrapping = TextWrapping.Wrap; result.Margin = new Thickness(0, 2, 0, 0);
        }
        TextBlock? unreadable = null;
        if (agenda is { Unreadable: > 0 } shown)
        {
            unreadable = TextLine(Loc.T($"有 {shown.Unreadable} 个文件无法读取，未显示", Loc.Count(shown.Unreadable, "file", "files") + " cannot be read and are not shown"), 11.5, _palette.Negative);
            unreadable.TextWrapping = TextWrapping.Wrap; unreadable.Margin = new Thickness(0, 2, 0, 0);
        }
        Group(Row(Loc.S("settingsagenda.data_folder"), open, unreadable,
                help: () => Loc.S("settingsagenda.events_to_dos_and_notes_are")),
            Row(Loc.S("settingsagenda.export_and_import"), buttons, result,
                help: () => Loc.S("settingsagenda.importing_adds_to_what_is_here")));
    }

    private void AgendaResult(string text, bool problem)
    {
        _agendaResult = (text, problem);
        ShowPage(AgendaSettingsPage);
    }

    private void ExportAgenda()
    {
        if (_app.Agenda is not { } agenda) return;
        var dialog = new SaveFileDialog { Title = Loc.S("settingsagenda.export_events_and_to_dos"), Filter = ExportFilter, DefaultExt = "ics", AddExtension = true,
            OverwritePrompt = true, FileName = "EdgeBar-agenda-" + DateTime.Today.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".ics" };
        if (dialog.ShowDialog(this) != true) return;
        try { File.WriteAllText(dialog.FileName, AgendaIcsItems.Export(agenda.Book.Snapshot(), TimeZoneInfo.Local, DateTime.UtcNow, agenda.NotePicture), new UTF8Encoding(false)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { AgendaResult(Loc.S("settingsagenda.the_file_could_not_be_written"), true); return; }
        AgendaResult(Loc.S("settingsagenda.exported"), false);
    }

    private void ImportAgenda()
    {
        if (_app.Agenda is not { } agenda) return;
        var dialog = new OpenFileDialog { Title = Loc.S("settingsagenda.import_events_and_to_dos"), Filter = AgendaFilter, CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        AgendaData data;
        try
        {
            var bytes = File.ReadAllBytes(dialog.FileName);
            data = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF', ' ', '\r', '\n', '\t').StartsWith("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase)
                ? AgendaIcsItems.Import(bytes, TimeZoneInfo.Local)
                : AgendaStore.Parse(Encoding.UTF8.GetString(bytes));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException
            or JsonException or InvalidOperationException or FormatException or ArgumentException)
        { AgendaResult(Loc.S("settingsagenda.the_file_could_not_be_read"), true); return; }
        var taken = agenda.Book.Import(data);
        AgendaResult(taken.Any ? ImportedText(taken) : Loc.S("settingsagenda.nothing_new"), false);
    }

    private static string ExportFilter => Loc.S("settingsagenda.calendar_files_ics_ics_all_files");
    private static string AgendaFilter => Loc.S("settingsagenda.calendar_or_json_files_ics_json");

    private static string ImportedText(AgendaImport taken)
    {
        var parts = new List<string>();
        if (taken.Events > 0) parts.Add(Loc.IsTraditional ? $"{taken.Events} 個行事曆" : Loc.T($"{taken.Events} 个日程", Loc.Count(taken.Events, "event", "events")));
        if (taken.Todos > 0) parts.Add(Loc.T($"{taken.Todos} 条待办", Loc.Count(taken.Todos, "to-do", "to-dos")));
        if (taken.Notes > 0) parts.Add(Loc.T($"{taken.Notes} 天的便签", "notes of " + Loc.Count(taken.Notes, "day", "days")));
        if (Loc.IsEnglish)
            return "Imported " + (parts.Count == 1 ? parts[0] : string.Join(", ", parts[..^1]) + " and " + parts[^1]);
        return Loc.ToChinese("已导入 ") + string.Join("、", parts);
    }
}
