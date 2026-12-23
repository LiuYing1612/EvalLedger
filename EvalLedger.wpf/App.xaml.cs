using System.Configuration;
using System.Data;
using System.Windows;
using Serilog;
using Serilog.Core;
using Serilog.Formatting.Json;

namespace EvalLedger.wpf
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        private Logger? log;
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            var folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EvalLedger", "Desktop");
            var demo = e.Args.Contains("--demo", StringComparer.OrdinalIgnoreCase);
            log = new LoggerConfiguration().WriteTo.File(new JsonFormatter(), System.IO.Path.Combine(folder,"logs","operations-.jsonl"),
                rollingInterval: RollingInterval.Day, retainedFileCountLimit: 7).CreateLogger();
            Client.IWorkspaceClient client = demo ? new Client.DemoWorkspaceClient(folder) : new Client.LocalWorkspaceClient(folder,
                result => log.Information("{Module} {Operation} {Outcome} {TraceId} {ElapsedMilliseconds}",
                    result.Module,result.Operation,result.Outcome,result.TraceId,result.ElapsedMilliseconds));
            var workspace = new ViewModels.WorkspaceViewModel(client, new Client.LocalDocumentReader());
            MainWindow = new MainView(workspace, demo ? folder : System.IO.Path.Combine(folder, "Personal"));
            MainWindow.Show();
        }
        protected override void OnExit(ExitEventArgs e)
        {
            log?.Dispose();
            base.OnExit(e);
        }
    }

}
