using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using EdgeBar.Core;
using EdgeBar.Core.Agents;
using EdgeBar.Core.Notices;
using EdgeBar.Protocol;

namespace EdgeBar;

public partial class MainWindow
{
    private readonly Dictionary<string, QuestionForm> _questionForms = new(StringComparer.Ordinal);

    private FrameworkElement? QuestionFormFor(Notice notice, NoticeCenter center)
    {
        foreach (var id in _questionForms.Keys.Where(id => center.Hub.Find(id) is not { Awaited: true }).ToList()) _questionForms.Remove(id);
        if (notice.Questions.Count == 0 || !notice.Awaited || !center.Awaits(notice)) return null;
        if (!_questionForms.TryGetValue(notice.Id, out var form))
            _questionForms[notice.Id] = form = new QuestionForm(notice, Look, AgendaKeyboard, answers => SubmitAnswers(notice, answers));
        if (form.Parent is Panel panel) panel.Children.Remove(form);
        else if (form.Parent is ContentControl holder) holder.Content = null;
        return PassWheel(new ScrollViewer { Content = form, Margin = new Thickness(0, 12, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false, PanningMode = PanningMode.VerticalOnly, Background = Brushes.Transparent });
    }

    private bool QuestionFormKeepsPage(NoticeCenter center)
        => FocusedNotice(center) is { Awaited: true } notice && _questionForms.TryGetValue(notice.Id, out var form) && form.IsKeyboardFocusWithin;

    private void SubmitAnswers(Notice notice, List<NoticeAnswer> answers)
    {
        bool typing = _questionForms.TryGetValue(notice.Id, out var form) && form.IsKeyboardFocusWithin;
        _app.Notices.Answer(notice, answers);
        _questionForms.Remove(notice.Id);
        if (typing) { Keyboard.ClearFocus(); EndTyping(); }
        RenderNotices();
    }

    private static (string Text, string? Color)? WaitingStatus(Notice notice)
    {
        if (!notice.Awaited) return null;
        if (notice.Questions.Count > 0) return (Loc.S("mainwindow_noticequestions.needs_a_choice"), PanelTheme.Hex("accent"));
        if (AgentKeys.Ask(notice.ReplaceKey) is not null) return (Loc.S("mainwindow_noticequestions.waiting_for_approval"), PanelTheme.Hex("caution"));
        return null;
    }

    private FrameworkElement NoticeCodeBlock(string code)
    {
        var text = new TextBox
        {
            Style = (Style)FindResource("PanelSelectableText"), Text = code, FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New"), FontSize = 12,
            Foreground = UI.Brush(UI.Primary), TextWrapping = TextWrapping.Wrap, FlowDirection = FlowDirection.LeftToRight
        };
        text.PreviewMouseLeftButtonDown += (_, _) => TakeKeyboardForWords();
        WatchWords(text);
        AutomationProperties.SetName(text, Loc.S("mainwindow_noticequestions.command") + code);
        return new Border
        {
            Child = text, Background = UI.Brush(UI.Fill), BorderBrush = UI.Brush(UI.Hairline), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(PanelTheme.Corner(8)), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 8, 0, 0), MaxHeight = 140
        };
    }
}

internal sealed class QuestionForm : StackPanel
{
    private readonly List<Item> _items = [];
    private readonly Button _submit;
    private readonly Border _submitFace;
    private readonly Action<List<NoticeAnswer>> _submitted;

    private sealed class Item(NoticeQuestion question)
    {
        public NoticeQuestion Question { get; } = question;
        public HashSet<string> Picked { get; } = new(StringComparer.Ordinal);
        public List<(string Key, Border Row, Border Mark)> Options { get; } = [];
        public TextBox? Typed { get; set; }
        public bool Answered => Picked.Count > 0 || Typed is { Text.Length: > 0 } box && box.Text.Trim().Length > 0;
    }

