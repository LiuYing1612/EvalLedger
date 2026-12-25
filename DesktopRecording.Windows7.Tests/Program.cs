using System.Drawing;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using DesktopRecording.Contracts;
using DesktopRecording.Windows7;
using NAudio.MediaFoundation;
using NAudio.Wave;

namespace DesktopRecording.Windows7.Tests;

internal static class Program
{
    private static int checks;
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
        checks++;
        Console.WriteLine("PASS " + message);
    }

    private sealed class TestWindow : Form
    {
        protected override bool ShowWithoutActivation => true;
        internal TestWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-24000, -24000);
            Size = new Size(320, 200);
            ShowInTaskbar = false;
            BackColor = Color.Red;
            Text = "Recorder synthetic red window";
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 2 && args[0] == "--crash-draft") return RecordUntilFirstCommit(args[1]);
            if (args.Length != 1 || (args[0] != "x86" && args[0] != "x64"))
                throw new ArgumentException("Pass the expected process architecture: x86 or x64.");
            Check((IntPtr.Size == 8 ? "x64" : "x86") == args[0], "native process bitness " + args[0]);
            var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "legacy-rec-test-" + Guid.NewGuid().ToString("N"))).FullName;
            try { Run(root).GetAwaiter().GetResult(); }
            finally { Directory.Delete(root, true); }
            Console.WriteLine(checks + " passed");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static async Task Run(string root)
    {
        string drafts = Path.Combine(root, "drafts");
        var engine = new Windows7RecordingEngine(drafts, () => IntPtr.Zero);
        var caps = await engine.GetCapabilitiesAsync();
        Check(caps.Mp4Error == null, "native H.264 probe " + caps.Mp4Error);
        Check(caps.AacError == null, "native AAC probe " + caps.AacError);
        Check(caps.ApplicationAudioError != null, "capabilities explain the endpoint scope");
        Check(caps.Microphones.All(s => s.Kind == TrackKind.Microphone) &&
            caps.PlaybackDevices.All(s => s.Kind == TrackKind.Playback), "enumerated devices keep their source kinds");

        // The only captured target is a test-created, offscreen, solid red window.
        // Endpoint capabilities are enumerated; no audio or display device is opened for capture.
        var created = new TaskCompletionSource<TestWindow>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ui = new Thread(() =>
        {
            using var form = new TestWindow();
            form.Shown += (_, _) => created.SetResult(form);
            Application.Run(form);
        });
        ui.SetApartmentState(ApartmentState.STA);
        ui.IsBackground = true;
        ui.Start();
        var testWindow = await created.Task;
        var session = engine.CreateSession();
        var failure = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.SourceFailed += (k, m) => { if (k == TrackKind.Picture) failure.TrySetResult(m); };
        try
        {
            var selected = PictureTarget.Window(testWindow.Handle, "Synthetic red window");
            var pixels = selected.Read(CancellationToken.None, _ => { });
            var y = pixels[MovieWriter.Height / 2 * MovieWriter.Width + MovieWriter.Width / 2];
            var uv = MovieWriter.Width * MovieWriter.Height + MovieWriter.Height / 4 * MovieWriter.Width + MovieWriter.Width / 2;
            Check(!selected.IsMonitor && y > 70 && y < 100 && pixels[uv + 1] > 210,
                "PrintWindow returns red pixels from the selected offscreen window");
            await session.SetSourceAsync(TrackKind.Picture, selected);
            await Task.Delay(700);
            await session.SetSourceAsync(TrackKind.Picture, selected);
            var unavailable = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            session.SourceFailed += (k, m) => { if (k == TrackKind.Microphone) unavailable.TrySetResult(m); };
            var missing = new DesktopRecording.Windows.AudioEndpoint(TrackKind.Microphone, Guid.NewGuid().ToString("N"), "Missing synthetic endpoint");
            await session.SetSourceAsync(TrackKind.Microphone, missing);
            Check(await Task.WhenAny(unavailable.Task, Task.Delay(5000)) == unavailable.Task &&
                session.Has(TrackKind.Picture) && !session.Has(TrackKind.Microphone), "missing audio endpoint leaves the selected picture running");
            var implementation = (RecordingSession)session;
            await implementation.SetDesktopLockedAsync(true);
            var paused = session.Elapsed;
            await Task.Delay(200);
            Check(!session.Running && session.Elapsed == paused && paused > TimeSpan.FromMilliseconds(500),
                "the session-lock handler pauses tracks and freezes the clock");
            bool blocked = false;
            try { await session.SetSourceAsync(TrackKind.Picture, selected); }
            catch (InvalidOperationException) { blocked = true; }
            await implementation.SetDesktopLockedAsync(false);
            Check(blocked && !session.Running, "locked sessions reject capture and unlocking waits for explicit resume");
            await session.SetSourceAsync(TrackKind.Picture, selected);
            await Task.Delay(500);
            testWindow.BeginInvoke(new Action(testWindow.Close));
            Check(await Task.WhenAny(failure.Task, Task.Delay(6000)) == failure.Task &&
                !session.Has(TrackKind.Picture) && !session.Running, "closing the selected window reports its loss and pauses");
            Check(!engine.HasRecoverableRecording(), "a live session holds its draft lease");
            bool failed = false;
            try { await session.StopAsync(Path.Combine(root, "missing")); }
            catch (DirectoryNotFoundException) { failed = true; }
            Check(failed && engine.HasRecoverableRecording(), "export failure preserves completed picture segments");
            var file = await engine.RecoverAsync(root);
            var codecs = Codecs(file);
            Check(codecs.Contains("34363248") && !codecs.Contains("00001610"), "picture-only MP4 contains H.264 without AAC");
            using var movie = new MovieReader(file);
            var picture = movie.At(TimeSpan.FromMilliseconds(350).Ticks);
            Check(movie.Duration > TimeSpan.FromSeconds(1).Ticks && picture != null && picture[uv + 1] > 210,
                "recovered MP4 decodes the red target across pause and resume");
            Check(!engine.HasRecoverableRecording(), "successful recovery releases the draft");
        }
        finally { if (!testWindow.IsDisposed) testWindow.BeginInvoke(new Action(testWindow.Close)); ui.Join(4000); }

        using var draft = new Draft(drafts);
        string Part(TrackKind k, double t, string ext) => Path.Combine(draft.Folder, $"{TimeSpan.FromSeconds(t).Ticks:D19}-{k}-{Guid.NewGuid():N}.{ext}");
        Tone(Part(TrackKind.Microphone, 0, "wav"), new WaveFormat(48000, 16, 1), 400);
        Tone(Part(TrackKind.Playback, .5, "wav"), WaveFormat.CreateIeeeFloatWaveFormat(44100, 2), 1000);
        var m4a = Timeline.Export(draft.Folder, root, "tone");
        Check(Path.GetExtension(m4a) == ".m4a" && Codecs(m4a).Contains("00001610"), "audio-only composition is MPEG-4 AAC");
        using (var audio = new MediaFoundationReader(m4a))
        {
            var provider = audio.ToSampleProvider();
            int rate = provider.WaveFormat.SampleRate, channels = provider.WaveFormat.Channels;
            float[] samples = new float[rate * channels * 2];
            int got = 0, n;
            while (got < samples.Length && (n = provider.Read(samples, got, samples.Length - got)) > 0) got += n;
            Check(got > 1.42 * rate * channels && got < 1.65 * rate * channels, "AAC duration includes the half-second overlap");
            double Level(double t, double pitch)
            {
                int start = (int)(rate * t), length = rate / 10;
                double sine = 0, cosine = 0;
                for (int j = 0; j < length; j++)
                {
                    double angle = 2 * Math.PI * pitch * j / rate;
                    double v = samples[(start + j) * channels];
                    sine += v * Math.Sin(angle); cosine += v * Math.Cos(angle);
                }
                return Math.Sqrt(sine * sine + cosine * cosine) / length;
            }
            Check(Level(.15, 400) > .02 && Level(.15, 1000) < .01 &&
                Level(.7, 400) > .02 && Level(.7, 1000) > .02 &&
                Level(1.2, 1000) > .02 && Level(1.2, 400) < .01,
                "decoded AAC contains mic only, mixed sources, then playback only after resampling");
        }

        var gray = MovieWriter.BlackFrame();
        for (int i = 0; i < MovieWriter.Width * MovieWriter.Height; i++) gray[i] = 120;
        using (var writer = new MovieWriter(Part(TrackKind.Picture, .4, "mp4"), true, false))
        {
            for (int i = 0; i < 8; i++)
                writer.Picture(gray, MovieWriter.FrameTicks(i), MovieWriter.FrameTicks(i + 1) - MovieWriter.FrameTicks(i));
            writer.Finish();
        }
        var av = Timeline.Export(draft.Folder, root, "combined");
        var tracks = Codecs(av);
        Check(tracks.Contains("34363248") && tracks.Contains("00001610"), "combined MP4 contains H.264 and AAC tracks");
        using var decoded = new MovieReader(av);
        byte Luma(double t) => decoded.At(TimeSpan.FromSeconds(t).Ticks)![MovieWriter.Height / 2 * MovieWriter.Width + MovieWriter.Width / 2];
        Check(Luma(.15) < 25 && Luma(.65) > 100 && Luma(1.2) < 25, "picture-off intervals decode as black before and after the picture");
        string interrupted = Path.Combine(root, "interrupted");
        using var child = Process.Start(new ProcessStartInfo
        {
            FileName = typeof(Program).Assembly.Location,
            Arguments = "--crash-draft \"" + interrupted + "\"",
            UseShellExecute = false, CreateNoWindow = true
        });
        try { Check(child.WaitForExit(55000) && child.ExitCode == 0, "child exits abruptly with a committed 30-second segment and a write in progress"); }
        finally { if (!child.HasExited) { child.Kill(); child.WaitForExit(); } }
        var restarted = new Windows7RecordingEngine(interrupted, () => IntPtr.Zero);
        Check(restarted.HasRecoverableRecording(), "fresh engine discovers the interrupted process's draft");
        var restored = await restarted.RecoverAsync(root);
        using var recovered = new MovieReader(restored);
        Check(recovered.Duration >= TimeSpan.FromSeconds(29).Ticks && recovered.Duration <= TimeSpan.FromSeconds(32).Ticks &&
            !restarted.HasRecoverableRecording(), "recovery publishes the completed 30-second prefix and clears the draft");
    }

    // Exit without Stop/Dispose during the second real segment. The test process
    // owns every pixel of this HWND and never selects a screen or an endpoint.
    private static int RecordUntilFirstCommit(string drafts)
    {
        using var window = new TestWindow();
        window.Shown += async (_, _) =>
        {
            try
            {
                var engine = new Windows7RecordingEngine(drafts, () => window.Handle);
                var session = engine.CreateSession();
                await session.SetSourceAsync(TrackKind.Picture, PictureTarget.Window(window.Handle, window.Text));
                var take = Directory.GetDirectories(drafts).Single();
                var timer = Stopwatch.StartNew();
                while (timer.Elapsed.TotalSeconds < 45)
                {
                    if (Draft.Parts(take).Any() && Directory.GetFiles(take, "*.writing.mp4").Length > 0)
                        Environment.Exit(0);
                    await Task.Delay(100);
                }
                Environment.Exit(2);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); Environment.Exit(1); }
        };
        Application.Run(window);
        return 2;
    }

    private static void Tone(string path, WaveFormat format, double pitch)
    {
        using var stream = new WaveFileWriter(path, format);
        for (int i = 0; i < format.SampleRate; i++)
        {
            var value = (float)(.3 * Math.Sin(2 * Math.PI * pitch * i / format.SampleRate));
            for (int c = 0; c < format.Channels; c++) stream.WriteSample(value);
        }
    }

    private static List<string> Codecs(string path)
    {
        MediaFoundationInterop.MFCreateSourceReaderFromURL(path, null, out var reader);
        try
        {
            var codecs = new List<string>();
            for (int i = 0; ; i++)
            {
                IMFMediaType type;
                try { reader.GetNativeMediaType(i, 0, out type); }
                catch (COMException ex) when ((uint)ex.ErrorCode == 0xc00d36b3) { break; }
                try
                {
                    type.GetGUID(MediaFoundationAttributes.MF_MT_SUBTYPE, out var id);
                    codecs.Add(id.ToString().Substring(0, 8));
                }
                finally { Marshal.ReleaseComObject(type); }
            }
            return codecs;
        }
        finally { Marshal.ReleaseComObject(reader); }
    }
}
