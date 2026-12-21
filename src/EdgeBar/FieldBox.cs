using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EdgeBar;

internal static class FieldBox
{
    private static readonly DependencyProperty FieldProperty = DependencyProperty.RegisterAttached("Field", typeof(TextBox), typeof(FieldBox));

    public static void Attach(Border frame, TextBox field)
    {
        frame.SetValue(FieldProperty, field);
        frame.MouseLeftButtonDown += (_, e) =>
        {
            if (e.Handled) return;
            field.Focus(); field.SelectAll(); e.Handled = true;
        };
    }

    public static bool Owns(DependencyObject element) => element.GetValue(FieldProperty) is not null;
}

internal static class NumberBox
{
    public static Border Create(TextBox input, UIElement unit, UIElement minus, UIElement plus, Brush divider, Brush background, Brush border)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(input); line.Children.Add(unit);
        line.Children.Add(new Border { Width = 1, Background = divider, Margin = new Thickness(2, 5, 3, 5) }); line.Children.Add(minus); line.Children.Add(plus);
        var chip = new Border { Child = line, Height = 30, CornerRadius = new CornerRadius(6), Background = background, BorderBrush = border,
            BorderThickness = new Thickness(1), Padding = new Thickness(7, 0, 2, 0) };
        FieldBox.Attach(chip, input);
        return chip;
    }
}