    public QuestionForm(Notice notice, PanelLook look, Action<TextBox> keyboard, Action<List<NoticeAnswer>> submitted)
    {
        _submitted = submitted;
        foreach (var question in notice.Questions)
        {
            var item = new Item(question);
            _items.Add(item);
            if (Children.Count > 0) Children.Add(new Border { Height = 1, Background = UI.Brush(UI.Hairline), Margin = new Thickness(0, 10, 0, 10) });
            if (question.Header is { Length: > 0 } header && notice.Questions.Count > 1)
                Children.Add(UI.Fixed(header, 11, 16, UI.Tertiary, FontWeights.SemiBold));
            Children.Add(new BrowserLabel { Text = question.Question, FontFamily = UI.PanelFont, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = UI.Brush(UI.Primary), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) });
            if (question.MultiSelect == true) Children.Add(UI.Fixed(Loc.S("mainwindow_noticequestions.pick_any"), 11, 16, UI.Tertiary));
            foreach (var option in question.Options ?? []) Children.Add(OptionRow(item, option, look));
            if (question.AllowOther == true) Children.Add(OtherBox(item, look, keyboard, question.Options is { Count: > 0 }));
        }
        _submitFace = new Border { CornerRadius = new CornerRadius(PanelTheme.Corner(16)), Background = UI.Brush(UI.Primary), Padding = new Thickness(18, 0, 18, 0), Height = 32 };
        var label = UI.InkCentered(Loc.S("mainwindow_noticequestions.submit"), 12.5, 32, UI.Primary, FontWeights.SemiBold);
        label.Foreground = UI.Brush(PanelTheme.Hex("surface"));
        _submitFace.Child = label;
        _submit = new Button
        {
            Content = _submitFace, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 4),
            FocusVisualStyle = (Style)Application.Current.FindResource("PanelPillKeyboardFocus"), Template = MainWindow.NoticeButtonTemplate
        };
        AutomationProperties.SetName(_submit, Loc.S("mainwindow_noticequestions.submit_the_answers"));
        _submit.Click += (_, _) => Submit();
        Children.Add(_submit);
        Update();
    }

    private Border OptionRow(Item item, NoticeOption option, PanelLook look)
    {
        bool multi = item.Question.MultiSelect == true;
        var mark = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(multi ? 3 : 7), BorderThickness = new Thickness(1.5), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 10, 0) };
        var words = new StackPanel();
        words.Children.Add(new BrowserLabel { Text = option.Label, FontFamily = UI.PanelFont, FontSize = 13, Foreground = UI.Brush(UI.Primary), TextWrapping = TextWrapping.Wrap });
        if (option.Description is { Length: > 0 } description)
            words.Children.Add(new BrowserLabel { Text = description, FontFamily = UI.PanelFont, FontSize = 11.5, Foreground = UI.Brush(UI.Secondary), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) });
        var line = new DockPanel();
        DockPanel.SetDock(mark, Dock.Left); line.Children.Add(mark); line.Children.Add(words);
        var row = new Border { Child = line, Padding = new Thickness(10, 7, 10, 7), CornerRadius = new CornerRadius(PanelTheme.Corner(10)), Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 0, 2) };
        item.Options.Add((option.Key, row, mark));
        row.MouseEnter += (_, _) => Paint(item);
        row.MouseLeave += (_, _) => Paint(item);
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (multi) { if (!item.Picked.Remove(option.Key)) item.Picked.Add(option.Key); }
            else
            {
                bool again = item.Picked.Contains(option.Key);
                item.Picked.Clear();
                if (!again) item.Picked.Add(option.Key);
                if (item.Typed is { } typed) typed.Text = "";
            }
            Update();
        };
        AutomationProperties.SetName(row, option.Label + (option.Description is { Length: > 0 } d ? "，" + d : ""));
        return row;
    }

    private FrameworkElement OtherBox(Item item, PanelLook look, Action<TextBox> keyboard, bool besideOptions)
    {
        var box = AgendaFields.Box(look, keyboard, 12.5);
        box.AcceptsReturn = false; box.TextWrapping = TextWrapping.Wrap; box.MinHeight = 32; box.Padding = new Thickness(9, 6, 9, 6);
        box.Background = UI.Brush(UI.Fill);
        item.Typed = box;
        string hint = besideOptions ? Loc.S("mainwindow_noticequestions.other_type_your_answer") : Loc.S("mainwindow_noticequestions.type_your_answer");
        AutomationProperties.SetName(box, hint);
        var shown = AgendaFields.Hint(box, hint, UI.Tertiary);
        box.TextChanged += (_, _) =>
        {
            shown.Visibility = box.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
            if (box.Text.Trim().Length > 0 && item.Question.MultiSelect != true) item.Picked.Clear();
            Update();
        };
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; if (_items.All(i => i.Answered)) Submit(); } };
        var holder = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        holder.Children.Add(box); holder.Children.Add(shown);
        return holder;
    }

    private void Paint(Item item)
    {
        foreach (var (key, row, mark) in item.Options)
        {
            bool on = item.Picked.Contains(key);
            mark.BorderBrush = UI.Brush(on ? PanelTheme.Hex("accent") : UI.Tertiary);
            mark.Background = on ? UI.Brush(PanelTheme.Hex("accent")) : Brushes.Transparent;
            row.Background = UI.Brush(on ? UI.FillSelected : row.IsMouseOver ? UI.Fill : "#00000000");
        }
    }

    private void Update()
    {
        foreach (var item in _items) Paint(item);
        bool ready = _items.All(i => i.Answered);
        _submit.IsEnabled = ready;
        _submitFace.Opacity = ready ? 1 : .4;
    }

    private void Submit()
    {
        if (!_items.All(i => i.Answered)) return;
        _submitted([.. _items.Select(item => new NoticeAnswer
        {
            Id = item.Question.Id, Keys = [.. item.Picked], Text = item.Typed is { } box && box.Text.Trim().Length > 0 ? box.Text.Trim() : null
        })]);
    }
}
