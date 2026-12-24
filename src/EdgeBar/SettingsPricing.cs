using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EdgeBar.Core;

namespace EdgeBar;

public sealed partial class SettingsWindow
{
    private sealed record PriceRow(ModelPrice Model)
    {
        public string Name => Model.Model;
        public string Input => Format(Model.Prices.Input);
        public string Output => Format(Model.Prices.Output);
        public string Read => Format(Model.Prices.CacheRead);
        public string Write => Format(Model.Prices.CacheWrite);
        private static string Format(decimal? price) => price is null ? "—" : (price.Value * 1_000_000m).ToString("0.######", CultureInfo.InvariantCulture);
    }
    private DataGrid? _priceTable;
    private PriceRow[] _priceRows = [];
    private TextBox? _priceSearch;
    private TextBlock? _priceCount;
    private TextBlock? _priceUpdated;
    private const double PriceTableReserve = 358;
    private void ModelPrices()
    {
        var description=TextLine(Loc.S("settingspricing.costs_in_the_panel_and_model"),12,TextSecondary);
        description.TextWrapping=TextWrapping.Wrap;description.Margin=new Thickness(0,-8,0,14);_content.Children.Add(description);
        var toolbar=new DockPanel {Margin=new Thickness(0,0,0,20)};
        var refresh=ActionButton(Loc.S("settingspricing.update_prices"),()=>{});refresh.BorderBrush=UI.Brush(_palette.Border);refresh.Background=UI.Brush(_palette.Input);
        AutomationProperties.SetName(refresh,Loc.S("settingspricing.update_prices"));DockPanel.SetDock(refresh,Dock.Right);toolbar.Children.Add(refresh);
        refresh.Click+=async(_,_)=>
        {
            refresh.IsEnabled=false;refresh.Content=Loc.S("settingspricing.updating");
            try {await _app.Prices.RefreshAsync(true,_app.Lifetime.Token);foreach(var panel in _app.Panels)panel.RenderUsage();RefreshPriceRows();}
            catch(OperationCanceledException) { }
            finally {refresh.IsEnabled=true;refresh.Content=Loc.S("settingspricing.update_prices");}
        };
        _priceUpdated=TextLine("",11,TextTertiary);_priceUpdated.VerticalAlignment=VerticalAlignment.Center;toolbar.Children.Add(_priceUpdated);_content.Children.Add(toolbar);
        _priceSearch=new TextBox {Style=(Style)FindResource("SettingsField"),MaxLength=200,Margin=new Thickness(0,0,0,16)};
        AutomationProperties.SetName(_priceSearch,Loc.S("settingspricing.search_models"));_priceSearch.ToolTip=Loc.S("settingspricing.search_by_model_id");
        var search=new DockPanel();var searchLabel=TextLine(Loc.S("settingspricing.search_models"),12,TextSecondary);searchLabel.Margin=new Thickness(0,8,16,0);DockPanel.SetDock(searchLabel,Dock.Left);search.Children.Add(searchLabel);search.Children.Add(_priceSearch);_content.Children.Add(search);
        _priceTable=new DataGrid {Style=(Style)FindResource("SettingsPriceTable"),Height=Math.Max(220,ActualHeight-PriceTableReserve),FontSize=12,FontFamily=SettingsFont(UiFontRole.Panel)};
        _priceTable.Resources[typeof(ScrollViewer)]=new Style(typeof(ScrollViewer));
        AutomationProperties.SetName(_priceTable,Loc.S("settingspricing.model_unit_prices"));
        var numericHeader=new Style(typeof(DataGridColumnHeader),_priceTable.ColumnHeaderStyle);
        numericHeader.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,HorizontalAlignment.Right));
        double modelWeight=Loc.IsEnglish?2.4:2.8;
        foreach(var column in new[]{(Loc.S("modeldetails.model"),nameof(PriceRow.Name),modelWeight),(Loc.S("modeldetails.input"),nameof(PriceRow.Input),1d),(Loc.S("modeldetails.output"),nameof(PriceRow.Output),1d),(Loc.S("modeldetails.cache_read"),nameof(PriceRow.Read),1d),(Loc.S("modeldetails.cache_write"),nameof(PriceRow.Write),1d)})
        {
            var style=new Style(typeof(TextBlock));style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));style.Setters.Add(new Setter(TextBlock.TextWrappingProperty,TextWrapping.NoWrap));
            if(column.Item2==nameof(PriceRow.Name)){style.Setters.Add(new Setter(TextBlock.ToolTipProperty,new Binding(column.Item2)));
                style.Setters.Add(new EventSetter(ToolTipOpeningEvent,new ToolTipEventHandler((sender,e)=>{if(sender is TextBlock block&&!UI.IsCut(block))e.Handled=true;})));}
            if(column.Item2!=nameof(PriceRow.Name))style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty,TextAlignment.Right));
            _priceTable.Columns.Add(new PriceTextColumn {Header=new BrowserLabel {Text=column.Item1,TextWrapping=TextWrapping.NoWrap},Binding=new Binding(column.Item2),Width=new DataGridLength(column.Item3,DataGridLengthUnitType.Star),ElementStyle=style,
                HeaderStyle=column.Item2==nameof(PriceRow.Name)?_priceTable.ColumnHeaderStyle:numericHeader});
        }
        var factory=new FrameworkElementFactory(typeof(Button));factory.SetValue(StyleProperty,FindResource("SettingsButton"));factory.SetValue(ContentControl.ContentProperty,Loc.S("settingspricing.edit"));factory.SetValue(FontSizeProperty,11d);factory.SetValue(Control.PaddingProperty,new Thickness(4,5,4,5));
        factory.SetValue(AutomationProperties.NameProperty,Loc.S("settingspricing.edit_model_price"));
        factory.AddHandler(Button.ClickEvent,new RoutedEventHandler((sender,_)=>{if(((FrameworkElement)sender).DataContext is PriceRow item)CreatePriceEditor(item.Model).ShowModal();}));
        _priceTable.Columns.Add(new DataGridTemplateColumn {Width=50,CellTemplate=new DataTemplate {VisualTree=factory}});
        var weights = new[] { modelWeight, 1, 1, 1, 1 };
        double weightSum = modelWeight + 4;
        _priceTable.SizeChanged+=(_,_)=>
        {
            var available=Math.Max(400,_priceTable.ActualWidth-64);
            for(int i=0;i<weights.Length;i++)_priceTable.Columns[i].Width=new DataGridLength(available*weights[i]/weightSum);
        };
        _priceTable.MouseDoubleClick+=(_,e)=>{if(_priceTable.SelectedItem is PriceRow item&&e.OriginalSource is FrameworkElement element&&FindVisualParent<DataGridRow>(element) is not null)CreatePriceEditor(item.Model).ShowModal();};
        _content.Children.Add(_priceTable);
        var tail=new DockPanel {Margin=new Thickness(0,16,0,0),HorizontalAlignment=HorizontalAlignment.Left};
        var add=ActionButton(Loc.S("settingspricing.add_model"),()=>CreatePriceEditor(null).ShowModal());add.BorderBrush=UI.Brush(_palette.Border);add.Background=UI.Brush(_palette.Input);AutomationProperties.SetName(add,Loc.S("settingspricing.add_model_2"));DockPanel.SetDock(add,Dock.Left);tail.Children.Add(add);
        var details=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,0,2)};
        var units=TextLine(Loc.S("settingspricing.unit_prices_in_us_dollars_per"),11,TextTertiary);units.Margin=new Thickness(16,0,16,0);details.Children.Add(units);
        _priceCount=TextLine("",11,TextTertiary);details.Children.Add(_priceCount);tail.Children.Add(details);_content.Children.Add(tail);
        var table=_priceTable;
        table.Loaded+=(_,_)=>
        {
            if(FindVisualChild<ScrollContentPresenter>(table) is {} viewport)
                tail.SetBinding(WidthProperty,new Binding(nameof(ActualWidth)){Source=viewport});
        };
        bool pending = false;
        _priceSearch.TextChanged += (_, _) =>
        {
            if (pending) return;
            pending = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                pending = false;
                if (_priceTable != table || !table.IsLoaded) return;
                FilterPriceRows(table);
                if (FindVisualChild<ScrollViewer>(table) is { VerticalOffset: > 0 } viewer) viewer.ScrollToTop();
            });
        };
        RefreshPriceRows();
    }
    private static T? FindVisualChild<T>(DependencyObject element) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(element);i++)
        {
            var child=VisualTreeHelper.GetChild(element,i);
            if(child is T match)return match;
            if(FindVisualChild<T>(child) is {} found)return found;
        }
        return null;
    }
    private static T? FindVisualParent<T>(DependencyObject element) where T:DependencyObject
    {for(var item=element;item is not null;item=VisualTreeHelper.GetParent(item))if(item is T match)return match;return null;}
    internal void RefreshPriceRows()
    {
        if(_page!=4||_priceTable is null)return;
        _priceRows = _app.Prices.Models.Select(m => new PriceRow(m)).ToArray();
        FilterPriceRows(_priceTable);
        if(_priceUpdated is not null)_priceUpdated.Text=_app.Prices.LastError??(_app.Prices.UpdatedAt is {} at?Loc.S("settingspricing.last_updated", at.LocalDateTime):Loc.S("settingspricing.prices_not_updated_yet"));
        if(_app.Prices.ManualLoadWarning is {} warning)SaveStatus(warning,true);
    }
    private void FilterPriceRows(DataGrid table)
    {
        var query = _priceSearch!.Text.Trim();
        var matches = query.Length == 0 ? _priceRows : _priceRows.Where(row => row.Name.Contains(query, StringComparison.OrdinalIgnoreCase));
        if (table.ItemsSource is not ObservableCollection<PriceRow> rows)
        {
            rows = new ObservableCollection<PriceRow>(matches);
            table.ItemsSource = rows;
        }
        else
        {
            table.SelectedItem = null;
            UpdatePriceMatches(rows, matches);
        }
        int total = _priceRows.Length;
        if (_priceCount is not null)
        {
            string totalText = total == 1 ? Loc.S("settingspricing.model_count_one") : Loc.S("settingspricing.model_count", total);
            _priceCount.Text = query.Length == 0 ? totalText : $"{rows.Count} / {totalText}";
        }
    }
    private static void UpdatePriceMatches(ObservableCollection<PriceRow> rows, IEnumerable<PriceRow> matches)
    {
        int count = 0;
        foreach (var row in matches)
        {
            if (count == rows.Count) rows.Add(row);
            else if (rows[count] != row) rows[count] = row;
            count++;
        }
        if (count == 0 && rows.Count > 0) rows.Clear();
        while (rows.Count > count) rows.RemoveAt(rows.Count - 1);
    }
    internal Window CreatePriceEditor(ModelPrice? model)
    {
        bool adding=model is null;
        var dialog=new Window {Title=adding?Loc.S("settingspricing.add_model_2"):Loc.S("settingspricing.edit_model_price"),Owner=this,Width=500,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=UI.Brush(Surface),Foreground=UI.Brush(TextPrimary),FontFamily=SettingsFont(UiFontRole.Panel),ShowInTaskbar=false};
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary {Source=new Uri("/EdgeBar;component/SettingsResources.xaml",UriKind.Relative)});_palette.Apply(dialog.Resources);
        void UpdateDialogTheme()
        {
            _palette.Apply(dialog.Resources);dialog.Background=UI.Brush(Surface);dialog.Foreground=UI.Brush(TextPrimary);
            Native.SettingsChrome.SetTheme(dialog,_palette.Dark);
        }
        PaletteChanged+=UpdateDialogTheme;dialog.Closed+=(_,_)=>PaletteChanged-=UpdateDialogTheme;
        Native.SettingsChrome.Apply(dialog);dialog.ResizeMode=ResizeMode.NoResize;
        dialog.SourceInitialized+=(_,_)=>Native.SettingsChrome.SetTheme(dialog,_palette.Dark);
        var panel=new DockPanel {Margin=new Thickness(26,18,26,24)};var body=new StackPanel();
        var head=new DockPanel {Margin=new Thickness(0,0,0,22)};
        var close=ActionButton("",dialog.Close);close.Content=CaptionIcon("close");close.Width=30;close.Height=30;close.Padding=new Thickness(0);close.ToolTip=Loc.S("common.close");AutomationProperties.SetName(close,Loc.S("settingspricing.close_price_editor"));WindowChromeVisible(close);DockPanel.SetDock(close,Dock.Right);head.Children.Add(close);
        head.Children.Add(TextLine(dialog.Title,20,TextPrimary,FontWeights.SemiBold));DockPanel.SetDock(head,Dock.Top);panel.Children.Add(head);
        body.Children.Add(TextLine(Loc.S("settingspricing.model_id"),12,TextSecondary));
        var id=new TextBox {Style=(Style)dialog.FindResource("SettingsField"),Text=model?.Model??"",MaxLength=200,IsReadOnly=!adding,Margin=new Thickness(0,7,0,18)};
        AutomationProperties.SetName(id,Loc.S("settingspricing.model_id"));body.Children.Add(id);
        var units=TextLine(Loc.S("settingspricing.us_dollars_per_million_tokens"),11,TextTertiary);units.Margin=new Thickness(0,0,0,14);body.Children.Add(units);
        var fields=new Dictionary<string,TextBox>();var grid=new Grid();grid.ColumnDefinitions.Add(new());grid.ColumnDefinitions.Add(new());
        var values=new (string Name,decimal? Value)[]{(Loc.S("modeldetails.input"),model?.Prices.Input),(Loc.S("modeldetails.output"),model?.Prices.Output),(Loc.S("modeldetails.cache_read"),model?.Prices.CacheRead),
            (Loc.S("modeldetails.cache_write"),model?.Prices.CacheWrite),(Loc.S("modeldetails.cache_write_1_hour"),model?.Prices.CacheWriteHour)};
        for(int i=0;i<values.Length;i++)
        {
            if(i%2==0)grid.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
            var cell=new StackPanel {Margin=new Thickness(i%2==0?0:9,0,i%2==0?9:0,16)};cell.Children.Add(TextLine(values[i].Name,12,TextSecondary));
            var input=new TextBox {Style=(Style)dialog.FindResource("SettingsField"),Text=values[i].Value is {} v?(v*1_000_000m).ToString("0.############################",CultureInfo.InvariantCulture):"",Margin=new Thickness(0,7,0,0),MaxLength=40};
            AutomationProperties.SetName(input,Loc.S("settingspricing.price", values[i].Name));fields.Add(values[i].Name,input);
            if(i<2)cell.Children.Add(input);
            else
            {
                var hint=TextLine(i switch {2=>Loc.S("settingspricing.empty_counts_as_0"),3=>Loc.S("settingspricing.empty_uses_the_input_price"),_=>Loc.S("settingspricing.empty_uses_the_cache_write_price")},13,TextTertiary);hint.IsHitTestVisible=false;hint.VerticalAlignment=VerticalAlignment.Center;hint.Margin=new Thickness(13,7,0,0);
                void Hint()=>hint.Visibility=input.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
                input.TextChanged+=(_,_)=>Hint();Hint();
                var overlay=new Grid();overlay.Children.Add(input);overlay.Children.Add(hint);cell.Children.Add(overlay);
            }Grid.SetColumn(cell,i%2);Grid.SetRow(cell,i/2);grid.Children.Add(cell);
        }
        body.Children.Add(grid);
        var error=TextLine("",12,_palette.Dark?"#F0A6AA":"#B12E3A");error.TextWrapping=TextWrapping.Wrap;error.Visibility=Visibility.Collapsed;AutomationProperties.SetLiveSetting(error,AutomationLiveSetting.Assertive);body.Children.Add(error);
        bool Commit()
        {
            var prices=new List<decimal?>();
            foreach(var (name,input) in fields)
            {
                var text=input.Text.Trim();
                if(text.Length==0&&name!=values[0].Name&&name!=values[1].Name){prices.Add(null);continue;}
                if(!decimal.TryParse(text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var value)||value<0||value>1_000_000_000m)
                {error.Text=Loc.S("settingspricing.price_must_be_non_negative", Loc.IsEnglish ? name.ToLowerInvariant() : name);error.Visibility=Visibility.Visible;return false;}
                prices.Add(value/1_000_000m);
            }
            var next=new TokenPrices(prices[0]!.Value,prices[1]!.Value,prices[2],prices[3],prices[4]);
            if(!adding&&model!.Prices==next){error.Visibility=Visibility.Collapsed;return true;}
            if(!_app.Prices.TrySetManual(id.Text,next,!adding,out var message)){error.Text=message;error.Visibility=Visibility.Visible;return false;}
            if(!adding)model=model! with {Prices=next,Tiers=[]};
            error.Visibility=Visibility.Collapsed;foreach(var panel in _app.Panels)panel.RenderUsage();RefreshPriceRows();return true;
        }
        // Existing rows commit valid edits on focus loss. Creating a new identity is explicit.
        if(!adding)foreach(var field in fields.Values)field.LostKeyboardFocus+=(_,_)=>Commit();
        var done=ActionButton(adding?Loc.S("settingspricing.add_model_2"):Loc.S("common.done"),()=>{if(Commit())dialog.Close();},true);done.Margin=new Thickness(0,10,0,0);done.HorizontalAlignment=HorizontalAlignment.Right;done.MinWidth=84;AutomationProperties.SetName(done,adding?Loc.S("settingspricing.confirm_adding_the_model"):Loc.S("settingspricing.finish_editing_the_price"));DockPanel.SetDock(done,Dock.Bottom);panel.Children.Add(done);
        panel.Children.Add(new ScrollViewer {Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false});
        var screen=Native.WindowsHost.WindowScreen(this);dialog.MaxHeight=screen.Work.Height/screen.Scale-24;
        var frame=new Border {Child=panel,BorderThickness=new Thickness(1),Focusable=true,FocusVisualStyle=null};
        KeyboardNavigation.SetIsTabStop(frame,false);ReleaseFocusOnEmptyClick(dialog,()=>frame);
        frame.SetResourceReference(Border.BackgroundProperty,"SettingsSurface");frame.SetResourceReference(Border.BorderBrushProperty,"SettingsBorder");dialog.Content=frame;
        dialog.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){dialog.Close();e.Handled=true;}};
        dialog.Loaded+=(_,_)=>{if(adding)id.Focus();else fields[values[0].Name].Focus();};
        return dialog;
    }
    private static void WindowChromeVisible(UIElement element)=>System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(element,true);
    private sealed class PriceTextColumn : DataGridTextColumn
    {
        protected override FrameworkElement GenerateElement(DataGridCell cell, object dataItem)
        {
            var label = new BrowserLabel { Style = ElementStyle };
            if (Binding != null) BindingOperations.SetBinding(label, TextBlock.TextProperty, Binding);
            return label;
        }
    }

}
