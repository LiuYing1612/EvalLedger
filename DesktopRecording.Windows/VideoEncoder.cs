using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.Storage.Streams;

namespace DesktopRecording.Windows;

internal readonly record struct VideoSize(int Width, int Height)
{
    internal static VideoSize ForCapture(int width, int height)
    {
        if (width < 1 || height < 1) throw new InvalidOperationException("所选画面没有有效尺寸。");
        // Keep native pixels up through UHD, including portrait monitors. H.264 needs even dimensions.
        double scale = Math.Min(1, Math.Min(3840d / Math.Max(width, height), 2160d / Math.Min(width, height)));
        static int Even(double pixels) => Math.Max(64, ((int)Math.Round(pixels) + 1) & ~1);
        return new(Even(width * scale), Even(height * scale));
    }
}

internal static class VideoEncoder
{
    private const int FramesPerSecond = 30;
    // MF_MT_DEFAULT_STRIDE is positive for a top-down RGB buffer.
    private static readonly Guid DefaultStride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    internal static MediaEncodingProfile Profile(VideoSize size, bool audio)
    {
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        profile.Video.Width = (uint)size.Width;
        profile.Video.Height = (uint)size.Height;
        profile.Video.FrameRate.Numerator = FramesPerSecond;
        profile.Video.FrameRate.Denominator = 1;
        long bitsPerSecond = (long)size.Width * size.Height * FramesPerSecond / 5;
        profile.Video.Bitrate = (uint)Math.Clamp(bitsPerSecond, 1_000_000, 50_000_000);
        if (!audio) profile.Audio = null;
        return profile;
    }

    internal static VideoStreamDescriptor Descriptor(VideoSize size)
    {
        var raw = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)size.Width, (uint)size.Height);
        raw.Properties[DefaultStride] = (uint)(size.Width * 4);
        raw.FrameRate.Numerator = FramesPerSecond;
        raw.FrameRate.Denominator = 1;
        return new VideoStreamDescriptor(raw);
    }

    internal static async Task WriteAsync(string path, long origin, VideoSize size, Func<Task<IBuffer?>> nextFrame, CancellationToken stop)
    {
        var folder = await StorageFolder.GetFolderFromPathAsync(System.IO.Path.GetDirectoryName(path)!);
        var file = await folder.CreateFileAsync(System.IO.Path.GetFileName(path), CreationCollisionOption.FailIfExists);
        using var output = await file.OpenAsync(FileAccessMode.ReadWrite);
        var source = new MediaStreamSource(Descriptor(size)) { BufferTime = TimeSpan.Zero };
        source.Starting += (_, e) => e.Request.SetActualStartPosition(TimeSpan.Zero);
        var period = TimeSpan.FromSeconds(1d / FramesPerSecond);
        var black = new byte[size.Width * size.Height * 4].AsBuffer();
        Exception? failure = null;
        TimeSpan next = TimeSpan.Zero;
        source.SampleRequested += async (_, e) =>
        {
            var deferral = e.Request.GetDeferral();
            try
            {
                var wait = next - Stopwatch.GetElapsedTime(origin);
                if (wait > TimeSpan.Zero) await Task.Delay(wait, stop).ConfigureAwait(false);
                if (stop.IsCancellationRequested || failure != null) return;
                var buffer = await nextFrame().ConfigureAwait(false) ?? black;
                if (stop.IsCancellationRequested) return;
                var stamp = next == TimeSpan.Zero ? TimeSpan.Zero : Stopwatch.GetElapsedTime(origin);
                var sample = MediaStreamSample.CreateFromBuffer(buffer, stamp);
                sample.Duration = period;
                e.Request.Sample = sample;
                next += period;
                if (next <= stamp) next = stamp + period;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex) { failure = ex; }
            finally { deferral.Complete(); }
        };
        var encoder = new MediaTranscoder();
        var prepared = await encoder.PrepareMediaStreamSourceTranscodeAsync(source, output, Profile(size, false));
        if (!prepared.CanTranscode) throw new InvalidOperationException("系统 H.264 编码器不可用：" + prepared.FailureReason);
        await prepared.TranscodeAsync();
        if (failure != null) throw new InvalidOperationException(failure.Message, failure);
    }
}
