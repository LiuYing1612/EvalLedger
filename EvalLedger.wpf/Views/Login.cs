using EvalLedger.wpf.ViewModels;
using EvalLedger.wpf.Views;

namespace EvalLedger.wpf;

public partial class MainView
{
    private MainWindowLayout windowLayout = null!;

    private void ShowLogin()
    {
        windowLayout.EnterLogin();
        var login = new LoginViewModel(vm, () => preferences.Project);
        Surface.Content = new LoginView(login, () => SetTheme(!preferences.Dark), preferences.Dark);
    }
}
