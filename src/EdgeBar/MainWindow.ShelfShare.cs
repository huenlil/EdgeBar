using System.IO;
using System.Windows;
using System.Windows.Controls;
using EdgeBar.Core;

namespace EdgeBar;

public partial class MainWindow
{
    private sealed record FileShareTarget(string Name, int Count, Action Open);

    private List<FileShareTarget> FileShareTargets(IReadOnlyList<TransferFile> files)
    {
        List<FileShareTarget> targets = [];
        var windows = Shareable(files);
        if (windows.Count > 0)
            targets.Add(new(Loc.S("mainwindow_shelfshare.share_to_more_apps"), windows.Count, () => ShareFiles(windows)));
        return targets;
    }

    private List<MenuItem> ShareChoices(List<FileShareTarget> targets, int count) => targets.Select(target =>
        Item(count == target.Count ? target.Name : Loc.S("mainwindow_shelfshare.items", target.Name, target.Count),
            target.Open, MenuIcons.Share)).ToList();

    private void AddShareMenu(ContextMenu menu, IReadOnlyList<TransferFile> files)
    {
        var targets = FileShareTargets(files);
        if (targets.Count == 0) return;
        int count = targets.Max(target => target.Count);
        var label = files.Count > 1 ? Loc.S("mainwindow_shelfshare.share_items", count) : Loc.S("mainwindow_shelfdetail.share");
        menu.Items.Add(targets.Count == 1 ? Item(label + "…", targets[0].Open, MenuIcons.Share)
            : Submenu(label, MenuIcons.Share, ShareChoices(targets, files.Count)));
    }

    private void ShowShareChoices(TransferFile file, FrameworkElement anchor)
    {
        var targets = FileShareTargets([file]);
        if (targets.Count == 1) targets[0].Open();
        else if (targets.Count > 1)
        {
            var menu = NewMenu();
            foreach (var choice in ShareChoices(targets, 1)) menu.Items.Add(choice);
            OpenMenu(menu, anchor);
        }
    }
}
