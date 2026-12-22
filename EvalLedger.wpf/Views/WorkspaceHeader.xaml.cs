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
            bool compact = ActualWidth < 850;
            Brand.Visibility = ActualWidth < 620 ? Visibility.Collapsed : Visibility.Visible;
            ProjectCaption.Visibility = ActualWidth < 470 ? Visibility.Collapsed : Visibility.Visible;
            Shortcut.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            Search.Width = compact ? 94 : 314;
            Search.HorizontalAlignment = compact ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            Search.Margin = compact ? new Thickness(0, 0, 42, 0) : new Thickness(0);
        };
    }
    internal void UpdateTheme(bool dark) => Theme.Content = Ui.Icon(dark ? "sun" : "moon", 17, "muted");
}
