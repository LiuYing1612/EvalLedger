using System.Diagnostics;
using System.Globalization;
using System.IO;
using DesktopRecording.Contracts;
using Windows.Graphics.Capture;
using Windows.Storage;

namespace DesktopRecording.Windows;

internal sealed record CaptureSource(string Id, Func<string, long, CancellationToken, Task> Write)
{
    internal static CaptureSource Audio(AudioEndpoint endpoint, bool playback) => new(endpoint.Id,
        (path, origin, stop) => endpoint.RecordAsync(path, playback, origin, stop));
    internal static CaptureSource Picture(GraphicsCaptureItem item, Action<string> status, string id) => new(id,
        async (path, origin, stop) =>
        {
            using var frames = new WindowFrames(item);
            await VideoEncoder.WriteAsync(path, origin, frames.OutputSize, () => frames.ReadAsync(status), stop);
        });
}

// Source changes operate only on the affected track. All three tracks use the
// same monotonic clock, which stops while the whole recording is paused.
internal sealed class RecordingTake : IDisposable
{
    private sealed record Live(string Id, CancellationTokenSource Stop, Task Worker);
    private readonly Dictionary<TrackKind, Live> active = [];
    private readonly object state = new();
    private readonly Stopwatch clock = new();
    private readonly FileStream lease;
    internal string DirectoryPath { get; }
    internal TimeSpan Elapsed { get { lock (state) return clock.Elapsed; } }
    internal bool Running { get { lock (state) return clock.IsRunning; } }
    internal bool Has(TrackKind kind) { lock (state) return active.ContainsKey(kind); }
    internal bool IsCurrent(TrackKind kind, string id) { lock (state) return active.TryGetValue(kind, out var live) && live.Id == id; }
    internal event Action<TrackKind, string>? SourceFailed;

    internal RecordingTake(string root)
    {
        Directory.CreateDirectory(root);
        DirectoryPath = Path.Combine(root, "take-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(DirectoryPath);
        lease = OpenLease(DirectoryPath);
    }

    internal static FileStream OpenLease(string folder) =>
        new(Path.Combine(folder, "session.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    internal async Task SetAsync(TrackKind kind, CaptureSource? source)
    {
        Live? old;
        lock (state)
        {
            if (active.TryGetValue(kind, out old) && old.Id == source?.Id) return;
            active.Remove(kind);
            if (active.Count == 0) clock.Stop();
        }
        if (old != null)
        {
            old.Stop.Cancel();
            try { await old.Worker; }
            finally { old.Stop.Dispose(); }
        }
        if (source == null) return;
        Live current;
        lock (state)
        {
            var stop = new CancellationTokenSource();
            clock.Start();
            var worker = Task.Run(() => WritePartsAsync(kind, source, stop.Token));
            current = new Live(source.Id, stop, worker);
            active.Add(kind, current);
        }
        _ = ObserveAsync(kind, current);
    }

    private async Task ObserveAsync(TrackKind kind, Live track)
    {
        try { await track.Worker; }
        catch (Exception ex)
        {
            lock (state)
            {
                if (!active.TryGetValue(kind, out var current) || current != track) return;
                active.Remove(kind);
                if (active.Count == 0) clock.Stop();
            }
            track.Stop.Dispose();
            SourceFailed?.Invoke(kind, ex.Message);
        }
    }

    private async Task WritePartsAsync(TrackKind kind, CaptureSource source, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var offset = Elapsed.Ticks;
            long origin = Stopwatch.GetTimestamp();
            string extension = kind == TrackKind.Picture ? ".mp4" : ".wav";
            string name = $"{offset:D19}-{kind}-{Guid.NewGuid():N}";
            string completed = Path.Combine(DirectoryPath, name + extension);
            string writing = Path.Combine(DirectoryPath, name + ".writing" + extension);
            using var slice = CancellationTokenSource.CreateLinkedTokenSource(stop);
            slice.CancelAfter(TimeSpan.FromSeconds(30));
            try { await source.Write(writing, origin, slice.Token).ConfigureAwait(false); }
            catch
            {
                // A device can fail after its writer has finalized a valid prefix.
                if (await PlayableAsync(writing, kind).ConfigureAwait(false)) File.Move(writing, completed);
                throw;
            }
            if (await PlayableAsync(writing, kind).ConfigureAwait(false)) File.Move(writing, completed);
            else if (!stop.IsCancellationRequested) throw new IOException("当前来源没有生成可播放的分段。");
        }
    }

    private static async Task<bool> PlayableAsync(string path, TrackKind kind)
    {
        if (!File.Exists(path)) return false;
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            return kind == TrackKind.Picture ? (await file.Properties.GetVideoPropertiesAsync()).Duration > TimeSpan.Zero
                : (await file.Properties.GetMusicPropertiesAsync()).Duration > TimeSpan.Zero;
        }
        catch (Exception) { return false; }
    }

    internal async Task PauseAsync()
    {
        Live[] tracks;
        lock (state)
        {
            clock.Stop();
            tracks = active.Values.ToArray();
            active.Clear();
        }
        foreach (var track in tracks) track.Stop.Cancel();
        try { await Task.WhenAll(tracks.Select(track => track.Worker)); }
        finally { foreach (var track in tracks) track.Stop.Dispose(); }
    }
    public void Dispose() => lease.Dispose();

    internal sealed record Part(TrackKind Kind, TimeSpan Start, string Path);
    internal static IEnumerable<Part> Parts(string folder)
    {
        foreach (var path in Directory.EnumerateFiles(folder).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileNameWithoutExtension(path).Split('-');
            if (name.Length != 3 || !Guid.TryParseExact(name[2], "N", out _) ||
                !long.TryParse(name[0], NumberStyles.None, CultureInfo.InvariantCulture, out var offset) ||
                !Enum.TryParse<TrackKind>(name[1], out var kind)) continue;
            if (Path.GetExtension(path) != (kind == TrackKind.Picture ? ".mp4" : ".wav")) continue;
            yield return new(kind, TimeSpan.FromTicks(offset), path);
        }
    }
    internal static IEnumerable<string> Recoverable(string root)
    {
        if (!Directory.Exists(root)) yield break;
        foreach (var dir in Directory.EnumerateDirectories(root, "take-*").Order())
        {
            if (!Guid.TryParseExact(Path.GetFileName(dir)[5..], "N", out _)) continue;
            try
            {
                if (File.GetAttributes(dir).HasFlag(System.IO.FileAttributes.ReparsePoint)) continue;
                using var check = OpenLease(dir);
                if (File.Exists(Path.Combine(dir, "saved")) || !Parts(dir).Any()) continue;
            }
            catch (IOException) { continue; }
            yield return dir;
        }
    }
    internal static void MarkSaved(string folder) => File.WriteAllText(Path.Combine(folder, "saved"), "");

    internal static void Clean(string root, string folder)
    {
        var info = new DirectoryInfo(folder);
        if (info.Parent?.FullName != Path.GetFullPath(root) || !info.Name.StartsWith("take-", StringComparison.Ordinal) ||
            !Guid.TryParseExact(info.Name[5..], "N", out _) || info.Attributes.HasFlag(System.IO.FileAttributes.ReparsePoint)) return;
        foreach (var file in info.EnumerateFiles()) file.Delete();
        info.Delete();
    }
}
