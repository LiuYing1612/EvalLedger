using System.Windows;

namespace EvalLedger.wpf
{
    /// <summary>
    /// Interaction logic for MainView.xaml
    /// </summary>
    public partial class MainView : Window
    {
        public MainView(ViewModels.WorkspaceViewModel workspace, string settingsFolder)
        {
            vm = workspace;
            preferences = Client.Preferences.Load(settingsFolder);
            InitializeComponent();
            DataContext = vm;
            InitializeRecorder(settingsFolder);
            InitializeWorkspace();
        }
    }
}
