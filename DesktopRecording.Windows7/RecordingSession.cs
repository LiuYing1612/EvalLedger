using System.Diagnostics;
using System.Globalization;
using DesktopRecording.Contracts;
using DesktopRecording.Windows;
using Microsoft.Win32;
using NAudio.Wave;

namespace DesktopRecording.Windows7;

internal sealed class Draft : IDisposable
{
    internal string Folder { get; }
    private readonly FileStream lease;
    internal Draft(string root)
    {
        Directory.CreateDirectory(root);
        Folder = Directory.CreateDirectory(Path.Combine(root, "take-" + Guid.NewGuid().ToString("N"))).FullName;
        lease = Lock(Folder);
    }
    internal static FileStream Lock(string folder) => new(Path.Combine(folder, "session.lock"),
        FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    internal static void Saved(string folder) => File.WriteAllText(Path.Combine(folder, "saved"), "");
    public void Dispose() => lease.Dispose();

    internal sealed class Part(TrackKind kind, long start, string path)
    {
        internal readonly TrackKind Kind = kind;
        internal readonly long Start = start;
        internal readonly string Path = path;
        internal long Duration()
        {
            if (Kind == TrackKind.Picture) { using var reader = new MovieReader(Path); return reader.Duration; }
            using var wav = new WaveFileReader(Path);
            return wav.Length / wav.WaveFormat.BlockAlign * TimeSpan.TicksPerSecond / wav.WaveFormat.SampleRate;
        }
    }

    internal static IEnumerable<Part> Parts(string folder)
    {
        foreach (var path in Directory.EnumerateFiles(folder).OrderBy(s => s, StringComparer.Ordinal))
        {
            var fields = Path.GetFileNameWithoutExtension(path).Split('-');
            if (fields.Length != 3 || !Guid.TryParseExact(fields[2], "N", out _) ||
                !long.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out var start) ||
                !Enum.TryParse(fields[1], out TrackKind kind) || !Enum.IsDefined(typeof(TrackKind), kind) ||
                Path.GetExtension(path) != (kind == TrackKind.Picture ? ".mp4" : ".wav")) continue;
            yield return new Part(kind, start, path);
        }
    }

    internal static IEnumerable<string> Recoverable(string root)
    {
        if (!Directory.Exists(root)) yield break;
        foreach (var folder in Directory.EnumerateDirectories(root, "take-*").OrderBy(s => s, StringComparer.Ordinal))
        {
            if (!Guid.TryParseExact(Path.GetFileName(folder).Substring(5), "N", out _)) continue;
            try
            {
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) continue;
                using var check = Lock(folder);
                if (File.Exists(Path.Combine(folder, "saved")) || !Parts(folder).Any()) continue;
            }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            yield return folder;
        }
    }

    internal static void Clean(string root, string folder)
    {
        var info = new DirectoryInfo(folder);
        if (!string.Equals(info.Parent?.FullName, new DirectoryInfo(root).FullName.TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase) || !info.Name.StartsWith("take-", StringComparison.Ordinal) ||
            !Guid.TryParseExact(info.Name.Substring(5), "N", out _) || (info.Attributes & FileAttributes.ReparsePoint) != 0) return;
        foreach (var file in info.EnumerateFiles()) file.Delete();
        info.Delete();
    }
}

internal sealed class RecordingSession : IRecordingSession
{
    private readonly string root, prefix;
    private readonly Draft draft;
    private readonly object state = new();
    private readonly SemaphoreSlim gate = new(1);
    private readonly Stopwatch clock = new();
    private readonly Dictionary<TrackKind, Live> active = new();
    private string warning = "";
    private bool finished;
    private bool desktopLocked;
    private long lockGeneration;

    internal RecordingSession(string root, string prefix)
    {
        this.root = root;
        this.prefix = prefix;
        draft = new Draft(root);
        try { SystemEvents.SessionSwitch += SessionChanged; }
        catch { draft.Dispose(); Draft.Clean(root, draft.Folder); throw; }
    }

    private void SessionChanged(object sender, SessionSwitchEventArgs args)
    {
        if (args.Reason != SessionSwitchReason.SessionLock && args.Reason != SessionSwitchReason.SessionUnlock) return;
        _ = SetDesktopLockedAsync(args.Reason == SessionSwitchReason.SessionLock);
    }

    internal async Task SetDesktopLockedAsync(bool locked)
    {
        TrackKind[] affected;
        lock (state)
        {
            desktopLocked = locked;
            if (!desktopLocked) return;
            lockGeneration++;
            affected = active.Keys.ToArray();
        }
        try { await PauseAsync().ConfigureAwait(false); }
        catch (Exception ex) { foreach (var kind in affected) SourceFailed?.Invoke(kind, ex.Message); }
    }

    private sealed class Live(RecordingSource source)
    {
        internal readonly RecordingSource Source = source;
        internal readonly CancellationTokenSource Stop = new();
        internal Task Worker = Task.CompletedTask;
    }

