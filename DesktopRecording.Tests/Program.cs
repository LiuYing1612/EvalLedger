using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using DesktopRecording.Contracts;
using DesktopRecording.Windows;
using DesktopRecording.Wpf;
using DesktopTesting;

namespace DesktopRecording.Tests;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args) => BackgroundDesktop.Run(args, _ => Run());

    private static int Run()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var folder = Directory.CreateTempSubdirectory("DesktopRecording-");
        int checks = 0;
        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            Console.WriteLine("  OK " + name);
            checks++;
        }
        app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                var owner = new Window { Title = "Recording host", Content = new TextBlock { Text = "Recording host" } };
                owner.Show();
                RecordingPanel? panel = null;
                IRecordingEngine engine = new WindowsRecordingEngine(folder.FullName,
                    () => new WindowInteropHelper((Window?)panel ?? owner).EnsureHandle());
                string status = "";
                panel = new RecordingPanel(owner, engine, _ => folder.FullName, text => status = text);
                panel.Show();
                Check(panel.IsVisible && status == "录制" && ReferenceEquals(panel.Owner, owner), "blank WPF host opens the reusable panel");
                var capabilities = await engine.GetCapabilitiesAsync();
                Check(capabilities.PictureError == null && capabilities.Mp4Error == null && capabilities.AacError == null,
                    "capture and both encoder probes on media-capable Windows: " +
                    string.Join(" ", capabilities.PictureError, capabilities.Mp4Error, capabilities.AacError));
                Check(capabilities.ApplicationAudioError != null, "device loopback and per-application audio are reported separately");
                Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name?.StartsWith("EvalLedger", StringComparison.Ordinal) == true),
                    "independent host loads no EvalLedger assemblies");
                await RecordingTests.Run(folder.FullName, Check);
                await panel.FinishBeforeLeavingAsync();
                panel.Release();
                TestLimitedHost(owner, Check);
                owner.Close();
                Console.WriteLine($"PASS {checks} assertions");
                app.Shutdown(0);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
        });
        try { return app.Run(); }
        finally { folder.Delete(recursive: true); }
    }

    private static void TestLimitedHost(Window owner, Action<bool, string> check)
    {
        var limited = new LimitedEngine();
        var panel = new RecordingPanel(owner, limited, _ => null, _ => { });
        panel.Show();
        var layout = (StackPanel)((ScrollViewer)panel.Content).Content;
        var controls = layout.Children.OfType<StackPanel>().Single();
        var switches = controls.Children.OfType<CheckBox>().ToDictionary(c => (string)c.Content);
        check(!switches["画面"].IsEnabled && !switches["麦克风"].IsEnabled && switches["电脑声音"].IsEnabled,
            "missing capture, H.264 and microphone leave device playback selectable");
        var reasons = controls.Children.OfType<TextBlock>().Select(b => b.Text).First();
        check(reasons.Contains("H.264") && reasons.Contains("麦克风"), "panel explains unavailable modes");
        panel.Release();
    }

    private sealed class LimitedEngine : IRecordingEngine
    {
        public Task<RecordingCapabilities> GetCapabilitiesAsync() => Task.FromResult(
            new RecordingCapabilities("无画面", "无 H.264", null, "无麦克风", null, "无应用回环",
                [], [new RecordingSource(TrackKind.Playback, "test", "测试播放设备")]));
        public bool HasRecoverableRecording() => false;
        public float GetAudioLevel(RecordingSource _) => 0;
        public Task<RecordingSource?> PickPictureAsync() => throw new NotSupportedException();
        public IRecordingSession CreateSession() => throw new NotSupportedException();
        public Task<string> RecoverAsync(string _) => throw new NotSupportedException();
    }
}
