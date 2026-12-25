using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Threading;
using DesktopRecording.Contracts;
using DesktopRecording.Wpf;

namespace EvalLedger.wpf.Tests;

internal static partial class Program
{
    private sealed class PickerEngine : IRecordingEngine
    {
        public RecordingSource? NextPicture { get; set; }
        public int PickCount { get; private set; }
        public bool SourcesAvailable { get; set; } = true;

        public Task<RecordingCapabilities> GetCapabilitiesAsync() => Task.FromResult(new RecordingCapabilities(
            SourcesAvailable ? null : "无画面", null, null, null, null, null,
            SourcesAvailable ? [new RecordingSource(TrackKind.Microphone, "mic", "测试麦克风")] : [],
            [new RecordingSource(TrackKind.Playback, "audio", "测试播放设备")]));
        public Task<RecordingSource?> PickPictureAsync()
        {
            PickCount++;
            return Task.FromResult(NextPicture);
        }
        public float GetAudioLevel(RecordingSource source) => 0;
        public bool HasRecoverableRecording() => false;
        public IRecordingSession CreateSession() => throw new NotSupportedException();
        public Task<string> RecoverAsync(string destination) => throw new NotSupportedException();
    }

    private static async Task TestPictureSelection(Window owner)
    {
        var engine = new PickerEngine();
        var panel = new RecordingPanel(owner, engine, _ => null, _ => { });
        panel.Show();
        try
        {
            var picture = Named<CheckBox>(panel, "画面");
            var choose = Named<Button>(panel, "选择窗口或显示器");
            var mic = Named<CheckBox>(panel, "麦克风");
            var audio = Named<CheckBox>(panel, "电脑声音");
            var start = Named<Button>(panel, "开始录制");
            var refresh = Named<Button>(panel, "刷新音频设备");
            static void Toggle(CheckBox box) =>
                ((IToggleProvider)new CheckBoxAutomationPeer(box).GetPattern(PatternInterface.Toggle)!).Toggle();

            Toggle(picture);
            Check(picture.IsChecked == false && !start.IsEnabled, "canceling the first picture choice keeps capture off");
            Toggle(mic);
            Toggle(audio);
            engine.NextPicture = new RecordingSource(TrackKind.Picture, "window", "测试窗口");
            Toggle(picture);
            bool pickedWindow = picture.IsChecked == true && TextShown(panel, "测试窗口");
            engine.NextPicture = new RecordingSource(TrackKind.Picture, "display", "测试显示器");
            Click(choose);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            bool pickedDisplay = picture.IsChecked == true && TextShown(panel, "测试显示器");
            Check(pickedWindow && pickedDisplay && engine.PickCount == 3,
                $"picture checkbox selected window={pickedWindow}, choose button selected display={pickedDisplay}, picker calls={engine.PickCount}");

            engine.NextPicture = null;
            Click(choose);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(engine.PickCount == 4 && picture.IsChecked == true && TextShown(panel, "测试显示器"),
                "canceling a replacement preserves the selected display");
            Click(refresh);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(picture.IsChecked == true && mic.IsChecked == true && audio.IsChecked == true,
                "refreshing available devices preserves all three enabled sources");
            engine.SourcesAvailable = false;
            Click(refresh);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(!picture.IsEnabled && !choose.IsEnabled && picture.IsChecked == false && mic.IsChecked == false
                && audio.IsChecked == true && start.IsEnabled, "refresh disables unavailable sources and keeps playback ready");
        }
        finally { panel.Release(); }
    }
}
