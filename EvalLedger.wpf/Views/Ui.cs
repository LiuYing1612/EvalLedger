using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace EvalLedger.wpf.Views;

internal static class Ui
{
    public static void Paint(FrameworkElement element, DependencyProperty property, string color) =>
        element.SetResourceReference(property, "EvalLedger.Brush." + color);
    public static T Named<T>(T control, string name) where T : FrameworkElement
    {
        AutomationProperties.SetName(control, name);
        return control;
    }
    public static TextBlock Text(string value, double size = 14, string color = "text", bool bold = false)
    {
        var text = new TextBlock
        {
            Text = value,
            FontSize = size,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap
        };
        Paint(text, TextBlock.ForegroundProperty, color);
        return text;
    }
    public static Button Button(string name, Action click, bool primary = false)
    {
        var button = Named(new Button { Content = name, Margin = new Thickness(2) }, name);
        if (primary)
        {
            Paint(button, Control.BackgroundProperty, "accent");
            Paint(button, Control.ForegroundProperty, "on-accent");
        }
        button.Click += (_, _) => click();
        return button;
    }
    public static Button Link(string name, Action click)
    {
        var button = Button(name, click);
        button.Background = Brushes.Transparent;
        button.BorderThickness = new Thickness(0);
        Paint(button, Control.ForegroundProperty, "accent");
        return button;
    }
    public static Button Tab(string name, Action click, bool selected)
    {
        var button = Button(name, click);
        button.SetResourceReference(FrameworkElement.StyleProperty, "TabButton");
        button.ClearValue(FrameworkElement.MarginProperty);
        button.Tag = selected ? "Selected" : "";
        return button;
    }
    public static FrameworkElement Toolbar(FrameworkElement left, FrameworkElement right, double breakpoint)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new());
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        grid.Children.Add(left);
        grid.Children.Add(right);
        Grid.SetColumn(right, 1);
        grid.SizeChanged += (_, _) =>
        {
            bool wrap = grid.ActualWidth < breakpoint;
            Grid.SetColumn(right, wrap ? 0 : 1);
            Grid.SetRow(right, wrap ? 1 : 0);
            right.HorizontalAlignment = wrap ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        };
        return grid;
    }
    public static StackPanel Stack(params UIElement[] children)
    {
        var panel = new StackPanel();
        foreach (var child in children)
            panel.Children.Add(child);
        return panel;
    }
    public static WrapPanel Bar(params UIElement[] children)
    {
        var panel = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var child in children)
            panel.Children.Add(child);
        return panel;
    }
    public static DockPanel Above(UIElement header, UIElement body)
    {
        var panel = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.Add(header);
        panel.Children.Add(body);
        return panel;
    }
    public static DockPanel Ends(UIElement left, UIElement right)
    {
        var panel = new DockPanel();
        DockPanel.SetDock(right, Dock.Right);
        panel.Children.Add(right);
        panel.Children.Add(left);
        return panel;
    }
    public static Border Card(UIElement child, double padding = 14)
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(7),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(padding),
            Child = child,
            ClipToBounds = true
        };
        Paint(border, Border.BackgroundProperty, "surface");
        Paint(border, Border.BorderBrushProperty, "border");
        return border;
    }
    public static ScrollViewer Scroll(UIElement element) => new() { Content = element, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    public static TextBox Input(string name, string value = "", bool multi = false)
    {
        var box = Named(new TextBox
        {
            Text = value,
            AcceptsReturn = multi,
            TextWrapping = multi ? TextWrapping.Wrap : TextWrapping.NoWrap,
            MinHeight = multi ? 85 : 33,
            Margin = new Thickness(2),
            ToolTip = name
        }, name);
        if (multi)
        {
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            box.MaxHeight = 170;
        }
        return box;
    }
    public static ComboBox Select(string name, IEnumerable<string> values, string? selected = null)
    {
        var box = Named(new ComboBox { ItemsSource = values.ToArray(), Margin = new Thickness(2), ToolTip = name }, name);
        box.SelectedIndex = 0;
        if (selected != null)
            box.SelectedItem = selected;
        return box;
    }
    public static FrameworkElement Icon(string name, double size = 17, string color = "nav-ink")
    {
        var path = new Path
        {
            Data = (Geometry)Application.Current.FindResource("EvalLedger.Icon." + name),
            StrokeThickness = 1.75,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        Paint(path, Shape.StrokeProperty, color);
        var grid = new Grid { Width = 24, Height = 24 };
        grid.Children.Add(path);
        return new Viewbox { Width = size, Height = size, Child = grid };
    }
    public static Uri ResourceUri(string file) =>
        new($"pack://application:,,,/{typeof(Ui).Assembly.GetName().Name};component/UI/{file}");

    public static Image Image(string file, double width = double.NaN, double height = double.NaN) => new()
    {
        Source = new BitmapImage(ResourceUri(file)),
        Width = width,
        Height = height,
        Stretch = Stretch.Uniform
    };
    public static T? Ancestor<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node != null && node is not T)
            node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        return node as T;
    }
    public static void Status(TextBlock text) => AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
    public static IEnumerable<T> Descendants<T>(DependencyObject node) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is T match)
                yield return match;
            foreach (var nested in Descendants<T>(child))
                yield return nested;
        }
    }
    public static Border Section(string title, params UIElement[] children)
    {
        var heading = Text(title, 16, "text", true);
        heading.Margin = new Thickness(0, 0, 0, 8);
        var card = Card(Stack([heading, .. children]));
        card.Margin = new Thickness(0, 0, 0, 8);
        return card;
    }
    public static FrameworkElement Facts(params (string Label, object? Value)[] fields)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new()
        {
            Width = GridLength.Auto,
            MaxWidth = 190
        });
        grid.ColumnDefinitions.Add(new());
        foreach (var (label, value) in fields)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new()
            {
                Height = GridLength.Auto
            });
            var key = Text(label, 13, "muted");
            key.Margin = new Thickness(0, 5, 18, 5);
            Grid.SetRow(key, row);
            grid.Children.Add(key);
            var field = Text(string.IsNullOrEmpty(value?.ToString()) ? "未记录" : value.ToString()!, 13);
            Grid.SetRow(field, row);
            Grid.SetColumn(field, 1);
            grid.Children.Add(field);
        }
        return grid;
    }
}
