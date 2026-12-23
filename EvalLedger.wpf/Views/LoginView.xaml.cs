using System.Windows;
using System.Windows.Controls;
using EvalLedger.wpf.ViewModels;

namespace EvalLedger.wpf.Views;

public partial class LoginView : UserControl
{
    private readonly LoginViewModel model;
    private readonly Action toggleTheme;
    public LoginView(LoginViewModel model, Action toggleTheme, bool dark)
    {
        this.model = model;
        this.toggleTheme = toggleTheme;
        InitializeComponent();
        this.dark = dark;
        SetThemeIcon();
        DataContext = model;
        Demo.Visibility = model.DemoHint == null ? Visibility.Collapsed : Visibility.Visible;
        if (model.WindowsSignIn)
        {
            Account.IsReadOnly = true;
            PasswordLabel.Visibility = PasswordFields.Visibility = Visibility.Collapsed;
            WindowsHint.Visibility = Visibility.Visible;
        }
        model.InvalidField += FocusInvalidField;
        SizeChanged += (_, _) => ArrangeLogin();
        Loaded += (_, _) => Account.Focus();
        Unloaded += (_, _) => { model.InvalidField -= FocusInvalidField; Secret.Clear(); };
    }
    private void FocusInvalidField(string field)
    {
        if (field == "账号")
        {
            Account.Focus();
            return;
        }
        if (Revealed.IsVisible)
        {
            Revealed.Focus();
            if (field == "重输")
                Revealed.SelectAll();
        }
        else
        {
            Secret.Focus();
            if (field == "重输")
                Secret.SelectAll();
        }
    }
    private void TogglePassword(object sender, RoutedEventArgs e)
    {
        bool show = Secret.Visibility == Visibility.Visible;
        if (!show)
            Secret.Password = model.Password;
        Secret.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        Revealed.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Reveal.Content = show ? "隐藏" : "显示";
        System.Windows.Automation.AutomationProperties.SetName(Reveal, show ? "隐藏密码" : "显示密码");
    }
    private void PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (Secret.Visibility == Visibility.Visible)
            model.Password = Secret.Password;
    }
    private bool dark, narrow;
    private void SetThemeIcon()
    {
        Theme.Content = Ui.Icon(dark ? "sun" : "moon", 17, narrow ? "login-on-accent" : "login-muted");
        Ui.Paint(Theme, BackgroundProperty, narrow ? "login-cover" : "login-paper");
        Ui.Paint(Theme, BorderBrushProperty, narrow ? "nav-muted" : "login-rule");
    }
    private void ThemeClicked(object sender, RoutedEventArgs e)
    {
        toggleTheme();
        dark = !dark;
        SetThemeIcon();
    }
    private void ArrangeLogin()
    {
        narrow = ActualWidth <= 760;
        Layout.Margin = new Thickness(narrow ? 10 : 16);
        FormHost.VerticalAlignment = narrow ? VerticalAlignment.Top : VerticalAlignment.Center;
        FormInset.Margin = narrow ? new Thickness(16, 36, 16, 16) : new Thickness(20, 18, 20, 18);
        CoverRule.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        Product.Margin = new Thickness(0, 12, 0, 0);
        Theme.Width = Theme.Height = narrow ? 32 : 36;
        Theme.MinHeight = 0;
        Theme.Margin = new Thickness(narrow ? 8 : 16);
        SetThemeIcon();
        FormColumn.Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        CoverRow.Height = narrow ? new GridLength(Math.Clamp(ActualHeight * .15, 90, 120)) : new GridLength(1, GridUnitType.Star);
        FormRow.Height = new GridLength(narrow ? 1 : 0, GridUnitType.Star);
        Grid.SetRow(FormHost, narrow ? 1 : 0);
        Grid.SetColumn(FormHost, narrow ? 0 : 1);
        Grid.SetColumn(Theme, narrow ? 0 : 1);
        Cover.Padding = new Thickness(narrow ? 22 : Math.Clamp(ActualWidth * .041, 30, 70));
        Product.FontSize = narrow ? 36 : Math.Clamp(ActualWidth * .058, 46, 84);
        Print.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        Print.Margin = new Thickness(-38, 6, -38, -16);
        NarrowArt.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
        if (narrow)
            NarrowArt.Clip = new System.Windows.Media.RectangleGeometry(new Rect(0, 0, Math.Max(0, ActualWidth - 20), CoverRow.Height.Value), 10, 10);
    }
}
