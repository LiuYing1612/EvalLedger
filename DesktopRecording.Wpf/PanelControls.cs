using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace DesktopRecording.Wpf;

internal static class PanelControls
{
    internal static T Named<T>(T element, string name) where T : FrameworkElement
    {
        AutomationProperties.SetName(element, name);
        return element;
    }

    internal static TextBlock Text(string value, double size, bool bold = false) =>
        new() { Text = value, FontSize = size, TextWrapping = TextWrapping.Wrap,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };

    internal static Button Button(string label, Action click, bool primary = false)
    {
        var button = Named(new Button { Content = label, Margin = new Thickness(2), Padding = new Thickness(8, 4, 8, 4),
            FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal }, label);
        button.Click += (_, _) => click();
        return button;
    }

    internal static Button Link(string label, Action click)
    {
        var button = Button(label, click);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        return button;
    }

    internal static StackPanel Stack(params UIElement[] children)
    {
        var panel = new StackPanel();
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    internal static WrapPanel Bar(params UIElement[] children)
    {
        var panel = new WrapPanel();
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    internal static ScrollViewer Scroll(UIElement content) =>
        new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
}
