using DesktopRecording.Contracts;
using NAudio.CoreAudioApi;
using Windows.Graphics.Capture;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage.Streams;

namespace DesktopRecording.Windows;

public sealed class WindowsRecordingEngine : IRecordingEngine
{
    private readonly string drafts;
    private readonly Func<nint> pickerOwner;
    private readonly string filePrefix;

    public WindowsRecordingEngine(string draftsDirectory, Func<nint> pickerOwner, string filePrefix = "Recording")
    {
        drafts = Path.TrimEndingDirectorySeparator(Path.GetFullPath(draftsDirectory));
        this.pickerOwner = pickerOwner ?? throw new ArgumentNullException(nameof(pickerOwner));
        if (string.IsNullOrWhiteSpace(filePrefix) || filePrefix.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("录制文件名前缀无效。", nameof(filePrefix));
        this.filePrefix = filePrefix;
    }

    internal sealed class PictureTarget(GraphicsCaptureItem item) :
        RecordingSource(TrackKind.Picture, Guid.NewGuid().ToString("N"), item.DisplayName)
    {
        internal GraphicsCaptureItem Item { get; } = item;
    }

    public async Task<RecordingCapabilities> GetCapabilitiesAsync()
    {
        string? pictureError;
        try { pictureError = GraphicsCaptureSession.IsSupported() ? null : "此 Windows 会话不支持窗口或显示器捕获。"; }
        catch (Exception ex) { pictureError = "画面捕获不可用：" + ex.Message; }
        var microphones = Devices(DataFlow.Capture, out var micError);
        var playback = Devices(DataFlow.Render, out var playbackError);
        var mp4Error = await ProbeEncoderAsync(true);
        var aacError = await ProbeEncoderAsync(false);
        return new(pictureError, mp4Error, aacError, micError, playbackError, "当前支持按播放设备录音。",
            microphones, playback);
    }

    private static IReadOnlyList<RecordingSource> Devices(DataFlow flow, out string? error)
    {
        var label = flow == DataFlow.Capture ? "麦克风" : "播放设备";
        try
        {
            var devices = AudioEndpoint.List(flow);
            error = devices.Count == 0 ? "没有可用的" + label + "。" : null;
            return devices;
        }
        catch (Exception ex) { error = label + "不可用：" + ex.Message; return []; }
    }

    internal static async Task<string?> ProbeEncoderAsync(bool video)
    {
        var label = video ? "H.264 视频编码器" : "AAC 音频编码器";
        try
        {
            var probeSize = new VideoSize(1920, 1080);
            IMediaStreamDescriptor descriptor = video
                ? VideoEncoder.Descriptor(probeSize)
                : new AudioStreamDescriptor(AudioEncodingProperties.CreatePcm(48000, 2, 16));
            var source = new MediaStreamSource(descriptor);
            using var output = new InMemoryRandomAccessStream();
            var profile = video ? VideoEncoder.Profile(probeSize, false) : MediaEncodingProfile.CreateM4a(AudioEncodingQuality.High);
            var prepared = await new MediaTranscoder().PrepareMediaStreamSourceTranscodeAsync(source, output, profile);
            return prepared.CanTranscode ? null : label + "不可用：" + prepared.FailureReason;
        }
        catch (Exception ex) { return label + "不可用：" + ex.Message; }
    }

    public async Task<RecordingSource?> PickPictureAsync()
    {
        if (!GraphicsCaptureSession.IsSupported()) throw new InvalidOperationException("此 Windows 会话不支持窗口或显示器捕获。");
        var picker = new GraphicsCapturePicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, pickerOwner());
        var item = await picker.PickSingleItemAsync();
        return item == null ? null : new PictureTarget(item);
    }

    public float GetAudioLevel(RecordingSource source) =>
        source is AudioEndpoint device ? device.Peak() : throw new ArgumentException("请选择一个音频设备。", nameof(source));

    public IRecordingSession CreateSession() => new WindowsRecordingSession(drafts, filePrefix);
    public bool HasRecoverableRecording() => RecordingTake.Recoverable(drafts).Any();

    public async Task<string> RecoverAsync(string destination)
    {
        var folder = RecordingTake.Recoverable(drafts).FirstOrDefault() ?? throw new IOException("没有待恢复的已完成分段。");
        string result;
        using (RecordingTake.OpenLease(folder))
        {
            if (File.Exists(Path.Combine(folder, "saved"))) throw new IOException("该分段已被其他实例恢复。");
            result = await RecordingExport.SaveAsync(folder, destination, filePrefix);
            RecordingTake.MarkSaved(folder);
        }
        RecordingTake.Clean(drafts, folder);
        return result;
    }
}
