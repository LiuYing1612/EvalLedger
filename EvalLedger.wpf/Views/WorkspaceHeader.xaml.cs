using System.Windows;
using System.Windows.Controls;

namespace EvalLedger.wpf.Views;

public partial class WorkspaceHeader : UserControl
{
    public WorkspaceHeader()
    {
        InitializeComponent();
        SearchIcon.Content = Ui.Icon("search", 16, "muted");
        SizeChanged += (_, _) =>
        {
            bool compact = ActualWidth < 600;
            Brand.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            ProjectCaption.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            ProjectPicker.MaxWidth = compact ? LayoutMath.Clamp(ActualWidth - 235, 92, 150) : 200;
            Shortcut.Visibility = ActualWidth < 760 ? Visibility.Collapsed : Visibility.Visible;
            SearchLabel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            SearchIcon.Margin = new Thickness(0, 0, compact ? 0 : 8, 0);
            Search.MaxWidth = compact ? 36 : 314;
            Minimize.Width = Maximize.Width = CloseWindow.Width = compact ? 34 : 44;
        };
    }
    private void MinimizeClicked(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(Window.GetWindow(this));
    private void CloseClicked(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(Window.GetWindow(this));
    internal void UpdateWindowState(WindowState state)
    {
        bool maximized = state == WindowState.Maximized;
        var action = maximized ? "还原" : "最大化";
        Maximize.Content = Resources[maximized ? "RestoreGlyph" : "MaximizeGlyph"];
        Maximize.ToolTip = action;
        Ui.Named(Maximize, action);
    }
    private void MaximizeClicked(object sender, RoutedEventArgs e)
    {
        var window = Window.GetWindow(this);
        if (window.WindowState == WindowState.Maximized)
            SystemCommands.RestoreWindow(window);
        else
            SystemCommands.MaximizeWindow(window);
    }
    internal void UpdateTheme(bool dark) => Theme.Content = Ui.Icon(dark ? "sun" : "moon", 17, "muted");
}
