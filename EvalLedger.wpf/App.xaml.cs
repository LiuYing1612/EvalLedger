using System.Configuration;
using System.Data;
using System.Windows;

namespace EvalLedger.wpf
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            var folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EvalLedger", "Desktop");
            var workspace = new ViewModels.WorkspaceViewModel(new Client.DemoWorkspaceClient(folder), new Client.LocalDocumentReader());
            MainWindow = new MainView(workspace, folder);
            MainWindow.Show();
        }
    }

}
