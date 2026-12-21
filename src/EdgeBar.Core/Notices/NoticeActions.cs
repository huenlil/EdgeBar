using EdgeBar.Protocol;

namespace EdgeBar.Core.Notices;

public static class NoticeActions
{
    public const int HoverDelayForButtons = 500;
    public const int IslandLimit = 2;
    public const double WordsRoom = 48;
    public const double LabelRoom = 96;

    public const int OptionLimit = 3;

    public static bool OnIsland(bool clickToExpand, int openDelayMs, IslandForm form, bool inPart, bool hoverStays = false, bool ask = false)
        => form != IslandForm.Line && !inPart && (ask || clickToExpand || hoverStays || openDelayMs >= HoverDelayForButtons);

    public static int HoverDelay(int openDelayMs, bool ask) => ask ? Math.Max(openDelayMs, HoverDelayForButtons) : openDelayMs;

    public static bool HoverStays(bool hoverStays, IslandForm form, bool inPart) => hoverStays && form != IslandForm.Line && !inPart;

    public enum ButtonKind { Sender, CopyCode, OpenApp, Choice, Page }

    public sealed record Button(ButtonKind Kind, string Label, NoticeAction? Action = null, bool Primary = false, string? Short = null, NoticeAnswer? Answer = null);

    public static IReadOnlyList<Button> ForApproval(IReadOnlyList<NoticeAction> sender) => Pick(sender, hasCode: false, canOpen: false);

    // The buttons of a sender's questions: one per option of a single question that takes one option and has OptionLimit at most,
    public static IReadOnlyList<Button> ForQuestions(IReadOnlyList<NoticeQuestion> questions)
    {
        if (questions is [{ MultiSelect: not true, Options: { Count: > 0 and <= OptionLimit } options } only])
            return [.. options.Select(option => new Button(ButtonKind.Choice, option.Label, Answer: new NoticeAnswer { Id = only.Id, Keys = [option.Key] }))];
        return [AnswerOnPage];
    }

    public static Button AnswerOnPage => new(ButtonKind.Page, Loc.S("noticeactions.answer"), Primary: true);

    // source application; at most limit. sender: the notice's buttons that can still do something (NoticeCenter.Buttons).
    public static IReadOnlyList<Button> Pick(IReadOnlyList<NoticeAction> sender, bool hasCode, bool canOpen, int limit = IslandLimit)
    {
        var buttons = new List<Button>();
        foreach (var action in sender.OrderByDescending(action => action.Primary)) buttons.Add(new(ButtonKind.Sender, action.Label, action, action.Primary));
        if (hasCode) buttons.Add(new(ButtonKind.CopyCode, Loc.S("mainwindow_noticeagenda.copy_code"), Short: Loc.S("common.copy")));
        if (canOpen) buttons.Add(new(ButtonKind.OpenApp, Loc.S("common.open")));
        if (buttons.Count > 0 && !buttons[0].Primary) buttons[0] = buttons[0] with { Primary = true };
        return buttons.Count > limit ? buttons.GetRange(0, Math.Max(0, limit)) : buttons;
    }

    public static int Fit(IReadOnlyList<double> widths, double gap, double available, double wordsRoom)
    {
        if (widths.Count == 0) return 0;
        double all = widths.Sum() + gap * widths.Count;
        if (available - all >= wordsRoom) return widths.Count;
        return available - widths[0] - gap >= wordsRoom ? 1 : 0;
    }
}

public static class NoticeTones
{
    public const string Warning = "#EDA067", Error = "#EC7B7B", Success = "#6CC892";

    public static string? Glow(Notice notice) => notice.Glow ?? notice.Category switch
    {
        NoticeCategory.Warning => Warning, NoticeCategory.Error => Error, NoticeCategory.Success => Success, _ => null
    };
}
