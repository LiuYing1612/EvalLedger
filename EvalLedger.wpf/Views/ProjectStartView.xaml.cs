using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using EvalLedger.wpf.ViewModels;

namespace EvalLedger.wpf.Views;

public sealed class IconGeometryConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        Application.Current.FindResource("EvalLedger.Icon." + value);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public partial class ProjectStartView : UserControl
{
    public ProjectStartView(ProjectStartViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        SizeChanged += (_, _) =>
        {
            bool compact = ActualWidth < 700;
            if (compact == Equals(Tag, "Compact")) return;
            Tag = compact ? "Compact" : null;
            Page.Margin = new Thickness(compact ? 16 : 36);
            Hero.Margin = new Thickness(compact ? 20 : 36, 26, compact ? 20 : 36, 26);
            Prompt.FontSize = compact ? 26 : 34;
            CoverArt.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            ArtColumn.Width = compact ? new GridLength(0) : new GridLength(2, GridUnitType.Star);
        };
    }
}
