using System.Globalization;
using System.Windows;
using System.Windows.Data;
using EdgeBar.Core;

namespace EdgeBar;

public partial class MainWindow
{
    private double _scale = 1;
    private readonly Unscaled _unscaled = new();

    private void InitializeScale()
    {
        ExpandedContent.SetBinding(WidthProperty, new Binding(nameof(ActualWidth)) { Source = Island, Converter = _unscaled });
    }

    private void ApplyScale()
    {
        double scale = PanelScales.Factor(Settings);
        if (scale == _scale) return;
        _scale = scale; _unscaled.Scale = scale;
        UI.Scale(ExpandedContent, scale);
        BindingOperations.GetBindingExpression(ExpandedContent, WidthProperty)?.UpdateTarget();
    }

    internal double Scale => _scale;
    private double PanelRadius => PanelHeader.PanelRadius * _scale;

    private sealed class Unscaled : IValueConverter
    {
        public double Scale { get; set; } = 1;
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is double width ? width / Scale : value;
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}
