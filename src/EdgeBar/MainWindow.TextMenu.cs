using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using EdgeBar.Core;

namespace EdgeBar;

public partial class MainWindow
{
    private bool OfferTextMenu(MouseButtonEventArgs e)
    {
        if (TextBoxAt(e.OriginalSource) is not { IsEnabled: true } box) return false;
        e.Handled = true;
        var menu = NewMenu();
        void Add(string label, RoutedUICommand command, string icon, string keys)
        {
            menu.Items.Add(Item(label, () => command.Execute(null, box), icon, hint: keys, enabled: command.CanExecute(null, box)));
        }
        if (!box.IsReadOnly) Add(Loc.S("mainwindow_textmenu.cut"), ApplicationCommands.Cut, TextMenuIcons.Cut, "Ctrl+X");
        Add(Loc.S("common.copy"), ApplicationCommands.Copy, MenuIcons.Copy, "Ctrl+C");
        if (!box.IsReadOnly) Add(Loc.S("mainwindow_shelfdetail.paste"), ApplicationCommands.Paste, MenuIcons.Paste, "Ctrl+V");
        menu.Items.Add(Separator());
        Add(Loc.S("mainwindow_textmenu.select_all"), ApplicationCommands.SelectAll, TextMenuIcons.SelectAll, "Ctrl+A");
        OpenMenu(menu, box, atPointer: true);
        return true;
    }

    private static TextBoxBase? TextBoxAt(object? source)
    {
        for (var element = source as DependencyObject; element is not null; element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
            if (element is TextBoxBase box) return box;
        return null;
    }

    private static class TextMenuIcons
    {
        public const string Cut = "M 2,4 A 2,2 0 1 1 6,4 A 2,2 0 1 1 2,4 Z M 2,12 A 2,2 0 1 1 6,12 A 2,2 0 1 1 2,12 Z M 5.4,5.4 L 8,8 M 13.3,2.7 L 5.4,10.6 M 9.9,9.9 L 13.3,13.3";
        public const string SelectAll = "M 3.3,2 A 1.3,1.3 0 0 0 2,3.3 M 12.7,2 A 1.3,1.3 0 0 1 14,3.3 M 14,12.7 A 1.3,1.3 0 0 1 12.7,14 M 3.3,14 A 1.3,1.3 0 0 1 2,12.7 "
            + "M 6,2 H 6.7 M 6,14 H 6.7 M 9.3,2 H 10 M 9.3,14 H 10 M 2,6 V 6.7 M 14,6 V 6.7 M 2,9.3 V 10 M 14,9.3 V 10";
    }
}
