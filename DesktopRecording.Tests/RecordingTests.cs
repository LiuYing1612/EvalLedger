using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using DesktopRecording.Contracts;
using DesktopRecording.Windows;
using NAudio.Wave;
using Windows.Graphics.Imaging;
using Windows.Media.Editing;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.Graphics.Capture;
using Windows.System;
using Windows.UI.Composition;

namespace DesktopRecording.Tests;

internal static class RecordingTests
{
    private const int Rate = 48000;
    private static void Tone(string path, double frequency, WaveFormat? format = null)
    {
        format ??= new WaveFormat(Rate, 16, 1);
        using var file = new WaveFileWriter(path, format);
        for (int i = 0; i < format.SampleRate; i++)
        {
            var value = (float)(.3 * Math.Sin(2 * Math.PI * frequency * i / format.SampleRate));
            for (int channel = 0; channel < format.Channels; channel++) file.WriteSample(value);
        }
    }
    private static string Part(string folder, TrackKind kind, double seconds, string ext) =>
        Path.Combine(folder, $"{TimeSpan.FromSeconds(seconds).Ticks:D19}-{kind}-{Guid.NewGuid():N}.{ext}");
    internal static async Task Run(string folder, Action<bool, string> check)
    {
        await CaptureOwnedVisualAsync(folder, check);
        string root = Path.Combine(folder, "RecordingDrafts");
        await SourceChangesAsync(root, check);
        using var take = new RecordingTake(root);
        var mic = Part(take.DirectoryPath, TrackKind.Microphone, 0, "wav");
        Tone(mic, 400);
        var speaker = Part(take.DirectoryPath, TrackKind.Playback, .5, "wav");
        Tone(speaker, 1000, WaveFormat.CreateIeeeFloatWaveFormat(44100, 2));
        check(!RecordingTake.Recoverable(root).Any(), "recovery skips a recording owned by a live instance");
        var m4a = await RecordingExport.SaveAsync(take.DirectoryPath, folder);
        using (var reader = new MediaFoundationReader(m4a))
        {
            check(Path.GetExtension(m4a) == ".m4a" && reader.TotalTime.TotalSeconds is > 1.4 and < 1.7,
                "audio-only export produces a decodable AAC file with the shared timeline");
            var provider = reader.ToSampleProvider();
            var samples = new float[Rate * 4 * provider.WaveFormat.Channels];
            int count = 0, read;
            while (count < samples.Length && (read = provider.Read(samples, count, samples.Length - count)) > 0) count += read;
            double Strength(double from, double pitch)
            {
                int hz = provider.WaveFormat.SampleRate, channels = provider.WaveFormat.Channels;
                int start = (int)(hz * from), length = hz / 10;
                double sin = 0, cos = 0;
                for (int j = 0; j < length; j++)
                {
                    double angle = 2 * Math.PI * pitch * j / hz;
                    float value = samples[(start + j) * channels];
                    sin += Math.Sin(angle) * value;
                    cos += Math.Cos(angle) * value;
                }
                return Math.Sqrt(sin * sin + cos * cos) / length;
            }
            check(Strength(.15, 400) > .025 && Strength(.15, 1000) < .01 &&
                Strength(.7, 400) > .025 && Strength(.7, 1000) > .025 &&
                Strength(1.2, 1000) > .025 && Strength(1.2, 400) < .01,
                "decoded audio contains the first source, both sources, then the second source");
        }
        var size = new VideoSize(1280, 720);
        var pixels = new byte[size.Width * size.Height * 4];
        Array.Fill(pixels, (byte)120);
        var frame = pixels.AsBuffer();
        var video = Part(take.DirectoryPath, TrackKind.Picture, .25, "mp4");
        using (var stop = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
            await VideoEncoder.WriteAsync(video, Stopwatch.GetTimestamp(), size, () => Task.FromResult<IBuffer?>(frame), stop.Token);
        var movie = await RecordingExport.SaveAsync(take.DirectoryPath, folder);
        var clip = await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(movie));
        check(clip.OriginalDuration.TotalSeconds > 2 && clip.EmbeddedAudioTracks.Count == 1 &&
            clip.GetVideoEncodingProperties().Width == 1280, "MP4 contains a video stream and mixed AAC audio");
        var rendered = new MediaComposition();
        rendered.Clips.Add(clip);
        async Task<byte> CenterAt(double seconds) => (await ThumbnailAsync(rendered, seconds))[(18 * 64 + 32) * 4];
        check(await CenterAt(.08) < 20 && await CenterAt(1.0) > 80, "audio-only interval in a video exports as black before the captured picture");
        File.Delete(mic);
        File.Delete(speaker);
        var silentDestination = Directory.CreateDirectory(Path.Combine(folder, "silent")).FullName;
        var silent = await RecordingExport.SaveAsync(take.DirectoryPath, silentDestination);
        var silentClip = await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(silent));
        check(silentClip.EmbeddedAudioTracks.Count == 0, "picture-only export contains no audio track");
        take.Dispose();
        check(RecordingTake.Recoverable(root).Single() == take.DirectoryPath, "completed segments can be recovered after releasing the session");
        IRecordingEngine engine = new WindowsRecordingEngine(root, () => 0);
        bool exportFailed = false;
        try { await engine.RecoverAsync(Path.Combine(folder, "does-not-exist")); }
        catch (DirectoryNotFoundException) { exportFailed = true; }
        catch (FileNotFoundException) { exportFailed = true; }
        check(exportFailed && engine.HasRecoverableRecording(), "unwritable output leaves completed segments available for retry");
        var recovered = await engine.RecoverAsync(Directory.CreateDirectory(Path.Combine(folder, "recovered")).FullName);
        check(File.Exists(recovered) && !engine.HasRecoverableRecording(), "public API recovers older drafts and clears them after export");
        using var audioDraft = new RecordingTake(root);
        Tone(Part(audioDraft.DirectoryPath, TrackKind.Microphone, 0, "wav"), 400);
        audioDraft.Dispose();
        var recoveredAudio = await engine.RecoverAsync(folder);
        using var decoded = new MediaFoundationReader(recoveredAudio);
        check(Path.GetExtension(recoveredAudio) == ".m4a" && decoded.TotalTime > TimeSpan.FromMilliseconds(900),
            "reusable engine exports a playable audio-only M4A from a draft");
    }

    private static async Task SourceChangesAsync(string root, Action<bool, string> check)
    {
        using var take = new RecordingTake(root);
        int micStarts = 0, speakerStarts = 0;
        CaptureSource Source(string name, Action started) => new(name, async (path, _, stop) =>
        {
            started();
            try { await Task.Delay(Timeout.Infinite, stop); } catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            Tone(path, 300);
        });
        var mic = Source("mic", () => Interlocked.Increment(ref micStarts));
        var speaker = Source("phones", () => Interlocked.Increment(ref speakerStarts));
        await take.SetAsync(TrackKind.Microphone, mic);
        await take.SetAsync(TrackKind.Playback, speaker);
        await Task.Delay(100);
        await take.SetAsync(TrackKind.Playback, speaker);
        await take.SetAsync(TrackKind.Microphone, null);
        check(take.Has(TrackKind.Playback) && !take.Has(TrackKind.Microphone) && speakerStarts == 1 && micStarts == 1,
            "turning off the mic keeps the original playback capture running");
        var fault = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        take.SourceFailed += (_, text) => fault.TrySetResult(text);
        await take.SetAsync(TrackKind.Microphone, new CaptureSource("removed", (_, _, _) => throw new IOException("device removed")));
        check(await fault.Task.WaitAsync(TimeSpan.FromSeconds(4)) == "device removed" && take.Has(TrackKind.Playback),
            "losing one device reports that source and preserves the other");
        await take.PauseAsync();
        var frozen = take.Elapsed;
        await Task.Delay(120);
        check(!take.Running && take.Elapsed == frozen, "pause excludes wall-clock time");
        await take.SetAsync(TrackKind.Playback, speaker);
        await Task.Delay(100);
        await take.SetAsync(TrackKind.Playback, null);
        check(!take.Running && take.Elapsed > frozen && speakerStarts == 2, "resume and all-sources-off update a single timeline");
        take.Dispose();
        RecordingTake.Clean(root, take.DirectoryPath);
    }

    private static async Task<byte[]> ThumbnailAsync(MediaComposition movie, double seconds, int width = 64, int height = 36)
    {
        using var thumbnail = await movie.GetThumbnailAsync(TimeSpan.FromSeconds(seconds), width, height, VideoFramePrecision.NearestFrame);
        var decoder = await BitmapDecoder.CreateAsync(thumbnail);
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, new BitmapTransform(),
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        return data.DetachPixelData();
    }

    // The WGC target is an off-screen synthetic visual with one green corner.
    private static async Task CaptureOwnedVisualAsync(string folder, Action<bool, string> check)
    {
        var controller = DispatcherQueueController.CreateOnDedicatedThread();
        var ready = new TaskCompletionSource<(GraphicsCaptureItem Desktop, GraphicsCaptureItem Window)>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        Compositor? compositor = null;
        SpriteVisual? sprite = null;
        SpriteVisual? marker = null;
        SpriteVisual? stroke = null;
        try
        {
            controller.DispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    compositor = new Compositor();
                    sprite = compositor.CreateSpriteVisual();
                    sprite.Size = new System.Numerics.Vector2(1920, 1080);
                    sprite.Brush = compositor.CreateColorBrush(global::Windows.UI.Color.FromArgb(255, 255, 0, 0));
                    marker = compositor.CreateSpriteVisual();
                    marker.Size = new System.Numerics.Vector2(321, 359);
                    marker.Brush = compositor.CreateColorBrush(global::Windows.UI.Color.FromArgb(255, 0, 255, 0));
                    sprite.Children.InsertAtTop(marker);
                    stroke = compositor.CreateSpriteVisual();
                    stroke.Offset = new System.Numerics.Vector3(1201, 80, 0);
                    stroke.Size = new System.Numerics.Vector2(1, 80);
                    stroke.Brush = compositor.CreateColorBrush(global::Windows.UI.Color.FromArgb(255, 255, 255, 255));
                    sprite.Children.InsertAtTop(stroke);
                    ready.SetResult((GraphicsCaptureItem.CreateFromVisual(sprite), GraphicsCaptureItem.CreateFromVisual(marker)));
                }
                catch (Exception ex) { ready.SetException(ex); }
            });
            var (target, smallWindow) = await ready.Task.WaitAsync(TimeSpan.FromSeconds(8));
            using var capture = new WindowFrames(target);
            var time = Stopwatch.StartNew();
            while (time.Elapsed < TimeSpan.FromSeconds(6))
            {
                var frame = await capture.ReadAsync(_ => { });
                if (frame != null)
                {
                    var size = capture.OutputSize;
                    var pixel = frame.ToArray((uint)((size.Height / 2 * size.Width + size.Width / 2) * 4), 4);
                    if (pixel[2] > 170 && pixel[1] < 70 && pixel[0] < 70)
                    {
                        check(true, "Windows Graphics Capture returns the selected synthetic visual through the real D3D frame pool");
                        var engine = new WindowsRecordingEngine(Path.Combine(folder, "host-drafts"), () => 0);
                        var session = engine.CreateSession();
                        var source = new WindowsRecordingEngine.PictureTarget(target);
                        await session.SetSourceAsync(TrackKind.Picture, new WindowsRecordingEngine.PictureTarget(smallWindow));
                        await Task.Delay(1300);
                        await session.SetSourceAsync(TrackKind.Picture, source);
                        var desktopStart = session.Elapsed;
                        await Task.Delay(1800);
                        await session.SetSourceAsync(TrackKind.Picture, source);
                        var windowsSession = (WindowsRecordingSession)session;
                        await windowsSession.SetDesktopLockedAsync(true);
                        bool rejected = false;
                        try { await session.SetSourceAsync(TrackKind.Picture, source); }
                        catch (InvalidOperationException) { rejected = true; }
                        await windowsSession.SetDesktopLockedAsync(false);
                        check(rejected && !session.Running, "independent session pauses on lock, rejects capture while locked and stays paused on unlock");
                        check(!session.Running && session.Elapsed > TimeSpan.FromSeconds(1), "public session starts, keeps the selected target and pauses");
                        var file = await session.StopAsync(folder);
                        var result = await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(file));
                        check(result.OriginalDuration > TimeSpan.FromMilliseconds(500) && result.EmbeddedAudioTracks.Count == 0 &&
                            !engine.HasRecoverableRecording(), "public session exports playable MP4 and releases its draft");
                        var movie = new MediaComposition();
                        movie.Clips.Add(result);
                        var window = await ThumbnailAsync(movie, .7);
                        check(window[(18 * 64 + 32) * 4 + 1] > 170 && window[(18 * 64 + 2) * 4 + 1] < 30,
                            "odd-sized window survives a source switch with its proportions intact");
                        var bytes = await ThumbnailAsync(movie, desktopStart.TotalSeconds + .8);
                        check(bytes[(6 * 64 + 8) * 4 + 1] > 170 && bytes[(30 * 64 + 8) * 4 + 2] > 170,
                            "decoded MP4 keeps the green marker at the top left and the bottom left red");
                        var properties = result.GetVideoEncodingProperties();
                        check(properties.Width == 1920 && properties.Height == 1080,
                            $"1080p desktop pixels survive capture and final export (got {properties.Width}x{properties.Height})");
                        var full = await ThumbnailAsync(movie, desktopStart.TotalSeconds + .8, 1920, 1080);
                        int line = (120 * 1920 + 1201) * 4 + 1;
                        check(full[line] - Math.Max(full[line - 4], full[line + 4]) > 90,
                            "a one-pixel desktop stroke remains distinct from both adjacent pixels after export");
                        check((double)properties.FrameRate.Numerator / properties.FrameRate.Denominator >= 29,
                            "exported video targets 30 frames per second for desktop motion");
                        return;
                    }
                }
                await Task.Delay(60);
            }
            throw new InvalidOperationException("No red frame from the test-owned visual.");
        }
        finally
        {
            controller.DispatcherQueue.TryEnqueue(() => { stroke?.Dispose(); marker?.Dispose(); sprite?.Dispose(); compositor?.Dispose(); });
            await controller.ShutdownQueueAsync();
        }
    }
}