    public bool Running { get { lock (state) return clock.IsRunning; } }
    public TimeSpan Elapsed { get { lock (state) return clock.Elapsed; } }
    public bool Has(TrackKind kind) { lock (state) return active.ContainsKey(kind); }
    public string PictureWarning => Volatile.Read(ref warning);
    public event Action<TrackKind, string>? SourceFailed;

    public async Task SetSourceAsync(TrackKind kind, RecordingSource? source)
    {
        if (source != null && (source.Kind != kind || !(source is AudioEndpoint || source is PictureTarget)))
            throw new ArgumentException("请选择此录制引擎提供的对应来源。", nameof(source));
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (finished) throw new InvalidOperationException("录制会话已结束。");
            long generation;
            lock (state)
            {
                if (source != null && desktopLocked) throw new InvalidOperationException("锁屏期间无法开始录制。");
                if (active.TryGetValue(kind, out var same) && same.Source.Id == source?.Id) return;
                generation = lockGeneration;
            }
            if (source != null)
            {
                var error = await Task.Run(() => MovieWriter.Probe(kind == TrackKind.Picture)).ConfigureAwait(false);
                if (error != null) throw new InvalidOperationException(error);
            }
            Live? old;
            lock (state)
            {
                active.TryGetValue(kind, out old);
                active.Remove(kind);
                if (active.Count == 0) clock.Stop();
            }
            if (old != null) await StopTracks(new[] { old }).ConfigureAwait(false);
            if (kind == TrackKind.Picture) Volatile.Write(ref warning, "");
            if (source == null) return;
            lock (state)
            {
                if (desktopLocked || generation != lockGeneration) throw new InvalidOperationException("录制已因锁屏暂停，请解锁后继续。");
                var live = new Live(source);
                active.Add(kind, live);
                clock.Start();
                live.Worker = Task.Run(() => Record(live));
            }
        }
        finally { gate.Release(); }
    }

    private async Task Record(Live live)
    {
        var stop = live.Stop.Token;
        var source = live.Source;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                long offset, origin;
                lock (state) { offset = clock.Elapsed.Ticks; origin = Stopwatch.GetTimestamp(); }
                string extension = source.Kind == TrackKind.Picture ? ".mp4" : ".wav";
                string stem = Path.Combine(draft.Folder, $"{offset:D19}-{source.Kind}-{Guid.NewGuid():N}");
                string path = stem + ".writing" + extension;
                using var slice = CancellationTokenSource.CreateLinkedTokenSource(stop);
                slice.CancelAfter(TimeSpan.FromSeconds(30));
                try
                {
                    if (source is PictureTarget picture)
                        picture.Record(path, origin, slice.Token, message => Volatile.Write(ref warning, message));
                    else await ((AudioEndpoint)source).RecordAsync(path, source.Kind == TrackKind.Playback, origin, slice.Token).ConfigureAwait(false);
                }
                finally
                {
                    bool usable = false;
                    if (File.Exists(path))
                    {
                        try { usable = new Draft.Part(source.Kind, offset, path).Duration() > 0; }
                        catch (Exception) { /* An interrupted writer may have no media header. */ }
                    }
                    if (usable) File.Move(path, stem + extension);
                }
                if (!stop.IsCancellationRequested && !File.Exists(stem + extension)) throw new IOException("当前来源未生成可用分段。");
            }
        }
        catch (Exception ex)
        {
            lock (state)
            {
                if (!active.TryGetValue(source.Kind, out var current) || current != live) throw;
                active.Remove(source.Kind);
                if (active.Count == 0) clock.Stop();
            }
            live.Stop.Dispose();
            SourceFailed?.Invoke(source.Kind, ex.Message);
        }
    }

    private static async Task StopTracks(Live[] tracks)
    {
        foreach (var t in tracks) t.Stop.Cancel();
        try { await Task.WhenAll(tracks.Select(t => t.Worker)).ConfigureAwait(false); }
        finally { foreach (var t in tracks) t.Stop.Dispose(); }
    }

    private Task Pause()
    {
        Live[] tracks;
        lock (state)
        {
            clock.Stop();
            tracks = active.Values.ToArray();
            active.Clear();
        }
        Volatile.Write(ref warning, "");
        return StopTracks(tracks);
    }

    public async Task PauseAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try { if (!finished) await Pause().ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    public async Task<string> StopAsync(string destination)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (finished) throw new InvalidOperationException("录制会话已结束。");
            finished = true;
            SystemEvents.SessionSwitch -= SessionChanged;
            bool saved = false;
            try
            {
                await Pause().ConfigureAwait(false);
                string result = await Task.Run(() => Timeline.Export(draft.Folder, destination, prefix)).ConfigureAwait(false);
                Draft.Saved(draft.Folder);
                saved = true;
                return result;
            }
            finally
            {
                draft.Dispose();
                if (saved || !Draft.Parts(draft.Folder).Any()) Draft.Clean(root, draft.Folder);
            }
        }
        finally { gate.Release(); }
    }
}
