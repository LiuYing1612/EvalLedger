using System.IO;
using System.Windows;
using System.Windows.Interop;
#if NETFRAMEWORK
using PlatformRecordingEngine = DesktopRecording.Windows7.Windows7RecordingEngine;
#else
using PlatformRecordingEngine = DesktopRecording.Windows.WindowsRecordingEngine;
#endif
using DesktopRecording.Wpf;
using EvalLedger.wpf.Views;

namespace EvalLedger.wpf;

public partial class MainView
{
    private RecordingPanel? recordingPanel;

    private void InitializeRecorder(string settingsFolder)
    {
        var drafts = Path.Combine(settingsFolder, "RecordingDrafts");
        var engine = new PlatformRecordingEngine(drafts, () => new WindowInteropHelper((Window?)recordingPanel ?? this).EnsureHandle(), "EvalLedger");
        static string? SelectDestination(Window owner) => FolderPicker.Choose(owner, "选择录制成品的保存目录");
        if (engine.HasRecoverableRecording()) headerView.Record.Content = "恢复录制";
        headerView.Record.Click += (_, _) =>
        {
            recordingPanel ??= new RecordingPanel(this, engine, SelectDestination, label => headerView.Record.Content = label);
            recordingPanel.Show();
            recordingPanel.Activate();
        };
        bool leaving = false;
        Closing += async (_, e) =>
        {
            if (recordingPanel?.HasSession != true || leaving) return;
            e.Cancel = true;
            try
            {
                await recordingPanel.FinishBeforeLeavingAsync();
                leaving = true;
                _ = Dispatcher.BeginInvoke(Close);
            }
            catch (Exception ex) { Info("录制保存未完成", ex.Message); }
        };
        Closed += (_, _) => recordingPanel?.Release();
    }
}
